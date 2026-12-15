using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Scripts;
using ScriptsBase.Models;
using ScriptsBase.Utilities;
using SharedBase.Utilities;

public class WikiUpdater
{
    private const string WIKI_EXPORT_URL = "https://dev.revolutionarygamesstudio.com/api/v1/wiki/export";

    private const string WIKI_FILE = "simulation_parameters/common/wiki.json";
    private const string ENGLISH_TRANSLATION_FILE = "locale/en.po";
    private const string TEMP_TRANSLATION_FILE = "en.po.temp_wiki";

    /// <summary>
    ///   The server generates the export on demand, which can take a while
    /// </summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(5);

    private readonly Program.WikiOptions options;

    public WikiUpdater(Program.WikiOptions options)
    {
        this.options = options;
    }

    /// <summary>
    ///   Inserts selected content from the online wiki into the game files. See
    ///   https://wiki.revolutionarygamesstudio.com/wiki/Thriveopedia for instructions.
    /// </summary>
    public async Task<bool> Run(CancellationToken cancellationToken)
    {
        var export = await FetchWikiExport(cancellationToken);

        if (export == null)
            return false;

        var wiki = export.Wiki;

        try
        {
            wiki.Check(WIKI_FILE);
        }
        catch (Exception e)
        {
            ColourConsole.WriteErrorLine($"Downloaded wiki data is not valid: {e.Message}");
            return false;
        }

        ColourConsole.WriteSuccessLine(
            $"Fetched wiki export with {GetAllPages(wiki).Count()} pages and {export.English.Count} English strings");

        await PreserveAdditionalSearchTerms(wiki, cancellationToken);
        await JsonWriteHelper.WriteJsonWithBom(WIKI_FILE, wiki, cancellationToken);
        ColourConsole.WriteSuccessLine($"Updated wiki at {WIKI_FILE}, running translations update");

        var localizationUpdater = new LocalizationUpdate(new LocalizationOptionsBase { Quiet = true });
        if (!await localizationUpdater.Run(cancellationToken))
            return false;

        ColourConsole.WriteSuccessLine("Translations update succeeded, inserting English strings for wiki content");

        await InsertTranslatedPageContent(export.English, cancellationToken);
        ColourConsole.WriteSuccessLine("Successfully updated English translations for wiki content");

        return true;
    }

    private static IEnumerable<GameWiki.Page> GetAllPages(GameWiki wiki)
    {
        return
        [
            wiki.OrganellesRoot,
            wiki.StagesRoot,
            wiki.MechanicsRoot,
            wiki.DevelopmentRoot,
            .. wiki.Organelles,
            .. wiki.Stages,
            .. wiki.Mechanics,
            .. wiki.DevelopmentPages,
        ];
    }

    private static async Task PreserveAdditionalSearchTerms(GameWiki newWiki, CancellationToken cancellationToken)
    {
        if (!File.Exists(WIKI_FILE))
            return;

        var existingWiki = JsonSerializer.Deserialize<GameWiki>(await File.ReadAllTextAsync(WIKI_FILE,
            cancellationToken)) ?? throw new NullDecodedJsonException();

        // Internal names identify pages even if the wiki title or category changes
        var searchTermsByPage = GetAllPages(existingWiki).Where(p => p.AdditionalSearchTerms != null)
            .ToDictionary(p => p.InternalName, p => p.AdditionalSearchTerms);

        foreach (var page in GetAllPages(newWiki))
        {
            if (searchTermsByPage.TryGetValue(page.InternalName, out var terms))
                page.AdditionalSearchTerms = terms;
        }
    }

    /// <summary>
    ///   Converts typographic (smart) quotes to plain ASCII quotes as those are expected in the translation source
    ///   text
    /// </summary>
    private static string NormalizeQuotes(string text)
    {
        return text
            .Replace('“', '"')
            .Replace('”', '"')
            .Replace('„', '"')
            .Replace('‘', '\'')
            .Replace('’', '\'');
    }

    /// <summary>
    ///   Escapes text so that it can be placed inside a quoted string in a .po file. Newlines are not handled here
    ///   as those are used to split the text into multiple lines.
    /// </summary>
    private static string EscapePoText(string text)
    {
        return NormalizeQuotes(text)
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\t", "\\t")
            .Replace("\r", string.Empty);
    }

    /// <summary>
    ///   Downloads the preprocessed wiki content from the server
    /// </summary>
    /// <returns>The export data or null on failure</returns>
    private async Task<WikiExport?> FetchWikiExport(CancellationToken cancellationToken)
    {
        using var client = new HttpClient();
        client.Timeout = RequestTimeout;
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ThriveScripts",
            Assembly.GetExecutingAssembly().GetName().Version?.ToString()));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Key);

        ColourConsole.WriteInfoLine(
            $"Fetching wiki export from {WIKI_EXPORT_URL}, this may take some seconds for the server to generate");

        try
        {
            var response = await client.GetAsync(WIKI_EXPORT_URL, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                ColourConsole.WriteErrorLine(
                    $"Failed to fetch wiki export, server responded with {response.StatusCode}: {content}");
                return null;
            }

            var export = await response.Content.ReadFromJsonAsync<WikiExport>(cancellationToken);

            if (export?.Wiki == null || export.English == null!)
            {
                ColourConsole.WriteErrorLine("Wiki export response is missing data");
                return null;
            }

            return export;
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            ColourConsole.WriteErrorLine($"Wiki export request timed out: {e.Message}");
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            ColourConsole.WriteErrorLine($"Failed to fetch or parse wiki export: {e.Message}");
            return null;
        }
    }

    /// <summary>
    ///   Inserts into en.po the English translations for all the translation keys of the wiki.
    /// </summary>
    private async Task InsertTranslatedPageContent(Dictionary<string, string> translationPairs,
        CancellationToken cancellationToken)
    {
        var reader = File.ReadLinesAsync(ENGLISH_TRANSLATION_FILE, Encoding.UTF8, cancellationToken);
        var writer = new StreamWriter(File.Create(TEMP_TRANSLATION_FILE), new UTF8Encoding(false));

        var keyLinePattern = new Regex(@"^msgid ""(.*)""$");

        var isReplacingValue = false;
        var isFuzzyValue = false;
        await foreach (var line in reader)
        {
            if (string.IsNullOrEmpty(line))
            {
                // Blank lines mark the end of a value we might be replacing, so stop replacing
                isReplacingValue = false;
                await writer.WriteLineAsync(line);
                continue;
            }

            if (isReplacingValue)
            {
                // Skip lines for values we're replacing
                continue;
            }

            if (line == "#, fuzzy")
            {
                // Defer adding fuzzy labels so we can include/exclude them based on the next line
                isFuzzyValue = true;
                continue;
            }

            var keyLineMatch = keyLinePattern.Match(line);
            if (!keyLineMatch.Success)
            {
                // Copy existing lines that we don't want to replace
                await writer.WriteLineAsync(line);
                continue;
            }

            var key = keyLineMatch.Groups[1].Value;
            if (translationPairs.TryGetValue(key, out var value))
            {
                // Skip fuzzy labels if present, since we know this value
                isFuzzyValue = false;
                isReplacingValue = true;

                // Add the key line
                await writer.WriteLineAsync(line);

                // Add the value line(s)
                var linesToInsert = EscapePoText(value).Split("\n");
                if (linesToInsert.Length == 1)
                {
                    await writer.WriteLineAsync($"msgstr \"{linesToInsert[0]}\"");
                }
                else
                {
                    await writer.WriteLineAsync("msgstr \"\"");

                    // Split the content over multiple lines with correct formatting
                    for (var i = 0; i < linesToInsert.Length; ++i)
                    {
                        var lineToInsert = linesToInsert[i];
                        var isLastLine = i == linesToInsert.Length - 1;
                        await writer.WriteLineAsync(isLastLine ? $"\"{lineToInsert}\"" : $"\"{lineToInsert}\\n\"");
                    }
                }
            }
            else
            {
                if (isFuzzyValue)
                {
                    // Re-insert the fuzzy label, since it's not a value we know from the wiki
                    await writer.WriteLineAsync("#, fuzzy");
                    isFuzzyValue = false;
                }

                await writer.WriteLineAsync(line);
            }
        }

        await writer.DisposeAsync();
        File.Move(TEMP_TRANSLATION_FILE, ENGLISH_TRANSLATION_FILE, true);
    }

    /// <summary>
    ///   Format of the data returned by the wiki export API
    /// </summary>
    private class WikiExport
    {
        public GameWiki Wiki { get; set; } = null!;

        /// <summary>
        ///   English text for all the translation keys used in <see cref="Wiki"/>
        /// </summary>
        public Dictionary<string, string> English { get; set; } = null!;
    }
}
