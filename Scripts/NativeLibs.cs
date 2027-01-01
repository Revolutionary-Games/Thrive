namespace Scripts;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DevCenterCommunication.Models;
using DevCenterCommunication.Models.Enums;
using ScriptsBase.Utilities;
using SharedBase.Models;
using SharedBase.Utilities;

/// <summary>
///   Handles the native C++ modules needed by Thrive
/// </summary>
public class NativeLibs
{
    private const string BuilderImageName = "localhost/thrive/native-builder:latest";
    private const string BuilderImageNameCross = "localhost/thrive/native-builder-cross:latest";
    private const string FolderToWriteDistributableBuildIn = "build/distributable_build";

    private const string APIFolderName = "api";
    private const string GodotAPIFileName = "extension_api.json";
    private const string GodotAPIHeaderFileName = "gdextension_interface.h";
    private const string APIInContainer = "/godot-api";

    private const string ExtensionInstallFolder = "lib";
    private const string ExtensionInstallFolderDebug = "lib/debug";

    private static readonly string[] MacArchitectures = ["x86_64", "arm64"];

    /// <summary>
    ///   Default libraries to operate on when nothing is explicitly selected. This no longer includes the early checks
    ///   library as a pure C# solution is used instead.
    /// </summary>
    private static readonly IList<NativeConstants.Library> DefaultLibraries =
        [NativeConstants.Library.ThriveNative, NativeConstants.Library.ThriveExtension];

    private readonly Program.NativeLibOptions options;

    private readonly IList<PackagePlatform> platforms;

    private readonly SymbolHandler symbolHandler = new(null, null);

    private readonly Lazy<Task<long>> thriveNativePrecompiledId;
    private readonly Lazy<Task<long>> earlyCheckPrecompiledId;
    private readonly Lazy<Task<long>> thriveExtensionPrecompiledId;

    private readonly HashSet<string> scriptsAPIFileCreated = new();

    /// <summary>
    ///   As each cmake run compiles multiple libraries, this tracks which builds are already done
    /// </summary>
    private readonly HashSet<string> cmakeBuildsRan = new();

    private bool checkSymbolUpload;

    public NativeLibs(Program.NativeLibOptions options)
    {
        this.options = options;
        thriveNativePrecompiledId = new Lazy<Task<long>>(GetThriveNativeLibraryId);
        earlyCheckPrecompiledId = new Lazy<Task<long>>(GetEarlyCheckLibraryId);
        thriveExtensionPrecompiledId = new Lazy<Task<long>>(GetThriveExtensionLibraryId);

        // Mac doesn't support AVX so it's force disabled
        if (OperatingSystem.IsMacOS())
            options.DisableLocalAvx = true;

        if (options.Libraries is { Count: < 1 })
        {
            options.Libraries = null;
        }
        else if (options.Libraries != null)
        {
            ColourConsole.WriteNormalLine("Only processing following libraries:");

            foreach (var library in options.Libraries)
            {
                ColourConsole.WriteNormalLine(" > " + library);
            }
        }

        if (!options.PrepareGodotAPI)
        {
            ColourConsole.WriteNormalLine("Not preparing Godot API files, assuming they are there already");
        }

        // Explicitly selected platforms override defaults
        if (this.options.Platforms is { Count: > 0 })
        {
            platforms = this.options.Platforms;
            return;
        }

        // Set sensible default platform definitions
        if (this.options.Operations.Any(o => o == Program.NativeLibOptions.OperationMode.Fetch))
        {
            // Fetching libraries is required for all platforms so all are specified here
            ColourConsole.WriteNormalLine(
                "Fetch is needed for all platforms so enabling all (when combined with other " +
                "operations this may cause issues)");

            platforms = new List<PackagePlatform>
            {
                OperatingSystem.IsLinux() ? PlatformUtilities.GetCurrentPlatform() : PackagePlatform.Linux,
                PackagePlatform.Windows, PackagePlatform.Mac,
            };
        }
        else if (OperatingSystem.IsMacOS())
        {
            // Mac stuff only can be done on a Mac
            platforms = new List<PackagePlatform> { PackagePlatform.Mac };
        }
        else if (this.options.Operations.Any(o => o == Program.NativeLibOptions.OperationMode.Build))
        {
            // Other platforms have cross compile but build defaults to just current platform
            ColourConsole.WriteWarningLine("Due to performing a non-container build, automatically configuring " +
                "platforms to be just the current");
            platforms = new List<PackagePlatform> { PlatformUtilities.GetCurrentPlatform() };
        }
        else
        {
            // Default platforms for non-Mac usage
            platforms = new List<PackagePlatform>
            {
                OperatingSystem.IsLinux() ? PlatformUtilities.GetCurrentPlatform() : PackagePlatform.Linux,
                PackagePlatform.Windows,
            };
        }
    }

    public async Task<bool> Run(CancellationToken cancellationToken)
    {
        // Make sure this base folder exists
        Directory.CreateDirectory(NativeConstants.LibraryFolder);

        await PackageTool.EnsureGodotIgnoreFileExistsInFolder(NativeConstants.LibraryFolder);

        var originalDebug = options.DebugLibrary;

        bool first = true;

        foreach (var operation in options.Operations)
        {
            if (!first)
            {
                // Give a little bit of more breathing room in the output
                ColourConsole.WriteNormalLine(string.Empty);
            }

            first = false;

            // Do both debug and release mode operations. Symbol upload always checks everything at once so it isn't
            // duplicated
            if (originalDebug == null && operation != Program.NativeLibOptions.OperationMode.Symbols)
            {
                ColourConsole.WriteDebugLine("Running debug variant of operation");

                options.DebugLibrary = true;
                if (!await RunOperation(operation, cancellationToken))
                    return false;

                ColourConsole.WriteDebugLine("Running release variant of operation");
                options.DebugLibrary = false;
            }

            if (!await RunOperation(operation, cancellationToken))
                return false;
        }

        if (checkSymbolUpload)
        {
            ColourConsole.WriteInfoLine("Looking for symbols to upload after operations finished");

            if (!await UploadMissingSymbolsToServer(cancellationToken))
            {
                ColourConsole.WriteErrorLine("Failed to upload symbols");
                return false;
            }
        }
        else if (options.Operations.Contains(Program.NativeLibOptions.OperationMode.Upload))
        {
            ColourConsole.WriteNormalLine(
                "Nothing uploaded so skipping symbols upload (it can be ran manually separately)");
        }

        return true;
    }

    /// <summary>
    ///   Copies required native library files to a Thrive release
    /// </summary>
    /// <param name="releaseFolder">The root of the release folder (with Thrive.pck and other files)</param>
    /// <param name="platform">The platform this release is for</param>
    /// <param name="useDistributableLibraries">
    ///   If true then only distributable libraries (with symbols extracted and stripped) are used. Otherwise, normally
    ///   built local libraries can be used.
    /// </param>
    public bool CopyToThriveRelease(string releaseFolder, PackagePlatform platform, bool useDistributableLibraries)
    {
        var libraries = options.Libraries ?? DefaultLibraries;

        if (!Directory.Exists(releaseFolder))
        {
            ColourConsole.WriteErrorLine($"Release folder to install native library in doesn't exist: {releaseFolder}");
            ColourConsole.WriteErrorLine("Will not create / attempt to copy anyway as the release would likely " +
                "be broken due to file structure changing to what this script doesn't expect");

            return false;
        }

        var targetFolder = Path.Join(releaseFolder, NativeConstants.PackagedLibraryFolder);
        Directory.CreateDirectory(targetFolder);

        foreach (var library in libraries)
        {
            ColourConsole.WriteDebugLine($"Copying native library: {library} to {targetFolder}");

            var baseTag = GetTag(false);

            foreach (var tag in GetVariantTags(baseTag, platform))
            {
                // Mac doesn't have an avx variant
                if (platform == PackagePlatform.Mac && (tag & PrecompiledTag.WithoutAvx) == 0)
                {
                    ColourConsole.WriteDebugLine("Skipping trying to copy AVX library that won't exist for Mac");
                    continue;
                }

                if (!CopyLibraryFiles(library, platform, useDistributableLibraries, targetFolder, tag))
                {
                    ColourConsole.WriteErrorLine($"Error copying library {library}");
                    return false;
                }
            }

            ColourConsole.WriteNormalLine($"Copied library {library}");
        }

        ColourConsole.WriteSuccessLine($"Native libraries for {platform} copied to {releaseFolder}");
        return true;
    }

    /// <summary>
    ///   Handles copying libraries installed by <see cref="CopyToThriveRelease"/> into a zip. Assumes zip is in
    ///   <see cref="folder"/> (probably fails otherwise)
    /// </summary>
    /// <returns>True on success</returns>
    public async Task<bool> MoveInstalledLibrariesToZip(string folder, string releaseZip, string pathPrefixInZip,
        CancellationToken cancellationToken)
    {
        var libFolder = Path.Join(folder, NativeConstants.PackagedLibraryFolder);

        if (!Directory.Exists(libFolder))
        {
            ColourConsole.WriteErrorLine(
                "Couldn't find the library folder at expected path (this copy-to-zip requires " +
                "library install to be used first)");
            return false;
        }

        // Assume all libraries are just written to the lib folder so we can add it entirely after moving the lib
        // folder so that it has the prefix in front of it when put in the zip
        var zipRelativePath = Path.Join(pathPrefixInZip, NativeConstants.PackagedLibraryFolder);
        var localCopyParentFolder = Path.Combine(folder, pathPrefixInZip);

        if (Directory.Exists(localCopyParentFolder))
            Directory.Delete(localCopyParentFolder, true);

        Directory.CreateDirectory(localCopyParentFolder);
        Directory.Move(libFolder, Path.Join(localCopyParentFolder, NativeConstants.PackagedLibraryFolder));

        var startInfo = new ProcessStartInfo("zip")
        {
            WorkingDirectory = folder,
        };
        startInfo.ArgumentList.Add("-9");
        startInfo.ArgumentList.Add("-u");

        // Assume the zip is in the folder (need to add it recursively)
        startInfo.ArgumentList.Add("-r");
        startInfo.ArgumentList.Add(Path.GetFileName(releaseZip));

        startInfo.ArgumentList.Add(zipRelativePath);

        var result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, true);

        if (result.ExitCode != 0)
        {
            ColourConsole.WriteErrorLine($"Running zip update failed (exit: {result.ExitCode}): {result.FullOutput}");
            return false;
        }

        // Delete the no longer useful non-zip contents
        Directory.Delete(localCopyParentFolder, true);

        ColourConsole.WriteSuccessLine("Native libraries moved to target zip");
        return true;
    }

    public async Task<bool> InstallEditorLibrariesBeforeRelease(IEnumerable<PackagePlatform> targetPlatforms)
    {
        foreach (var platform in targetPlatforms.Where(p => p != PackagePlatform.Web).Distinct())
        {
            if (!await PerformLibraryInstallForEditor(NativeConstants.Library.ThriveExtension, platform, true, false))
                return false;
        }

        ColourConsole.WriteSuccessLine("Editor libraries installed");
        return true;
    }

    private static IEnumerable<PrecompiledTag> GetVariantTags(PrecompiledTag baseTag, PackagePlatform platform)
    {
        var isArm64 = platform is PackagePlatform.Mac or PackagePlatform.LinuxArm64;

        if (isArm64)
            return [baseTag | PrecompiledTag.WithoutAvx];

        return [baseTag, baseTag | PrecompiledTag.WithoutAvx];
    }

    private bool ShouldDisableLocalAvx()
    {
        return options.DisableLocalAvx || RuntimeInformation.OSArchitecture == Architecture.Arm64;
    }

    private PrecompiledTag GetTag(bool localBuild)
    {
        var tag = PrecompiledTag.None;

        if (options.DebugLibrary == true)
            tag |= PrecompiledTag.Debug;

        if (localBuild && ShouldDisableLocalAvx())
            tag |= PrecompiledTag.WithoutAvx;

        return tag;
    }

    private async Task<bool> RunOperation(Program.NativeLibOptions.OperationMode operation,
        CancellationToken cancellationToken)
    {
        ColourConsole.WriteNormalLine(options.DebugLibrary == true ?
            $"Performing operation {operation} with debug mode" :
            $"Performing operation {operation}");

        switch (operation)
        {
            case Program.NativeLibOptions.OperationMode.Check:
                return await OperateOnAllLibraries(
                    (library, platform, token) => CheckLibrary(library, platform, false, GetTag(true), token),
                    cancellationToken);
            case Program.NativeLibOptions.OperationMode.CheckDistributable:
                return await OperateOnAllLibraries(
                    (library, platform, token) => CheckLibrary(library, platform, true, GetTag(false), token),
                    cancellationToken);

            case Program.NativeLibOptions.OperationMode.Install:
                return await OperateOnAllLibraries(InstallLibraryForEditor, cancellationToken);
            case Program.NativeLibOptions.OperationMode.Fetch:
                return await OperateOnAllLibraries(DownloadLibraryIfMissing, cancellationToken);
            case Program.NativeLibOptions.OperationMode.Build:
                return await OperateOnAllLibraries(BuildLocally, cancellationToken);
            case Program.NativeLibOptions.OperationMode.Package:
            {
                if (!OperatingSystem.IsMacOS())
                {
                    ColourConsole.WriteInfoLine("Making distributable package and symbols for non-mac platforms");

                    return await OperateOnAllPlatforms(BuildPackageWithPodman, cancellationToken);
                }

                return await PackageForMac(cancellationToken);
            }

            case Program.NativeLibOptions.OperationMode.Upload:
            {
                if (await OperateOnAllLibrariesWithResult(CheckAndUpload, cancellationToken) == true)
                {
                    ColourConsole.WriteNormalLine("Will check for potential symbols to upload after library upload");
                    checkSymbolUpload = true;
                    return true;
                }

                ColourConsole.WriteNormalLine("Skipping symbol upload check as the check upload operation " +
                    "didn't return true");

                // TODO: detect failures separately
                return true;
            }

            case Program.NativeLibOptions.OperationMode.Symbols:
                ColourConsole.WriteNormalLine("Checking for any symbols missing from the server");
                return await UploadMissingSymbolsToServer(cancellationToken);

            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private async Task<bool> OperateOnAllLibraries(
        Func<NativeConstants.Library, PackagePlatform, CancellationToken, Task<bool>> operation,
        CancellationToken cancellationToken)
    {
        var libraries = options.Libraries ?? DefaultLibraries;

        foreach (var library in libraries)
        {
            ColourConsole.WriteDebugLine($"Operating on library: {library}");

            if (!await OperateOnAllPlatforms(library, operation, cancellationToken))
            {
                ColourConsole.WriteErrorLine($"Operation failed for {library}");
                return false;
            }

            ColourConsole.WriteSuccessLine($"Successfully performed operation on library: {library}");
        }

        return true;
    }

    /// <summary>
    ///   Variant that always operates on all libraries and returns a result value
    /// </summary>
    /// <param name="operation">Operation to perform</param>
    /// <param name="cancellationToken">Cancellation for the operation</param>
    /// <returns>The result value</returns>
    private async Task<T> OperateOnAllLibrariesWithResult<T>(
        Func<NativeConstants.Library, PackagePlatform, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        var libraries = options.Libraries ?? DefaultLibraries;

        bool resultSet = false;
        T result = default!;

        foreach (var library in libraries)
        {
            ColourConsole.WriteDebugLine($"Operating on library: {library}");

            var currentResult = await OperateOnAllPlatformsWithResult(library, operation, cancellationToken);
            if (!resultSet)
            {
                // Only update result when there is something to set, null implies skipping updating the result
                if (currentResult is not null)
                {
                    result = currentResult;
                    resultSet = true;
                }
            }
            else if (currentResult is false)
            {
                // TODO: not the cleanest way to specially overload this for false like this
                result = currentResult;
            }
        }

        return result;
    }

    private async Task<bool> OperateOnAllPlatforms(NativeConstants.Library library,
        Func<NativeConstants.Library, PackagePlatform, CancellationToken, Task<bool>> operation,
        CancellationToken cancellationToken)
    {
        foreach (var platform in platforms)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ColourConsole.WriteNormalLine($"Operating on {library} for {platform}");

            if (!await operation.Invoke(library, platform, cancellationToken))
            {
                ColourConsole.WriteErrorLine($"Operation failed on library: {library} for platform: {platform}");
                return false;
            }
        }

        return true;
    }

    private async Task<T> OperateOnAllPlatformsWithResult<T>(NativeConstants.Library library,
        Func<NativeConstants.Library, PackagePlatform, CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        bool resultSet = false;
        T result = default!;

        foreach (var platform in platforms)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ColourConsole.WriteDebugLine($"Operating on platform: {platform}");

            var currentResult = await operation.Invoke(library, platform, cancellationToken);
            if (!resultSet)
            {
                result = currentResult;
                resultSet = true;
            }
            else if (currentResult is false)
            {
                // TODO: not the cleanest way to specially overload this for false like this
                result = currentResult;
            }
        }

        return result;
    }

    private async Task<bool> OperateOnAllPlatforms(Func<PackagePlatform, CancellationToken, Task<bool>> operation,
        CancellationToken cancellationToken)
    {
        foreach (var platform in platforms)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ColourConsole.WriteNormalLine($"Performing operation for platform: {platform}");

            if (!await operation.Invoke(platform, cancellationToken))
            {
                ColourConsole.WriteErrorLine($"Operation failed for platform: {platform}");
                return false;
            }
        }

        return true;
    }

    private Task<bool> CheckLibrary(NativeConstants.Library library, PackagePlatform platform,
        bool distributableVersion, PrecompiledTag tags, CancellationToken cancellationToken)
    {
        var file = NativeConstants.GetPathToLibraryDll(library, platform, NativeConstants.GetLibraryVersion(library),
            distributableVersion, tags);

        if (File.Exists(file))
        {
            ColourConsole.WriteSuccessLine($"Library exists at: {file}");
            return Task.FromResult(true);
        }

        // TODO: more library files per library?
        cancellationToken.ThrowIfCancellationRequested();

        ColourConsole.WriteErrorLine($"Library does not exist: {file}");
        return Task.FromResult(false);
    }

    private Task<bool> InstallLibraryForEditor(NativeConstants.Library library, PackagePlatform platform,
        CancellationToken cancellationToken)
    {
        if (library != NativeConstants.Library.ThriveExtension)
        {
            ColourConsole.WriteNormalLine($"Skipping install for a library ({library}) that doesn't need installing");
            return Task.FromResult(true);
        }

        return PerformLibraryInstallForEditor(library, platform, false, true);
    }

    private Task<bool> PerformLibraryInstallForEditor(NativeConstants.Library library, PackagePlatform platform,
        bool releaseMode, bool moreVerbose)
    {
        var tag = PrecompiledTag.None;

        // The extension library defaults to installing without AVX
        // Due to the "if" above, this is always true
        // ReSharper disable once ConditionIsAlwaysTrueOrFalse
        if (library == NativeConstants.Library.ThriveExtension)
            tag = PrecompiledTag.WithoutAvx;

        var target = ExtensionInstallFolder;

        if (options.DebugLibrary == true)
        {
            target = ExtensionInstallFolderDebug;
            tag |= PrecompiledTag.Debug;
        }

        // Allows different name when we are fudging the name a bit
        // Currently always use the same name as the original file
        var targetTags = tag;

        Directory.CreateDirectory(target);

        ColourConsole.WriteInfoLine($"Installing library {library} to {target} for {platform}");

        ColourConsole.WriteDebugLine("Trying to install locally compiled version first");
        var libraryVersion = NativeConstants.GetLibraryVersion(library);
        var linkTo = NativeConstants.GetPathToLibraryDll(library, platform, libraryVersion, releaseMode, tag);
        var originalLinkTo = linkTo;

        ColourConsole.WriteDebugLine($"Primary wanted source for library: {linkTo}");

        if (!File.Exists(linkTo))
        {
            // Fall back to distributable version
            if (moreVerbose)
                ColourConsole.WriteNormalLine("Falling back to attempting other variants of library");

            if (!releaseMode)
            {
                // Mac does not support AVX, so we cannot test those variants for it, which is why this if is here
                if (platform is not (PackagePlatform.Mac or PackagePlatform.LinuxArm64))
                {
                    // Using a different AVX variant is fine locally, then try the original tag but distributable
                    // version
                    linkTo = TryToFindInstallSource(NativeConstants.GetPathToLibraryDll(library, platform,
                            libraryVersion,
                            false,
                            tag | PrecompiledTag.WithoutAvx),
                        NativeConstants.GetPathToLibraryDll(library, platform, libraryVersion, false,
                            tag & ~PrecompiledTag.WithoutAvx),

                        // Fallback to distributables after checking local variants all first
                        NativeConstants
                            .GetPathToLibraryDll(library, platform, libraryVersion, true, tag),
                        NativeConstants.GetPathToLibraryDll(library, platform, libraryVersion, true,
                            tag | PrecompiledTag.WithoutAvx),
                        NativeConstants.GetPathToLibraryDll(library, platform, libraryVersion, true,
                            tag & ~PrecompiledTag.WithoutAvx));
                }
                else
                {
                    linkTo = TryToFindInstallSource(NativeConstants.GetPathToLibraryDll(library, platform,
                            libraryVersion,
                            false,
                            tag | PrecompiledTag.WithoutAvx),

                        // Fallback to distributables after checking local variants all first
                        NativeConstants
                            .GetPathToLibraryDll(library, platform, libraryVersion, true, tag),
                        NativeConstants.GetPathToLibraryDll(library, platform, libraryVersion, true,
                            tag | PrecompiledTag.WithoutAvx));
                }
            }
            else
            {
                linkTo = TryToFindInstallSource(
                    NativeConstants.GetPathToLibraryDll(library, platform, libraryVersion, true, tag),
                    NativeConstants.GetPathToLibraryDll(library, platform, libraryVersion, false, tag));
            }

            if (linkTo == null)
            {
                ColourConsole.WriteErrorLine(
                    $"Expected library doesn't exist (please 'Fetch' or 'Build' first): {originalLinkTo}");
                ColourConsole.WriteNormalLine("Distributable version also didn't exist");
                return Task.FromResult(false);
            }

            if (moreVerbose)
                ColourConsole.WriteSuccessLine("A suitable version of library detected");
            ColourConsole.WriteDebugLine($"Using library from: {linkTo}");
        }

        var dllName = NativeConstants.GetLibraryDllName(library, platform, targetTags);
        if (platform == PackagePlatform.LinuxArm64 &&
            library == NativeConstants.Library.ThriveExtension && dllName.EndsWith(".so", StringComparison.Ordinal))
        {
            dllName = dllName[..^3] + ".arm64.so";
        }

        var linkFile = Path.Join(target, dllName);

        CreateLinkTo(linkFile, linkTo);

        ColourConsole.WriteNormalLine($"Installed library from: {linkTo} to: {Path.GetFullPath(linkFile)}");

        if (moreVerbose)
        {
            ColourConsole.WriteSuccessLine($"Successfully installed {library} to editor for {platform}");
        }

        return Task.FromResult(true);
    }

    private string? TryToFindInstallSource(params string[] toCheck)
    {
        foreach (var item in toCheck)
        {
            ColourConsole.WriteDebugLine($"Checking library at: {item}");
            if (File.Exists(item))
                return item;
        }

        return null;
    }

    private bool CopyLibraryFiles(NativeConstants.Library library, PackagePlatform platform,
        bool useDistributableLibraries, string target, PrecompiledTag tags)
    {
        // TODO: other files?
        var file = NativeConstants.GetPathToLibraryDll(library, platform, NativeConstants.GetLibraryVersion(library),
            useDistributableLibraries, tags);

        if (!File.Exists(file))
        {
            ColourConsole.WriteErrorLine($"Expected file doesn't exist at: {file}");
            ColourConsole.WriteNormalLine("Have the native libraries been built / downloaded?");
            return false;
        }

        var targetFile = Path.Join(target, Path.GetFileName(file));

        File.Copy(file, targetFile, true);

        ColourConsole.WriteNormalLine($"Copied {file} -> {targetFile} for {platform}");

        return true;
    }

    private async Task<bool> BuildLocally(NativeConstants.Library library, PackagePlatform platform,
        CancellationToken cancellationToken)
    {
        if (platform != PlatformUtilities.GetCurrentPlatform())
        {
            ColourConsole.WriteErrorLine("Building for non-current platform without podman is not supported");
            return false;
        }

        ColourConsole.WriteInfoLine(
            $"Building {library} for local use ({platform}) with CMake (hopefully all native dependencies " +
            "are installed)");

        // Give a nicer error message with missing cmake
        if (string.IsNullOrEmpty(ExecutableFinder.Which("cmake")))
        {
            ExecutableFinder.PrintPathInfo(Console.Out);
            ColourConsole.WriteErrorLine("cmake not found. CMake is required for this build to work. " +
                "Make sure it is installed and added to PATH before trying again.");

            return false;
        }

        var buildFolder = GetNativeBuildFolder();
        var installPath = Path.GetFullPath(GetLocalCMakeInstallTarget(buildFolder, platform));

        if (!cmakeBuildsRan.Add(buildFolder))
        {
            ColourConsole.WriteInfoLine("CMake build has already been performed, copying results only");

            if (!CopyBuildResultLibraries(installPath, platform, library))
                return false;

            ColourConsole.WriteSuccessLine($"Successfully copied library {library}");
            return true;
        }

        // TODO: flag for clean builds
        Directory.CreateDirectory(buildFolder);

        // Ensure Godot doesn't try to import anything funny from the build folder
        await PackageTool.EnsureGodotIgnoreFileExistsInFolder(buildFolder);

        if (!await CreateAPIFolderForBuild(buildFolder, cancellationToken))
            return false;

        var startInfo = new ProcessStartInfo("cmake")
        {
            WorkingDirectory = buildFolder,
        };

        // ReSharper disable StringLiteralTypo
        startInfo.ArgumentList.Add("-DCMAKE_EXPORT_COMPILE_COMMANDS=ON");

        if (options.DebugLibrary == true)
        {
            startInfo.ArgumentList.Add("-DCMAKE_BUILD_TYPE=Debug");
            startInfo.ArgumentList.Add("-DGODOTCPP_TARGET=template_debug");
        }
        else
        {
            startInfo.ArgumentList.Add("-DCMAKE_BUILD_TYPE=RelWithDebInfo");
            startInfo.ArgumentList.Add("-DGODOTCPP_TARGET=template_release");
        }

        if (ShouldDisableLocalAvx())
        {
            startInfo.ArgumentList.Add("-DTHRIVE_AVX=OFF");
        }
        else
        {
            startInfo.ArgumentList.Add("-DTHRIVE_AVX=ON");
        }

        if (!string.IsNullOrEmpty(options.Compiler) || !string.IsNullOrEmpty(options.CCompiler))
        {
            ColourConsole.WriteNormalLine(
                $"Using custom specified compiler: CXX: {options.Compiler}, C: {options.CCompiler}");

            if (!string.IsNullOrEmpty(options.Compiler))
            {
                startInfo.ArgumentList.Add($"-DCMAKE_CXX_COMPILER={options.Compiler}");
            }

            if (!string.IsNullOrEmpty(options.CCompiler))
            {
                startInfo.ArgumentList.Add($"-DCMAKE_C_COMPILER={options.CCompiler}");
            }
        }
        else
        {
            if (OperatingSystem.IsLinux())
            {
                // Use clang by default
                startInfo.ArgumentList.Add("-DCMAKE_CXX_COMPILER=clang++");
                startInfo.ArgumentList.Add("-DCMAKE_C_COMPILER=clang");
            }
        }

        if (!string.IsNullOrEmpty(options.CmakeGenerator))
        {
            startInfo.ArgumentList.Add("-G");
            startInfo.ArgumentList.Add(options.CmakeGenerator);
        }

        // TODO: add support for non-visual studio builds on windows
        // When not using visual studio using ninja would be needed to avoid a dependency on it
        // if (string.IsNullOrEmpty(ExecutableFinder.Which("ninja")))
        // {
        //     ColourConsole.WriteErrorLine(
        //         "Could not find ninja executable, generating probably will fail. Please install it " +
        //         "and add to PATH or specify another generator system");
        // }
        //
        // startInfo.ArgumentList.Add("-G");
        // startInfo.ArgumentList.Add("Ninja");

        startInfo.ArgumentList.Add($"-DCMAKE_INSTALL_PREFIX={installPath}");

        startInfo.ArgumentList.Add("../");

        // ReSharper restore StringLiteralTypo
        var result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, false);

        if (result.ExitCode != 0)
        {
            ColourConsole.WriteErrorLine($"CMake configuration failed (exit: {result.ExitCode}). " +
                "Do you have the required build tools installed?");

            return false;
        }

        ColourConsole.WriteInfoLine("Succeeded in configuring cmake project");

        ColourConsole.WriteNormalLine("Compiling...");

        startInfo = new ProcessStartInfo("cmake")
        {
            WorkingDirectory = buildFolder,
        };

        startInfo.ArgumentList.Add("--build");
        startInfo.ArgumentList.Add(".");
        startInfo.ArgumentList.Add("--config");

        if (OperatingSystem.IsWindows())
        {
            if (options.DebugLibrary == true)
            {
                startInfo.ArgumentList.Add("Debug");
            }
            else
            {
                // TODO: improve this
                ColourConsole.WriteWarningLine("TODO: Windows Jolt build with MSVC only supports Release mode, " +
                    "building Thrive in release mode as well, there won't be debug symbols");

                startInfo.ArgumentList.Add("Release");
            }
        }
        else
        {
            startInfo.ArgumentList.Add(options.DebugLibrary == true ? "Debug" : "RelWithDebInfo");
        }

        startInfo.ArgumentList.Add("--target");
        startInfo.ArgumentList.Add("install");

        startInfo.ArgumentList.Add("-j");

        // TODO: add option to not use all cores
        var cores = Environment.ProcessorCount;
        startInfo.ArgumentList.Add(cores.ToString());

        ColourConsole.WriteDebugLine($"Building using {cores} CPU cores");

        result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, false);

        if (result.ExitCode != 0)
        {
            ColourConsole.WriteErrorLine($"Failed to run compiler through CMake (exit: {result.ExitCode}). " +
                "See above for build output");

            return false;
        }

        if (!CopyBuildResultLibraries(installPath, platform, library))
            return false;

        ColourConsole.WriteSuccessLine($"Successfully compiled library {library}");
        return true;
    }

    private async Task<bool> CreateAPIFolderForBuild(string buildFolder, CancellationToken cancellationToken)
    {
        var apiFolder = Path.Join(buildFolder, APIFolderName);
        Directory.CreateDirectory(apiFolder);

        if (!scriptsAPIFileCreated.Contains(apiFolder))
        {
            if (!await CreateGodotAPIFileInFolder(apiFolder, cancellationToken))
            {
                ColourConsole.WriteErrorLine("API file could not be created");
                return false;
            }

            scriptsAPIFileCreated.Add(apiFolder);
        }

        return true;
    }

    private bool CopyBuildResultLibraries(string installPath, PackagePlatform platform, NativeConstants.Library library)
    {
        if (!Directory.Exists(installPath))
        {
            ColourConsole.WriteErrorLine($"Expected compile target folder doesn't exist: {installPath}");
            return false;
        }

        var target = Path.Combine(NativeConstants.LibraryFolder, platform.ToString().ToLowerInvariant(),
            NativeConstants.GetLibraryVersion(library), LibraryBuildInstallPath(library, platform, GetTag(true)));

        var targetFolder = Path.GetDirectoryName(target) ?? throw new Exception("Failed to get parent folder");

        var source = Path.Combine(installPath, LibraryBuildInstallPath(library, platform, GetTag(true)));

        if (!File.Exists(source))
        {
            ColourConsole.WriteErrorLine($"Expected built library not found: {source}");
            return false;
        }

        Directory.CreateDirectory(targetFolder);
        File.Copy(source, target, true);

        ColourConsole.WriteDebugLine($"Copied {source} -> {target}");
        return true;
    }

    private async Task<bool> BuildPackageWithPodman(PackagePlatform platform, CancellationToken cancellationToken)
    {
        var image = platform is PackagePlatform.Windows or PackagePlatform.Windows32 ?
            BuilderImageNameCross :
            BuilderImageName;

        ColourConsole.WriteNormalLine($"Using builder image: {image} hopefully it has been built");

        var compileInstallFolder = GetDistributableBuildFolderBase(platform);

        Directory.CreateDirectory(compileInstallFolder);

        var apiFolder = Path.GetFullPath("Scripts/GodotAPIData");
        Directory.CreateDirectory(apiFolder);

        // Only create the API file once as it is only needed to be created once as the location is re-used
        if (!scriptsAPIFileCreated.Contains(apiFolder))
        {
            if (!await CreateGodotAPIFileInFolder(apiFolder, cancellationToken))
            {
                ColourConsole.WriteErrorLine("API file could not be created");
                return false;
            }

            scriptsAPIFileCreated.Add(apiFolder);
        }

        var thriveContainerFolder = "/thrive";

        var startInfo = new ProcessStartInfo("podman");

        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--rm");
        startInfo.ArgumentList.Add("-t");

        if (platform is PackagePlatform.Linux or PackagePlatform.LinuxArm64)
            startInfo.ArgumentList.Add(platform == PackagePlatform.LinuxArm64 ? "--arch=arm64" : "--arch=amd64");

        startInfo.ArgumentList.Add($"--volume={Path.GetFullPath(".")}:{thriveContainerFolder}:ro,z");
        startInfo.ArgumentList.Add($"--volume={Path.GetFullPath(compileInstallFolder)}:/install-target:rw,z");

        startInfo.ArgumentList.Add($"--volume={apiFolder}:{APIInContainer}:ro,z");

        if (options.Verbose)
        {
            startInfo.ArgumentList.Add("-e=VERBOSE=1");
        }

        startInfo.ArgumentList.Add(image);

        startInfo.ArgumentList.Add("sh");
        startInfo.ArgumentList.Add("-c");

        var shCommandBuilder = new StringBuilder();

        shCommandBuilder.Append("mkdir /build && cd build && ");

        // Cmake configure inside the container
        shCommandBuilder.Append($"cmake {thriveContainerFolder} ");
        shCommandBuilder.Append("-G Ninja ");
        shCommandBuilder.Append("-DTHRIVE_STAGE_LINUX_ARM64_NATIVE_LIBS=OFF ");

        // ReSharper disable StringLiteralTypo
        var buildType = "Distribution";

        if (options.DebugLibrary == true)
        {
            ColourConsole.WriteDebugLine("Creating a debug version of the distributable");
            buildType = "Debug";
            shCommandBuilder.Append("-DGODOTCPP_TARGET=template_debug ");
        }
        else
        {
            shCommandBuilder.Append("-DTHRIVE_DISTRIBUTION=ON ");
            shCommandBuilder.Append("-DGODOTCPP_TARGET=template_release ");
        }

        shCommandBuilder.Append($"-DCMAKE_BUILD_TYPE={buildType} ");

        var isLinuxArm64 = platform == PackagePlatform.LinuxArm64;

        if (!isLinuxArm64)
        {
            shCommandBuilder.Append("-DTHRIVE_AVX=ON ");
        }
        else
        {
            shCommandBuilder.Append("-DTHRIVE_AVX=OFF ");
        }

        shCommandBuilder.Append($"-DTHRIVE_GODOT_API_FILE={APIInContainer} ");

        // We explicitly enable LTO with compiler flags when we want as CMake when testing LTO seems to ignore a bunch
        // of flags
        // TODO: figure out how to get the Jolt interprocedural check to work (now fails with trying to link the wrong
        // standard library). Might be related to the compiler checks that fail below.
        shCommandBuilder.Append("-DINTERPROCEDURAL_OPTIMIZATION=ON ");

        shCommandBuilder.Append("-DCMAKE_INSTALL_PREFIX=/install-target ");

        if (!isLinuxArm64)
        {
            // ReSharper disable once CommentTypo
            // Specify the CPU type to tune for and make available instructions for checking the available instructions
            // (_xgetbv)
            shCommandBuilder.Append("-DCMAKE_CXX_FLAGS=-march=sandybridge ");
        }

        // The container only has lld (and the compiler is clang so LTO works with it)
        shCommandBuilder.Append("-DTHRIVE_LINKER=lld ");

        switch (platform)
        {
            case PackagePlatform.Linux:
            case PackagePlatform.LinuxArm64:
            {
                shCommandBuilder.Append("-DCMAKE_CXX_COMPILER=clang++ ");
                shCommandBuilder.Append("-DCMAKE_C_COMPILER=clang ");
                shCommandBuilder.Append("-DCMAKE_CXX_COMPILER_AR=/usr/bin/llvm-ar ");

                break;
            }

            case PackagePlatform.Windows:
            {
                // Cross compiling to windows
                shCommandBuilder.Append("-DCMAKE_SYSTEM_NAME=Windows ");
                shCommandBuilder.Append("-DCMAKE_SYSTEM_PROCESSOR=x86 ");

                shCommandBuilder.Append($"-DCMAKE_CXX_COMPILER={ContainerTool.CrossCompilerClangName} ");
                shCommandBuilder.Append($"-DCMAKE_C_COMPILER={ContainerTool.CrossCompilerClangName} ");

                shCommandBuilder.Append("-DCMAKE_SHARED_LINKER_FLAGS='-static -lc++ -lc++abi' ");

                break;
            }

            case PackagePlatform.Windows32:
            {
                // TODO: it's not really tested but it should work the same (with slightly tweaked tool names as the
                // 64-bit version)
                shCommandBuilder.Append("-DCMAKE_SYSTEM_NAME=Windows ");
                shCommandBuilder.Append("-DCMAKE_SYSTEM_PROCESSOR=x86 ");

                shCommandBuilder.Append($"-DCMAKE_CXX_COMPILER={ContainerTool.CrossCompilerClangName32Bit} ");
                shCommandBuilder.Append($"-DCMAKE_C_COMPILER={ContainerTool.CrossCompilerClangName32Bit} ");

                shCommandBuilder.Append("-DCMAKE_SHARED_LINKER_FLAGS='-static -lc++ -lc++abi' ");

                throw new NotImplementedException("TODO: test (this was written based on the 64-bit windows version)");
            }

            case PackagePlatform.Mac:
                throw new NotSupportedException("Mac builds must be made natively on a mac");
            case PackagePlatform.Web:
                throw new NotImplementedException("This is not done yet");
            default:
                throw new ArgumentOutOfRangeException(nameof(platform), platform, null);
        }

        // ReSharper restore StringLiteralTypo

        // Cmake build inside the container; non-ARM64-Linux targets also build a non-AVX Nehalem pass
        var buildCount = !isLinuxArm64 ? 2 : 1;
        for (int i = 0; i < buildCount; ++i)
        {
            if (i > 0)
            {
                // No AVX build
                shCommandBuilder.Append($"&& cmake {thriveContainerFolder} ");
                shCommandBuilder.Append("-DTHRIVE_AVX=OFF ");

                // Also older target CPU to not use as advanced instructions elsewhere which would cause an issue
                // Nehalem is absolutely the oldest CPU architecture to have SSE 4.2
                shCommandBuilder.Append("-DCMAKE_CXX_FLAGS=-march=nehalem ");
            }

            shCommandBuilder.Append("&& cmake ");

            shCommandBuilder.Append("--build ");
            shCommandBuilder.Append(". ");
            shCommandBuilder.Append("--config ");

            shCommandBuilder.Append(buildType);

            shCommandBuilder.Append(" --target ");
            shCommandBuilder.Append("install ");

            shCommandBuilder.Append("-j ");

            // TODO: add option to not use all cores
            shCommandBuilder.Append(Environment.ProcessorCount.ToString());
            shCommandBuilder.Append(' ');
        }

        startInfo.ArgumentList.Add(shCommandBuilder.ToString());

        ColourConsole.WriteNormalLine("Compiling inside the container...");

        var result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, false);

        if (result.ExitCode != 0)
        {
            ColourConsole.WriteErrorLine($"Failed to run compile in container (exit: {result.ExitCode}). " +
                "Is the container built and available or did an unexpected error happen inside the container?");

            return false;
        }

        ColourConsole.WriteSuccessLine("Build inside container succeeded");
        var libraries = options.Libraries ?? DefaultLibraries;

        var baseTag = options.DebugLibrary == true ? PrecompiledTag.Debug : PrecompiledTag.None;

        if (options.DebugLibrary != true)
        {
            ColourConsole.WriteInfoLine(
                "Extracting symbols (requires compiled Breakpad on the host) and stripping binaries");

            foreach (var library in libraries)
            {
                foreach (var tag in GetVariantTags(baseTag, platform))
                {
                    var source = GetPathToDistributableTempDll(library, platform, tag);

                    if (!await ExtractSymbols(source, platform, cancellationToken))
                        return false;
                }
            }
        }
        else
        {
            ColourConsole.WriteNormalLine("Skipping symbol extraction for debug build");
        }

        ColourConsole.WriteInfoLine("Copying built libraries to the right folder");

        foreach (var library in libraries)
        {
            var version = NativeConstants.GetLibraryVersion(library);

            foreach (var tag in GetVariantTags(baseTag, platform))
            {
                var target = NativeConstants.GetPathToLibraryDll(library, platform, version, true, tag);

                var targetFolder = Path.GetDirectoryName(target);

                if (string.IsNullOrEmpty(targetFolder))
                    throw new Exception("Couldn't get folder from library install path");

                Directory.CreateDirectory(targetFolder);

                var source = GetPathToDistributableTempDll(library, platform, tag);

                File.Copy(source, target, true);

                ColourConsole.WriteDebugLine($"Copied {source} -> {target}");

                if (options.DebugLibrary != true)
                {
                    await BinaryHelpers.Strip(target, cancellationToken);

                    ColourConsole.WriteNormalLine($"Stripped installed library at {target}");
                }
                else
                {
                    ColourConsole.WriteDebugLine("Not stripping a debug library");
                }

                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        ColourConsole.WriteSuccessLine("Successfully prepared native libraries for distribution");

        return true;
    }

    private async Task<bool> ExtractSymbols(string binary, PackagePlatform platform,
        CancellationToken cancellationToken)
    {
        ColourConsole.WriteDebugLine($"Performing extraction on library: {binary}");

        if (platform == PackagePlatform.Mac)
        {
            // Mac needs to run extraction separately for each architecture

            foreach (var architecture in MacArchitectures)
            {
                symbolHandler.ExtractSpecificArchitecture = architecture;

                if (!await symbolHandler.ExtractSymbols(binary, "./", false, cancellationToken))
                {
                    ColourConsole.WriteErrorLine($"Symbol extraction failed (mac architecture: {architecture}. " +
                        "Are breakpad tools installed at the expected path?");

                    return false;
                }
            }

            symbolHandler.ExtractSpecificArchitecture = null;
        }
        else
        {
            if (!await symbolHandler.ExtractSymbols(binary, "./",
                    platform is PackagePlatform.Windows or PackagePlatform.Windows32, cancellationToken))
            {
                ColourConsole.WriteErrorLine(
                    "Symbol extraction failed. Are breakpad tools installed at the expected path?");

                return false;
            }
        }

        return true;
    }

    private async Task<bool> PackageForMac(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsMacOS())
            throw new InvalidOperationException("This platform is not supported (only mac can create mac builds)");

        ColourConsole.WriteWarningLine(
            "Creating Mac builds is only supported on Apple Silicon (M1 and newer) and may " +
            "not work on other Macs");

        if (!options.DisableLocalAvx)
        {
            ColourConsole.WriteNormalLine("Mac builds never use AVX");
        }

        var platform = PackagePlatform.Mac;
        var compileBaseFolder = Path.GetFullPath(GetDistributableBuildFolderBase(platform));
        var baseInstallFolder = Path.Join(compileBaseFolder, "install");

        var armInstallFolder = Path.Join(baseInstallFolder, "arm");
        var intelInstallFolder = Path.Join(baseInstallFolder, "intel");

        // Setup all the needed folders
        Directory.CreateDirectory(compileBaseFolder);
        Directory.CreateDirectory(armInstallFolder);
        Directory.CreateDirectory(intelInstallFolder);

        await CreateAPIFolderForBuild(compileBaseFolder, cancellationToken);

        ColourConsole.WriteNormalLine("Performing build for Intel architecture");

        // ReSharper disable StringLiteralTypo
        var cmakeCommon = new List<string>
        {
            "-DTHRIVE_AVX=OFF",
            options.DebugLibrary == true ? "-DCMAKE_BUILD_TYPE=Debug" : "-DCMAKE_BUILD_TYPE=Distribution",
            options.DebugLibrary == true ? "-DGODOTCPP_TARGET=template_debug" : "-DGODOTCPP_TARGET=template_release",
        };

        if (options.DebugLibrary != true)
        {
            cmakeCommon.Add("-DTHRIVE_DISTRIBUTION=ON");
        }
        else
        {
            cmakeCommon.Add("-DTHRIVE_DISTRIBUTION=OFF");
        }

        if (!string.IsNullOrEmpty(options.Compiler))
            cmakeCommon.Add($"-DCMAKE_CXX_COMPILER={options.Compiler}");

        if (!string.IsNullOrEmpty(options.CCompiler))
            cmakeCommon.Add($"-DCMAKE_C_COMPILER={options.CCompiler}");

        // ReSharper restore StringLiteralTypo

        if (!string.IsNullOrEmpty(options.CmakeGenerator))
        {
            cmakeCommon.Add("-G");
            cmakeCommon.Add(options.CmakeGenerator);
        }

        cmakeCommon.Add(Path.GetFullPath("."));

        var startInfo = new ProcessStartInfo("cmake")
        {
            WorkingDirectory = compileBaseFolder,
        };

        foreach (var common in cmakeCommon)
        {
            startInfo.ArgumentList.Add(common);
        }

        // ReSharper disable StringLiteralTypo
        startInfo.ArgumentList.Add($"-DCMAKE_INSTALL_PREFIX={intelInstallFolder}");
        startInfo.ArgumentList.Add("-DCMAKE_OSX_ARCHITECTURES=x86_64");
        startInfo.ArgumentList.Add("-DCMAKE_CXX_FLAGS=-march=sandybridge");

        // ReSharper restore StringLiteralTypo

        var result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, false);

        if (result.ExitCode != 0)
        {
            ColourConsole.WriteErrorLine($"CMake configuration failed (exit: {result.ExitCode}). " +
                "Do you have the required build tools installed?");

            return false;
        }

        ColourConsole.WriteInfoLine("Compiling Intel version");

        if (!await RunMacIndividualBuild(compileBaseFolder, cancellationToken))
            return false;

        ColourConsole.WriteSuccessLine("Compiled mac libraries for Intel architecture");

        // Apple Silicon build next
        ColourConsole.WriteNormalLine("Performing build for Apple Silicon (ARM) architecture");

        startInfo = new ProcessStartInfo("cmake")
        {
            WorkingDirectory = compileBaseFolder,
        };

        foreach (var common in cmakeCommon)
        {
            startInfo.ArgumentList.Add(common);
        }

        // ReSharper disable StringLiteralTypo
        startInfo.ArgumentList.Add($"-DCMAKE_INSTALL_PREFIX={armInstallFolder}");
        startInfo.ArgumentList.Add("-DCMAKE_OSX_ARCHITECTURES=arm64");
        startInfo.ArgumentList.Add("-DCMAKE_CXX_FLAGS=");

        // ReSharper restore StringLiteralTypo

        result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, false);

        if (result.ExitCode != 0)
        {
            ColourConsole.WriteErrorLine($"CMake configuration failed (exit: {result.ExitCode}). " +
                "Do you have the required build tools installed?");

            return false;
        }

        ColourConsole.WriteInfoLine("Compiling Arm version");

        if (!await RunMacIndividualBuild(compileBaseFolder, cancellationToken))
            return false;

        ColourConsole.WriteSuccessLine("Compiled mac libraries for Apple Silicon (ARM) architecture");
        ColourConsole.WriteInfoLine("All architectures compiled, will combine into single files next");

        // Then some lipo action
        ColourConsole.WriteNormalLine("Combining builds");

        var libraries = options.Libraries ?? DefaultLibraries;
        var tag = PrecompiledTag.WithoutAvx;

        if (options.DebugLibrary == true)
            tag |= PrecompiledTag.Debug;

        foreach (var library in libraries)
        {
            var name = NativeConstants.GetLibraryDllName(library, platform, tag);

            ColourConsole.WriteNormalLine($"Lipo-ing: {name}");

            var target = Path.Join(baseInstallFolder, LibraryBuildInstallPath(library, platform, tag));

            Directory.CreateDirectory(Path.GetDirectoryName(target) ??
                throw new Exception("Couldn't detect target folder"));

            if (File.Exists(target))
                File.Delete(target);

            startInfo = new ProcessStartInfo("lipo");
            startInfo.ArgumentList.Add("-create");
            startInfo.ArgumentList.Add("-output");
            startInfo.ArgumentList.Add(Path.GetFullPath(target));
            startInfo.ArgumentList.Add(Path.GetFullPath(Path.Join(armInstallFolder,
                LibraryBuildInstallPath(library, platform, tag))));
            startInfo.ArgumentList.Add(Path.GetFullPath(Path.Join(intelInstallFolder,
                LibraryBuildInstallPath(library, platform, tag))));

            result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, false);

            if (result.ExitCode != 0)
            {
                ColourConsole.WriteErrorLine($"Failed to run lipo to combine libraries (exit: {result.ExitCode})");
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        ColourConsole.WriteSuccessLine("Successfully combined libraries");

        ColourConsole.WriteNormalLine("Handling debug symbols");

        if (options.DebugLibrary != true)
        {
            ColourConsole.WriteInfoLine(
                "Extracting symbols (requires compiled Breakpad installed) and stripping binaries");

            foreach (var library in libraries)
            {
                // There isn't a foreach loop here as mac never uses avx

                var source = Path.Join(baseInstallFolder, LibraryBuildInstallPath(library, platform, tag));

                ColourConsole.WriteDebugLine($"Performing extraction on library: {source}");

                if (!await ExtractSymbols(source, platform, cancellationToken))
                {
                    return false;
                }
            }
        }
        else
        {
            ColourConsole.WriteNormalLine("Skipping symbol extraction for debug build");
        }

        cancellationToken.ThrowIfCancellationRequested();

        ColourConsole.WriteInfoLine("Copying built libraries to the right folder");

        foreach (var library in libraries)
        {
            var version = NativeConstants.GetLibraryVersion(library);

            // Mac has only non-avx variants so need to copy just one thing per library

            var target = NativeConstants.GetPathToLibraryDll(library, platform, version, true, tag);

            var targetFolder = Path.GetDirectoryName(target) ??
                throw new Exception("Couldn't get folder from library install path");

            Directory.CreateDirectory(targetFolder);

            var source = Path.Join(baseInstallFolder, LibraryBuildInstallPath(library, platform, tag));

            File.Copy(source, target, true);

            ColourConsole.WriteDebugLine($"Copied {source} -> {target}");

            if (options.DebugLibrary != true)
            {
                await BinaryHelpers.Strip(target, cancellationToken);

                ColourConsole.WriteNormalLine($"Stripped installed library at {target}");
            }
            else
            {
                ColourConsole.WriteDebugLine("Not stripping a debug library");
            }
        }

        ColourConsole.WriteSuccessLine("Successfully created Mac distributable library builds");
        return true;
    }

    private async Task<bool> RunMacIndividualBuild(string folder, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("cmake")
        {
            WorkingDirectory = folder,
        };

        startInfo.ArgumentList.Add("--build");

        startInfo.ArgumentList.Add(".");

        startInfo.ArgumentList.Add("--config");
        startInfo.ArgumentList.Add(options.DebugLibrary == true ? "Debug" : "Distribution");

        startInfo.ArgumentList.Add("--target");
        startInfo.ArgumentList.Add("install");

        startInfo.ArgumentList.Add("-j");
        startInfo.ArgumentList.Add(Environment.ProcessorCount.ToString());

        var result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, false);

        if (result.ExitCode != 0)
        {
            ColourConsole.WriteErrorLine($"CMake build failed (exit: {result.ExitCode})");
            return false;
        }

        ColourConsole.WriteNormalLine("Part of mac compile succeeded");
        return true;
    }

    private async Task<bool> CreateGodotAPIFileInFolder(string folder, CancellationToken cancellationToken)
    {
        if (!options.PrepareGodotAPI)
            return true;

        ColourConsole.WriteInfoLine("Preparing Godot API file");

        if (!await PackageTool.CheckGodotIsAvailable(cancellationToken))
        {
            ColourConsole.WriteErrorLine("Cannot generate Godot API file due to Godot being missing");
            return false;
        }

        if (!Directory.Exists(folder))
            throw new ArgumentException("Folder doesn't exist (must exist before calling this)", nameof(folder));

        // Create a temp folder to only update the real file when it has changed
        var temporaryFolder = Path.Combine(folder, "tmpOutput");

        Directory.CreateDirectory(temporaryFolder);

        var startInfo = new ProcessStartInfo(GodotExecutable.RequiredPath)
        {
            WorkingDirectory = temporaryFolder,
        };

        startInfo.ArgumentList.Add("--headless");

        startInfo.ArgumentList.Add("--dump-extension-api");

        // ReSharper disable once StringLiteralTypo
        startInfo.ArgumentList.Add("--dump-gdextension-interface");

        var result = await ProcessRunHelpers.RunProcessAsync(startInfo, cancellationToken, true);

        try
        {
            if (result.ExitCode != 0)
            {
                ColourConsole.WriteErrorLine(
                    $"Failed to generate Godot API file (exit: {result.ExitCode}). Output: {result.FullOutput}");

                return false;
            }

            if (!File.Exists(Path.Combine(temporaryFolder, GodotAPIFileName)))
            {
                ColourConsole.WriteErrorLine($"Expected Godot API file not created in {temporaryFolder}");
                return false;
            }

            // Copy Godot API to the real target folder if it is missing
            bool copied = await FileUtilities.MoveIfHashIsDifferent(Path.Combine(temporaryFolder, GodotAPIFileName),
                Path.Combine(folder, GodotAPIFileName), cancellationToken);

            // This is an inappropriate change as it would skip the side effects
            // ReSharper disable once ConvertIfToOrExpression
            if (await FileUtilities.MoveIfHashIsDifferent(Path.Combine(temporaryFolder, GodotAPIHeaderFileName),
                    Path.Combine(folder, GodotAPIHeaderFileName), cancellationToken))
            {
                copied = true;
            }

            if (!copied)
            {
                ColourConsole.WriteInfoLine("Godot API file was already up to date, not copying new file");
            }
            else
            {
                ColourConsole.WriteNormalLine("Created Godot API file");
            }
        }
        finally
        {
            // Clean up the temporary folder
            Directory.Delete(temporaryFolder, true);
        }

        return true;
    }

    private async Task<bool?> CheckAndUpload(NativeConstants.Library library, PackagePlatform platform,
        CancellationToken cancellationToken)
    {
        var version = NativeConstants.GetLibraryVersion(library);

        var baseTag = options.DebugLibrary == true ? PrecompiledTag.Debug : PrecompiledTag.None;

        bool uploaded = false;

        foreach (var tag in GetVariantTags(baseTag, platform))
        {
            if (platform == PackagePlatform.Mac && (tag & PrecompiledTag.WithoutAvx) == 0)
            {
                ColourConsole.WriteNormalLine("Not trying to upload Mac with AVX as that is an unused configuration");
                continue;
            }

            var file = NativeConstants.GetPathToLibraryDll(library, platform, version, true, tag);

            if (!File.Exists(file))
            {
                ColourConsole.WriteWarningLine($"Skip checking uploading file that is missing locally: {file}");

                // For now this is not considered an error
                return null;
            }

            if (string.IsNullOrEmpty(options.Key))
            {
                ColourConsole.WriteErrorLine("Key to access ThriveDevCenter is a required parameter");

                // Explicit fail to stop trying
                return false;
            }

            var result = await UploadLocalLibrary(library, platform, version, tag, file, cancellationToken);

            if (result == false)
                return false;

            if (result == true)
                uploaded = true;
        }

        return uploaded ? uploaded : null;
    }

    private async Task<bool?> UploadLocalLibrary(NativeConstants.Library library, PackagePlatform platform,
        string version, PrecompiledTag tags, string file,
        CancellationToken cancellationToken)
    {
        using var httpClient = GetDevCenterClient();

        ColourConsole.WriteDebugLine($"Checking if we should upload {library}:{version}:{platform}:{tags}");

        var checkUrl = new Uri(await GetBaseRemoteUrlForLibrary(library), "offerVersion");

        var precompiledInitialData = new PrecompiledObjectVersionDTO
        {
            Version = version,
            Platform = platform,
            Tags = tags,
        };

        // Check if the library already exists
        ColourConsole.WriteDebugLine($"Checking if should upload, requesting: {checkUrl}");
        var response = await httpClient.PostAsJsonAsync(checkUrl, precompiledInitialData, cancellationToken);

        response.EnsureSuccessStatusCode();

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            // No preference to change the result
            return null;
        }

        if (response.StatusCode == HttpStatusCode.OK)
        {
            ColourConsole.WriteInfoLine(
                $"About to start uploading {library} for {platform} (file: {file}) that is missing from the server");

            ColourConsole.WriteNormalLine("Library uncompressed size is: " + new FileInfo(file).Length.BytesToMiB(3));

            if (!await ConsoleHelpers.WaitForInputToContinue(cancellationToken))
            {
                ColourConsole.WriteNormalLine("Canceling upload");
                return false;
            }

            ColourConsole.WriteNormalLine("Upload accepted");

            if (!await UploadLibraryToServer(library, platform, file, precompiledInitialData, cancellationToken))
            {
                throw new Exception("Uploading library to the server failed");
            }

            return true;
        }

        throw new Exception($"Unknown result code from offer response: {response.StatusCode}");
    }

    private async Task<Uri> GetBaseRemoteUrlForLibrary(NativeConstants.Library library)
    {
        switch (library)
        {
            case NativeConstants.Library.ThriveNative:
            {
                var nativeId = await thriveNativePrecompiledId.Value;

                return new Uri(new Uri(options.Url), $"api/v1/PrecompiledObject/{nativeId}/versions/");
            }

            case NativeConstants.Library.EarlyCheck:
            {
                var nativeId = await earlyCheckPrecompiledId.Value;

                return new Uri(new Uri(options.Url), $"api/v1/PrecompiledObject/{nativeId}/versions/");
            }

            case NativeConstants.Library.ThriveExtension:
            {
                var nativeId = await thriveExtensionPrecompiledId.Value;

                return new Uri(new Uri(options.Url), $"api/v1/PrecompiledObject/{nativeId}/versions/");
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(library), library, null);
        }
    }

    private async Task<long> GetThriveNativeLibraryId()
    {
        using var httpClient = GetDevCenterClient();

        var data = await httpClient.GetFromJsonAsync<PrecompiledObjectDTO>(
            "api/v1/PrecompiledObject/byName/ThriveNative");

        if (data == null)
            throw new NullDecodedJsonException();

        ColourConsole.WriteDebugLine($"Determined that ThriveNative's precompiled ID is {data.Id}");

        return data.Id;
    }

    private async Task<long> GetEarlyCheckLibraryId()
    {
        using var httpClient = GetDevCenterClient();

        var data = await httpClient.GetFromJsonAsync<PrecompiledObjectDTO>(
            "api/v1/PrecompiledObject/byName/ThriveEarlyCheck");

        if (data == null)
            throw new NullDecodedJsonException();

        ColourConsole.WriteDebugLine($"Determined that Early Check's precompiled ID is {data.Id}");

        return data.Id;
    }

    private async Task<long> GetThriveExtensionLibraryId()
    {
        using var httpClient = GetDevCenterClient();

        var data = await httpClient.GetFromJsonAsync<PrecompiledObjectDTO>(
            "api/v1/PrecompiledObject/byName/ThriveExtension");

        if (data == null)
            throw new NullDecodedJsonException();

        ColourConsole.WriteDebugLine($"Determined that ThriveExtension's precompiled ID is {data.Id}");

        return data.Id;
    }

    private async Task<bool> UploadLibraryToServer(NativeConstants.Library library, PackagePlatform platform,
        string filePath,
        PrecompiledObjectVersionDTO precompiledData, CancellationToken cancellationToken)
    {
        // Prepare a compressed version for upload
        ColourConsole.WriteInfoLine("Preparing a compressed version of the library for upload");

        var compressedLocation = filePath + ".br";

        await CompressLibrary(filePath, compressedLocation, cancellationToken);

        precompiledData.Size = new FileInfo(compressedLocation).Length;
        ColourConsole.WriteDebugLine($"Size of compressed library: {precompiledData.Size}");

        // Verify it decompresses to the same file
        var originalHash =
            FileUtilities.HashToHex(await FileUtilities.CalculateSha256OfFile(filePath, cancellationToken));

        var decompressedHash = await CalculateDecompressedHash(compressedLocation, cancellationToken);

        if (originalHash != decompressedHash)
            throw new Exception("Decompressed hash doesn't match original hash");

        ColourConsole.WriteWarningLine("Beginning upload... Canceling is no longer possible, otherwise a " +
            "non-uploaded library will persist on the DevCenter");

        ColourConsole.WriteNormalLine("Deleting such an item requires going to the DevCenter web app and " +
            "doing it manually");

        ColourConsole.WriteNormalLine("Fetching an upload URL");

        using var devCenterClient = GetDevCenterClient();

        var baseUrl = await GetBaseRemoteUrlForLibrary(library);
        var uploadRequestUrl = new Uri(baseUrl, "startUpload");

        cancellationToken.ThrowIfCancellationRequested();

        // We no longer want to cancel once we have reserved the precompiled object version
        // ReSharper disable once MethodSupportsCancellation
        var response = await devCenterClient.PostAsJsonAsync(uploadRequestUrl, precompiledData);

        // ReSharper disable once MethodSupportsCancellation
        var content = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            ColourConsole.WriteErrorLine($"Failed to request upload start for a library, response: {content}");
            ColourConsole.WriteNormalLine(
                "No precompiled object version should have been created yet so retry is possible");
            return false;
        }

        var uploadResponse = JsonSerializer.Deserialize<UploadRequestResponse>(content,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new NullDecodedJsonException();

        ColourConsole.WriteNormalLine("Got URL to upload to");

        ColourConsole.WriteNormalLine("Uploading data, this may take a while if the precompiled object is large");

        // We upload at most like 10 native libs, so a few re-created clients is not a problem here.

        // ReSharper disable once ShortLivedHttpClient
        using var normalClient = new HttpClient();

        bool uploaded = false;

        for (int i = 0; i < 10; ++i)
        {
            if (i > 0)
            {
                ColourConsole.WriteNormalLine("Will retry upload in 15 seconds...");

                // Again, don't want to pass the cancellation token to not cancel out of the retry
                // ReSharper disable once MethodSupportsCancellation
                await Task.Delay(TimeSpan.FromSeconds(i * 15));
            }

            // We have created the item already, do not cancel
            // ReSharper disable once MethodSupportsCancellation
            response = await normalClient.PutAsync(uploadResponse.UploadUrl,
                new StreamContent(File.OpenRead(compressedLocation)));

            if (!response.IsSuccessStatusCode)
            {
                ColourConsole.WriteErrorLine("Failed to send file to remote storage. Will retry a few times");

                // We want to read the error without canceling out of the retry process
                // ReSharper disable once MethodSupportsCancellation
                var responseContent = await response.Content.ReadAsStringAsync();

                ColourConsole.WriteWarningLine(
                    $"Put of file content to URL failed: {uploadResponse.UploadUrl}, {response.StatusCode}, " +
                    $"response: {responseContent}");

                continue;
            }

            uploaded = true;
            ColourConsole.WriteNormalLine("Uploaded to storage. Reporting success...");
            break;
        }

        if (!uploaded)
        {
            ColourConsole.WriteErrorLine("Ran out of retries to upload to remote storage. Precompiled object is " +
                "already reserved and requires manual action on the DevCenter to clear for a retry.");
            return false;
        }

        // Report upload success
        ColourConsole.WriteInfoLine("Reporting our upload success to the DevCenter");
        var successReportUrl = new Uri(baseUrl, "finishUpload");

        // Definitely don't cancel after uploading to the remote storage
        // ReSharper disable once MethodSupportsCancellation
        response = await devCenterClient.PostAsJsonAsync(successReportUrl, new TokenForm
        {
            Token = uploadResponse.VerifyToken,
        });

        if (!response.IsSuccessStatusCode)
        {
            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);

            ColourConsole.WriteWarningLine($"Response: {responseContent}");

            ColourConsole.WriteErrorLine("The DevCenter didn't accept our report of upload success. As the object " +
                "is already created retrying request manual deleting of the previous attempt on the DevCenter");

            return false;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            ColourConsole.WriteSuccessLine("Upload succeeded, but cancellation was requested, stopping now");
            cancellationToken.ThrowIfCancellationRequested();
        }

        ColourConsole.WriteSuccessLine(
            $"Successfully uploaded {library} for {platform} with size of: {precompiledData.Size.BytesToMiB()}");
        return true;
    }

    private async Task CompressLibrary(string filePath, string compressedLocation, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(compressedLocation);

        if (!string.IsNullOrEmpty(folder))
        {
            ColourConsole.WriteDebugLine($"Compressing {filePath} to a location in folder: {folder}");
            Directory.CreateDirectory(folder);
        }

        await using var writer = File.Create(compressedLocation);

        await using var reader = File.OpenRead(filePath);

        await using var compressor = new BrotliStream(writer, CompressionLevel.Optimal);

        await reader.CopyToAsync(compressor, cancellationToken);

        ColourConsole.WriteSuccessLine($"Created compressed file: {compressedLocation}");
    }

    private async Task<string> CalculateDecompressedHash(string filePath, CancellationToken cancellationToken)
    {
        await using var reader = File.OpenRead(filePath);

        await using var decompressor = new BrotliStream(reader, CompressionMode.Decompress);

        var hash = await SHA256.Create().ComputeHashAsync(decompressor, cancellationToken);
        return FileUtilities.HashToHex(hash);
    }

    private Task<bool> UploadMissingSymbolsToServer(CancellationToken cancellationToken)
    {
        var uploader = new SymbolUploader(options, "./");

        return uploader.Run(cancellationToken);
    }

    private async Task<bool> DownloadLibraryIfMissing(NativeConstants.Library library, PackagePlatform platform,
        CancellationToken cancellationToken)
    {
        var version = NativeConstants.GetLibraryVersion(library);

        var baseTag = options.DebugLibrary == true ? PrecompiledTag.Debug : PrecompiledTag.None;

        foreach (var tag in GetVariantTags(baseTag, platform))
        {
            // Mac doesn't have AVX-using builds
            if (platform == PackagePlatform.Mac && (tag & PrecompiledTag.WithoutAvx) == 0)
            {
                ColourConsole.WriteDebugLine("Mac doesn't have AVX builds, skipping");
                continue;
            }

            var file = NativeConstants.GetPathToLibraryDll(library, platform, version, true, tag);

            if (File.Exists(file))
            {
                ColourConsole.WriteNormalLine($"Library already exists, skipping download of: {file}");
                return true;
            }

            var directory = Path.GetDirectoryName(file);

            if (string.IsNullOrEmpty(directory))
                throw new Exception("Failed to determine the folder the library should be in");

            Directory.CreateDirectory(directory);

            if ((tag & PrecompiledTag.Debug) != 0)
            {
                ColourConsole.WriteNormalLine("Will try to download a debug version of the library");
            }

            if (!await DownloadRemoteLibrary(library, platform, version, tag, file, cancellationToken))
                return false;
        }

        return true;
    }

    private async Task<bool> DownloadRemoteLibrary(NativeConstants.Library library, PackagePlatform platform,
        string version, PrecompiledTag tags, string targetFile, CancellationToken cancellationToken)
    {
        using var httpClient = GetDevCenterClient();

        ColourConsole.WriteNormalLine(
            $"Checking if the precompiled object {library}:{version}:{platform}:{tags} is available");

        // Use the link endpoint to not get auto redirect
        var fetchUrl = new Uri(await GetBaseRemoteUrlForLibrary(library),
            $"{version}/{(int)platform}/{(int)tags}/link");

        var response = await httpClient.GetAsync(fetchUrl, cancellationToken);

        var content = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.StatusCode != HttpStatusCode.OK)
        {
            ColourConsole.WriteErrorLine(
                $"Library is not available for download, or a server error occurred, response: {content}");
            return false;
        }

        var downloadUrl = content;

        ColourConsole.WriteInfoLine($"Downloading {library} for {platform} version: {version}");

        // Download the file without sending the authentication headers used for the DevCenter
        using var normalClient = new HttpClient();

        var stopwatch = Stopwatch.StartNew();

        // Retry a few times in case the storage is not available
        for (int i = 0; i < 10; ++i)
        {
            if (i > 0)
            {
                ColourConsole.WriteNormalLine("Will retry download in 15 seconds...");
                await Task.Delay(TimeSpan.FromSeconds(i * 15), cancellationToken);
            }

            bool memoryBuffer = i % 2 != 0;

            try
            {
                stopwatch.Restart();

                var completion = HttpCompletionOption.ResponseHeadersRead;

                if (memoryBuffer)
                {
                    ColourConsole.WriteNormalLine("Using memory buffer for download");
                    completion = HttpCompletionOption.ResponseContentRead;
                }

                using var download = await httpClient.GetAsync(downloadUrl, completion,
                    cancellationToken);

                download.EnsureSuccessStatusCode();

                // Write asynchronously while downloading data to not need to store the entire thing in memory
                await using var writer = File.Create(targetFile);

                await using var readStream = await download.Content.ReadAsStreamAsync(cancellationToken);

                if (memoryBuffer)
                {
                    // Check buffer size
                    var length = download.Content.Headers.ContentLength ?? -1;
                    ColourConsole.WriteDebugLine($"Download header size: {length}");

                    if (readStream.Length != length)
                    {
                        throw new Exception(
                            $"Downloaded file size doesn't match the header size {readStream.Length} != {length}");
                    }
                }

                // And also compress while downloading as a compressed form of the data is not needed on disk for
                // anything, so it would just take up unnecessary space
                await using var decompressor = new BrotliStream(readStream, CompressionMode.Decompress);

                await decompressor.CopyToAsync(writer, cancellationToken);

                await writer.FlushAsync(cancellationToken);

                var size = new FileInfo(targetFile).Length;
                if (size < 1)
                    throw new Exception("Downloaded file is empty");

                ColourConsole.WriteSuccessLine(
                    $"Successfully downloaded and decompressed the file (size: {size.BytesToMiB()})");
                return true;
            }
            catch (Exception e)
            {
                ColourConsole.WriteErrorLine(
                    $"Error downloading (attempt took: {stopwatch.Elapsed.TotalSeconds:F2}s), " +
                    $"will retry a few times: {e}");
            }
        }

        ColourConsole.WriteErrorLine("Ran out of download retries");
        return false;
    }

    private string GetLocalCMakeInstallTarget(string baseBuildFolder, PackagePlatform platform)
    {
        return Path.Combine(baseBuildFolder, "install", platform.ToString().ToLowerInvariant());
    }

    private string GetDistributableBuildFolderBase(PackagePlatform platform)
    {
        return Path.Join(FolderToWriteDistributableBuildIn, platform.ToString().ToLowerInvariant());
    }

    private void CreateLinkTo(string linkFile, string linkTo)
    {
        if (File.Exists(linkFile))
        {
            ColourConsole.WriteDebugLine($"Removing existing link file: {linkFile}");
            File.Delete(linkFile);
        }

        if (!OperatingSystem.IsWindows() || options.UseSymlinks)
        {
            File.CreateSymbolicLink(linkFile, Path.GetFullPath(linkTo));
        }
        else
        {
            bool fallback = true;

            if (OperatingSystem.IsWindows())
            {
                ColourConsole.WriteWarningLine("Not using symbolic link to install for editor. Any newly " +
                    "compiled library versions may not be visible to the editor without re-running " +
                    "this install command");
                ColourConsole.WriteNormalLine("Symbolic links can be specifically enabled but require " +
                    "administrator privileges on Windows");

                try
                {
                    if (NativeMethods.CreateHardLink(linkFile, Path.GetFullPath(linkTo), IntPtr.Zero))
                    {
                        fallback = false;
                    }
                }
                catch (Exception e)
                {
                    ColourConsole.WriteWarningLine($"Failed to call hardlink creation: {e}");
                }
            }

            if (fallback)
            {
                ColourConsole.WriteWarningLine("Copying library instead of linking. The library won't update " +
                    "without re-running this tool!");
                File.Copy(linkTo, linkFile);
            }
        }

        ColourConsole.WriteDebugLine($"Created link {linkFile} -> {linkTo}");
    }

    private string GetPathToDistributableTempDll(NativeConstants.Library library, PackagePlatform platform,
        PrecompiledTag tags)
    {
        return Path.Combine(GetDistributableBuildFolderBase(platform),
            LibraryBuildInstallPath(library, platform, tags));
    }

    private string LibraryBuildInstallPath(NativeConstants.Library library, PackagePlatform platform,
        PrecompiledTag tags)
    {
        var basePath = options.DebugLibrary == true ? "debug" : "release";

        if (platform is PackagePlatform.Windows or PackagePlatform.Windows32)
        {
            return Path.Combine(basePath, "bin", NativeConstants.GetLibraryDllName(library, platform, tags));
        }

        // This is for Linux
        return Path.Combine(basePath, "lib", NativeConstants.GetLibraryDllName(library, platform, tags));
    }

    private string GetNativeBuildFolder()
    {
        if (options.DebugLibrary == true)
            return "build-debug";

        return "build";
    }

    private HttpClient GetDevCenterClient()
    {
        var client = new HttpClient
        {
            BaseAddress = new Uri(options.Url),
            Timeout = TimeSpan.FromMinutes(1),
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd("Thrive Scripts");

        if (!string.IsNullOrEmpty(options.Key))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Key);
        }

        return client;
    }

    private static class NativeMethods
    {
        // Warning: do NOT use MarshalAs here, as kernel32.dll calls return the BOOL macro, which is by default a 4 byte
        // integer. This is the only place where the marshalling of the bool value is actually correct.
        // This is in general true for Windows native methods.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern bool CreateHardLink(string lpFileName, string lpExistingFileName,
            IntPtr lpSecurityAttributes);
    }
}
