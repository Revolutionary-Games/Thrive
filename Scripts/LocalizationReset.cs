namespace Scripts;

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ScriptsBase.Utilities;
using SharedBase.Utilities;

/// <summary>
///   Resets all translation changes made in the current branch to the state of the main branch (and merges the main
///   branch in). This is useful for resolving locale merge conflicts by regenerating the files afterwards.
/// </summary>
public class LocalizationReset
{
    private const string LocaleFolder = "locale/";
    private const string EnglishTranslationFile = "locale/en.po";

    private readonly Program.LocalizationResetOptions options;

    public LocalizationReset(Program.LocalizationResetOptions options)
    {
        this.options = options;
    }

    public async Task<bool> Run(CancellationToken cancellationToken)
    {
        var mainBranch = options.MainBranch;

        ColourConsole.WriteNormalLine($"This will reset all translations made in this branch to '{mainBranch}'.");
        ColourConsole.WriteNormalLine("Are you sure you want to continue?");

        if (!await ConsoleHelpers.WaitForInputToContinue(cancellationToken))
            return false;

        if (await HasUncommittedChanges(cancellationToken))
        {
            ColourConsole.WriteErrorLine(
                "You have uncommitted changes. Please commit your changes before running this tool.");
            return false;
        }

        var currentBranch = await GitRunHelpers.GetCurrentBranch("./", cancellationToken);

        if (currentBranch == mainBranch || currentBranch == "HEAD")
        {
            ColourConsole.WriteErrorLine(
                $"This tool needs to be ran in a feature branch (current branch: {currentBranch})");
            return false;
        }

        ColourConsole.WriteInfoLine($"Updating '{mainBranch}' branch");
        await GitRunHelpers.Checkout("./", mainBranch, false, cancellationToken);

        try
        {
            await GitRunHelpers.Pull("./", false, cancellationToken);
        }
        catch (Exception e)
        {
            ColourConsole.WriteErrorLine($"Failed to update '{mainBranch}': {e.Message}");
            ColourConsole.WriteNormalLine($"Returning to branch '{currentBranch}'");

            // Not using the cancellation token here to make sure the original branch is restored
            await GitRunHelpers.Checkout("./", currentBranch, false, CancellationToken.None);
            return false;
        }

        // Not using the cancellation token here to make sure the original branch is restored
        await GitRunHelpers.Checkout("./", currentBranch, false, CancellationToken.None);

        ColourConsole.WriteInfoLine($"Resetting locales to '{mainBranch}'");
        await RunGit(cancellationToken, "checkout", mainBranch, "--", LocaleFolder);
        await GitRunHelpers.Add("./", LocaleFolder, cancellationToken);

        // Only commit if something actually changed, otherwise the commit would fail
        if (await RunGitForExitCode(cancellationToken, "diff", "--cached", "--quiet", "--", LocaleFolder) != 0)
        {
            // Hooks are skipped as the locales are intentionally not up to date in this intermediate commit, which
            // would make the pre-commit locale check fail
            await GitRunHelpers.Commit("./", $"Reset locales to {mainBranch}", LocaleFolder, null,
                cancellationToken, true);
        }
        else
        {
            ColourConsole.WriteNormalLine("Locales were already the same, no reset commit needed");
        }

        ColourConsole.WriteInfoLine($"Merging '{mainBranch}' into current branch");
        await RunGit(cancellationToken, "merge", mainBranch, "--no-ff", "--no-edit");

        ColourConsole.WriteInfoLine("Updating localization files");

        var updater = new LocalizationUpdate(new Program.LocalizationOptions());

        if (!await updater.Run(cancellationToken))
        {
            ColourConsole.WriteErrorLine("Failed to update localization files");
            return false;
        }

        if (options.OpenEditor == true)
        {
            var editor = await DetectEditor(cancellationToken);

            ColourConsole.WriteInfoLine($"Opening {EnglishTranslationFile} with '{editor}' for adding translations");

            if (!await RunEditor(editor, EnglishTranslationFile, cancellationToken))
                return false;
        }

        ColourConsole.WriteSuccessLine("Localization reset done. Please re-add the English translations you need " +
            $"to {EnglishTranslationFile} and commit the result.");
        return true;
    }

    private static async Task<bool> HasUncommittedChanges(CancellationToken cancellationToken)
    {
        // Make sure the index is up to date so that diff-index doesn't report files that only have changed stat info
        await RunGitForExitCode(cancellationToken, "update-index", "-q", "--refresh");

        return await RunGitForExitCode(cancellationToken, "diff-index", "--quiet", "HEAD", "--") != 0;
    }

    private static async Task<string> DetectEditor(CancellationToken cancellationToken)
    {
        if (ExecutableFinder.Which("poedit") != null)
            return "poedit";

        // This respects the user's git configuration and editor environment variables
        var startInfo = CreateGitStartInfo("var", "GIT_EDITOR");
        var result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, true, false);

        var editor = result.Output.Trim();

        if (result.ExitCode == 0 && !string.IsNullOrEmpty(editor))
            return editor;

        return OperatingSystem.IsWindows() ? "notepad.exe" : "vi";
    }

    private static async Task<bool> RunEditor(string editor, string file, CancellationToken cancellationToken)
    {
        // The editor may contain extra arguments (for example "code --wait") so this is ran through a shell like git
        // does with editors
        ProcessStartInfo startInfo;

        if (OperatingSystem.IsWindows())
        {
            // A raw argument string is used as cmd.exe doesn't understand the escaping ArgumentList would apply to the
            // inner quotes. The whole command is quoted, and /s makes cmd strip just those outer quotes.
            startInfo = new ProcessStartInfo("cmd.exe")
            {
                Arguments = $"/s /c \"{editor} \"{Path.GetFullPath(file)}\"\"",
            };
        }
        else
        {
            startInfo = new ProcessStartInfo("sh");
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add($"{editor} \"$1\"");
            startInfo.ArgumentList.Add(editor);
            startInfo.ArgumentList.Add(file);
        }

        startInfo.UseShellExecute = false;

        ConsoleHelpers.CleanConsoleStateForInput();

        // Output is not captured so that terminal editors work
        using var process = Process.Start(startInfo);

        if (process == null)
        {
            ColourConsole.WriteErrorLine("Failed to start editor");
            return false;
        }

        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
        {
            ColourConsole.WriteWarningLine($"Editor exited with code: {process.ExitCode}");
        }

        return true;
    }

    private static async Task RunGit(CancellationToken cancellationToken, params string[] arguments)
    {
        var result = await ProcessRunHelpers.RunProcessAsync(CreateGitStartInfo(arguments), cancellationToken);

        if (result.ExitCode != 0)
        {
            throw new Exception($"Running 'git {string.Join(' ', arguments)}' failed: {result.FullOutput}");
        }
    }

    private static async Task<int> RunGitForExitCode(CancellationToken cancellationToken, params string[] arguments)
    {
        var result = await ProcessRunHelpers.RunProcessAsync(CreateGitStartInfo(arguments), cancellationToken);
        return result.ExitCode;
    }

    private static ProcessStartInfo CreateGitStartInfo(params string[] arguments)
    {
        var git = ExecutableFinder.Which("git") ??
            throw new Exception("Git executable not found, please install it (and make sure it is in PATH)");

        var startInfo = new ProcessStartInfo(git) { CreateNoWindow = true };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        return startInfo;
    }
}
