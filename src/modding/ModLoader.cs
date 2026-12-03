using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Godot;
using File = System.IO.File;
using Path = System.IO.Path;

/// <summary>
///   Handles loading mods and autoloading mods and also showing related errors etc. popups
/// </summary>
[GodotAutoload]
public partial class ModLoader : Node
{
    private static ModLoader? instance;
    private static ModInterface? modInterface;

    private readonly List<string> loadedMods = new();

    /// <summary>
    ///   Mods that failed to load, but whose code assembly was still loaded (and can't be unloaded). These are not
    ///   in <see cref="loadedMods"/> so that loading them is retried, but they still need to be processed when they
    ///   are disabled.
    /// </summary>
    private readonly HashSet<string> partiallyLoadedMods = new();

    private readonly Dictionary<string, Assembly> sharedAssembliesForMods = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, IMod> loadedModAssemblies = new();

    private readonly List<string> modDirectoriesForAssemblyLoad = new();

    private readonly List<string> modErrors = new();

    private readonly Lazy<bool> hasAvailableMods = new(() => LoadFirstInstalledModInfo() != null);

    private List<FullModDetails>? workshopMods;

    private bool initialLoad = true;
    private bool firstExecute = true;

    private bool primaryAssemblyResolveRegistered;

    private ModLoader()
    {
        if (Engine.IsEditorHint())
            return;

        instance = this;

        // The reason why mods aren't loaded here already is that this object can't be attached to the scene here
        // yet, so we delay mod loading until this has been attached to the main scene tree
    }

    public static ModLoader Instance => instance ?? throw new InstanceNotLoadedYetException();

    /// <summary>
    ///   The mod interface the game uses to trigger events that mods can react to
    /// </summary>
    public static ModInterface ModInterface => modInterface ?? throw new InstanceNotLoadedYetException();

    /// <summary>
    ///   Set to true if a mod that requires restart is loaded or unloaded
    /// </summary>
    public bool RequiresRestart { get; private set; }

    /// <summary>
    ///   Errors that occurred when loading or unloading mods
    /// </summary>
    public IEnumerable<string> ModErrors => modErrors;

    /// <summary>
    ///   Finds a mod and loads its info
    /// </summary>
    /// <param name="name">The internal (folder) name of the mod</param>
    /// <param name="failureIsError">If true, failure to find a mod is printed out</param>
    /// <returns>The mod details if the mod could be loaded</returns>
    public static FullModDetails? LoadModInfo(string name, bool failureIsError = true)
    {
        foreach (var location in Constants.ModLocations)
        {
            var modsFolder = Path.Combine(location, name);

            using var folder = DirAccess.Open(modsFolder);

            if (folder == null)
                continue;

            if (folder.FileExists(Path.Combine(modsFolder, Constants.MOD_INFO_FILE_NAME)))
            {
                var info = ModManager.LoadModInfo(modsFolder);

                if (info == null)
                {
                    GD.PrintErr("Failed to load info for mod \"", name, "\" from: ", modsFolder);
                    return null;
                }

                if (info.InternalName != name)
                {
                    GD.PrintErr("Mod internal name (", info.InternalName, ") doesn't match name of folder (", name,
                        ")");
                    return null;
                }

                return new FullModDetails(name, modsFolder, info);
            }
        }

        if (failureIsError)
            GD.PrintErr("No folder found for mod: ", name);
        return null;
    }

    public static List<FullModDetails> LoadWorkshopModsList()
    {
        var steamHandler = SteamHandler.Instance;
        if (!steamHandler.IsLoaded)
            return new List<FullModDetails>();

        var result = new List<FullModDetails>();

        foreach (var location in steamHandler.GetWorkshopItemFolders())
        {
            if (!DirAccess.DirExistsAbsolute(location))
            {
                GD.PrintErr("Workshop item folder doesn't exist: ", location);
                continue;
            }

            if (FileAccess.FileExists(Path.Combine(location, Constants.MOD_INFO_FILE_NAME)))
            {
                var info = ModManager.LoadModInfo(location);

                if (info == null)
                {
                    GD.PrintErr("Failed to load info for workshop mod at: ", location);
                    continue;
                }

                result.Add(new FullModDetails(info.InternalName, location, info)
                    { Workshop = true });
            }
            else
            {
                GD.PrintErr("Workshop item folder is missing mod info JSON at: ", location);
            }
        }

        return result;
    }

    public override void _Ready()
    {
        if (Engine.IsEditorHint())
        {
            firstExecute = false;
            return;
        }

        base._Ready();

        if (modInterface != null)
            throw new InvalidOperationException("ModInterface has been created already");

        modInterface = new ModInterface(GetTree());

        if (LaunchOptions.DisableAllMods)
        {
            GD.Print("Skipping initial mod loading due to launch options");
        }
        else
        {
            LoadMods();
        }

        initialLoad = false;
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (firstExecute)
        {
            if (loadedModAssemblies.Count > 0)
            {
                GD.Print("Loading mod Nodes into the scene tree");

                foreach (var tuple in loadedModAssemblies)
                {
                    RunCodeModFirstRunCallbacks(tuple.Value);
                }
            }

            firstExecute = false;
        }
    }

    public void LoadMods()
    {
        var newMods = Settings.Instance.EnabledMods.Value.ToHashSet();

        foreach (var unload in loadedMods.Where(m => !newMods.Contains(m)).ToList())
        {
            GD.Print("Unloading mod: ", unload);
            UnLoadMod(unload);
            loadedMods.Remove(unload);
        }

        foreach (var unload in partiallyLoadedMods.Where(m => !newMods.Contains(m)).ToList())
        {
            GD.Print("Unloading partially loaded mod: ", unload);
            UnLoadMod(unload);
            partiallyLoadedMods.Remove(unload);
        }

        if (newMods.Count < 1)
            return;

        if (!SafeModeStartupHandler.AreModsAllowed())
        {
            GD.PrintErr("Mod loading is disabled due to safe mode startup");
            SafeModeStartupHandler.ModLoadingSkipped = true;
            return;
        }

        bool loadingStarted = false;

        foreach (var load in newMods.Except(loadedMods).ToList())
        {
            var mod = FindMod(load);

            if (mod == null)
            {
                GD.PrintErr("Can't load mod due to failed info reading: ", load);
                modErrors.Add(Localization.Translate("CANT_LOAD_MOD_INFO").FormatSafe(load));
                continue;
            }

            if (!mod.Info.IsCompatibleWithThriveVersion(Constants.Version))
            {
                GD.PrintErr("Mod ", load, " is incompatible with Thrive ", Constants.Version);
                modErrors.Add(Localization.Translate("CANT_LOAD_INCOMPATIBLE_MOD").FormatSafe(load));
                continue;
            }

            if (!loadingStarted)
            {
                UnhandledExceptionLogger.ReportModsEnabled();
                SafeModeStartupHandler.ReportModLoadingStart();
                loadingStarted = true;
            }

            GD.Print("Loading mod: ", load);

            // Failed mods are not recorded as loaded so that loading them is attempted again (for example after
            // fixing a file name)
            if (LoadMod(mod, out bool assemblyLoaded))
            {
                loadedMods.Add(load);
                partiallyLoadedMods.Remove(load);
            }
            else if (assemblyLoaded)
            {
                partiallyLoadedMods.Add(load);
            }
        }

        GD.Print("Mod loading finished");
    }

    public void OnNewWorkshopModsInstalled()
    {
        workshopMods = null;
    }

    public List<string> GetAndClearModErrors()
    {
        var result = ModErrors.ToList();

        modErrors.Clear();

        return result;
    }

    public bool HasEnabledMods()
    {
        return loadedMods.Count > 0 || partiallyLoadedMods.Count > 0;
    }

    public bool HasAvailableMods()
    {
        return hasAvailableMods.Value;
    }

    private static ModInfo? LoadFirstInstalledModInfo()
    {
        foreach (var location in Constants.ModLocations)
        {
            using var currentDirectory = DirAccess.Open(location);

            if (currentDirectory == null)
                continue;

            if (currentDirectory.ListDirBegin() != Error.Ok)
            {
                GD.PrintErr("Failed to begin directory listing");
                continue;
            }

            while (true)
            {
                var item = currentDirectory.GetNext();

                if (string.IsNullOrEmpty(item))
                    break;

                if (!currentDirectory.DirExists(item))
                    continue;

                var modsFolder = Path.Combine(location, item);

                if (currentDirectory.FileExists(Path.Combine(item, Constants.MOD_INFO_FILE_NAME)))
                {
                    var info = ModManager.LoadModInfo(modsFolder);

                    if (info == null)
                    {
                        GD.PrintErr("Failed to load mod info from: ", modsFolder);
                        continue;
                    }

                    currentDirectory.ListDirEnd();
                    return info;
                }
            }

            currentDirectory.ListDirEnd();
        }

        // No mods installed
        return null;
    }

    /// <summary>
    ///   Loads a single mod
    /// </summary>
    /// <param name="info">The mod to load</param>
    /// <param name="assemblyLoaded">
    ///   Set to true if the mod's code assembly was loaded, even if creating the mod instance from it failed
    /// </param>
    /// <returns>
    ///   True if something from the mod was loaded (or the mod has nothing to load), false if everything that the
    ///   mod specified failed to load
    /// </returns>
    private bool LoadMod(FullModDetails info, out bool assemblyLoaded)
    {
        var name = info.InternalName;
        bool loadedSomething = false;
        assemblyLoaded = false;
        bool hasLoadableContent = false;

        if (!string.IsNullOrEmpty(info.Info.PckToLoad))
        {
            hasLoadableContent = true;

            if (LoadPckFile(name, info.Folder, info.Info.PckToLoad!))
                loadedSomething = true;
        }

        if (!string.IsNullOrEmpty(info.Info.ModAssembly))
        {
            hasLoadableContent = true;

            if (LoadModAssembly(name, info, out assemblyLoaded))
                loadedSomething = true;
        }

        if (!hasLoadableContent)
        {
            GD.Print("A mod contained no loadable resources");
            modErrors.Add(Localization.Translate("MOD_HAS_NO_LOADABLE_RESOURCES").FormatSafe(name));

            CheckAndMarkIfModRequiresRestart(info);
            return true;
        }

        // Only mods that actually loaded something can require a restart to unload
        if (loadedSomething || assemblyLoaded)
            CheckAndMarkIfModRequiresRestart(info);

        return loadedSomething;
    }

    /// <summary>
    ///   Loads the code assembly of a mod and creates the mod instance from it
    /// </summary>
    /// <param name="name">Name of the mod</param>
    /// <param name="info">The mod to load the assembly of</param>
    /// <param name="assemblyLoaded">Set to true if the assembly itself was loaded</param>
    /// <returns>True if the assembly was loaded and the mod class was created</returns>
    private bool LoadModAssembly(string name, FullModDetails info, out bool assemblyLoaded)
    {
        assemblyLoaded = false;

        if (!CheckModFileNameCase(name, info.Folder, info.Info.ModAssembly!))
            return false;

        Assembly modAssembly;
        try
        {
            modAssembly = LoadCodeAssembly(Path.Combine(info.Folder, info.Info.ModAssembly!));
        }
        catch (Exception e)
        {
            GD.PrintErr("Could not load mod assembly due to exception: ", e);
            modErrors.Add(Localization.Translate("MOD_ASSEMBLY_LOAD_EXCEPTION").FormatSafe(name, e));
            return false;
        }

        assemblyLoaded = true;

        return CreateModInstance(name, info, modAssembly);
    }

    private void UnLoadMod(string name)
    {
        var info = FindMod(name);

        if (info == null)
        {
            GD.PrintErr("Can't unload mod due to failed info reading: ", name);
            modErrors.Add(Localization.Translate("CANT_LOAD_MOD_INFO").FormatSafe(name));
            return;
        }

        if (loadedModAssemblies.TryGetValue(name, out var mod))
        {
            GD.Print("Unloaded mod contained an assembly, sending it the unload method call");

            try
            {
                if (!mod.Unload())
                {
                    GD.PrintErr("Mod's (", name, ") assembly unload method call failed");
                    modErrors.Add(Localization.Translate("MOD_ASSEMBLY_UNLOAD_CALL_FAILED").FormatSafe(name));
                }
            }
            catch (HarmonyLoadException e)
            {
                GD.PrintErr("Mod's (", name, ") harmony unload failed with an exception: ", e);
                modErrors.Add(Localization.Translate("MOD_HARMONY_UNLOAD_FAILED_EXCEPTION").FormatSafe(name, e));
            }
            catch (Exception e)
            {
                GD.PrintErr("Mod's (", name, ") assembly unload method call failed with an exception: ", e);
                modErrors.Add(Localization.Translate("MOD_ASSEMBLY_UNLOAD_CALL_FAILED_EXCEPTION")
                    .FormatSafe(name, e));
            }

            loadedModAssemblies.Remove(name);

            // Unset load directory
            var path = ProjectSettings.GlobalizePath(info.Folder);
            var removed = modDirectoriesForAssemblyLoad.RemoveAll(d => d.Contains(path));

            GD.Print($"Removed {removed} mod Assembly load paths");
        }

        CheckAndMarkIfModRequiresRestart(info);
    }

    private void CheckAndMarkIfModRequiresRestart(FullModDetails mod)
    {
        // Ignore restart state on an initial load to not print the messages about it unnecessarily
        if (initialLoad)
            return;

        if (mod.Info.RequiresRestart)
        {
            GD.Print(mod.InternalName, " requires a restart");
            RequiresRestart = true;
        }
    }

    /// <summary>
    ///   Finds a mod by name to load. Also checks workshop mods
    /// </summary>
    /// <param name="name">The name of the mod</param>
    /// <returns>The loaded mod info or null if not found</returns>
    private FullModDetails? FindMod(string name)
    {
        var info = LoadModInfo(name);

        if (info == null)
        {
            if (workshopMods == null)
            {
                GD.Print("Checking for potentially installed workshop mods");
                workshopMods = LoadWorkshopModsList();
            }

            info = workshopMods.FirstOrDefault(m => m.InternalName == name);

            if (info != null)
            {
                GD.Print("Mod folder found as a workshop item");
            }
        }

        return info;
    }

    private void RunCodeModFirstRunCallbacks(IMod mod)
    {
        var scene = modInterface!.CurrentScene;

        mod.CanAttachNodes(scene);
    }

    private bool CreateModInstance(string name, FullModDetails info, Assembly assembly)
    {
        var className = info.Info.AssemblyModClass;

        if (string.IsNullOrEmpty(className))
            throw new ArgumentException("Class name is empty");

        string? namespaceName = null;

        // split out namespace
        if (className.Contains("."))
        {
            var parts = className.Split('.');
            namespaceName = string.Join(".", parts.Take(parts.Length - 1));
            className = parts.Last();
        }

        Type? type = null;

        foreach (var potentialType in assembly.GetTypes())
        {
            if (potentialType.Name != className)
                continue;

            if (string.IsNullOrEmpty(namespaceName) || potentialType.Namespace == namespaceName)
            {
                type = potentialType;
                break;
            }
        }

        if (type == null)
        {
            GD.Print("No class with name \"", className, "\" found, can't finish loading mod assembly");
            modErrors.Add(Localization.Translate("MOD_ASSEMBLY_CLASS_NOT_FOUND").FormatSafe(name, className));
            return false;
        }

        try
        {
            var rawMod = Activator.CreateInstance(type);
            var mod = (IMod?)rawMod;

            if (mod == null)
            {
                GD.PrintErr("Mod's (", name, ") class instance creation resulted in null");
                modErrors.Add(Localization.Translate("MOD_ASSEMBLY_CLASS_CREATION_FAILED").FormatSafe(name));
                return false;
            }

            if (!mod.Initialize(modInterface!, info.Info))
            {
                GD.PrintErr("Mod's (", name, ") initialize method call failed");
                modErrors.Add(Localization.Translate("MOD_ASSEMBLY_INIT_CALL_FAILED").FormatSafe(name));
            }

            loadedModAssemblies.Add(name, mod);

            if (!firstExecute)
            {
                // We need to do the actions that would normally be delayed if this mod was loaded after game startup
                RunCodeModFirstRunCallbacks(mod);
            }
        }
        catch (HarmonyLoadException e)
        {
            GD.PrintErr("Mod's (", name, ") harmony loading failed with an exception: ", e);
            modErrors.Add(Localization.Translate("MOD_HARMONY_LOAD_FAILED_EXCEPTION").FormatSafe(name, e));
        }
        catch (Exception e)
        {
            GD.PrintErr("Mod's (", name, ") initialization failed with an exception: ", e);
            modErrors.Add(Localization.Translate("MOD_ASSEMBLY_LOAD_CALL_FAILED_EXCEPTION").FormatSafe(name, e));
        }

        return true;
    }

    /// <summary>
    ///   Loads a .pck file of a mod
    /// </summary>
    /// <returns>True on success</returns>
    private bool LoadPckFile(string modName, string modFolder, string relativePath)
    {
        var path = Path.Combine(modFolder, relativePath);

        GD.Print("Loading mod .pck file: ", path);

        if (!FileAccess.FileExists(path))
        {
            GD.PrintErr(".pck loading failed due to the .pck file not existing: ", path);
            modErrors.Add(Localization.Translate("PCK_LOAD_FAILED_DOES_NOT_EXIST")
                .FormatSafe(Path.GetFileName(path)));
            return false;
        }

        if (!CheckModFileNameCase(modName, modFolder, relativePath))
            return false;

        if (!ProjectSettings.LoadResourcePack(path))
        {
            GD.PrintErr(".pck loading failed");
            modErrors.Add(Localization.Translate("PCK_LOAD_FAILED").FormatSafe(Path.GetFileName(path)));
            return false;
        }

        return true;
    }

    /// <summary>
    ///   Checks that a file specified by a mod matches the real file name exactly (including case) and reports an
    ///   error if not
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is needed to not allow mods that only work on case-insensitive file systems (like on Windows) but
    ///     fail on other platforms.
    ///   </para>
    /// </remarks>
    /// <returns>True if the file name is fine</returns>
    private bool CheckModFileNameCase(string modName, string modFolder, string relativePath)
    {
        if (FileUtils.FileExistsWithExactCase(ProjectSettings.GlobalizePath(modFolder), relativePath))
            return true;

        GD.PrintErr("Mod (", modName, ") file \"", relativePath,
            "\" doesn't exist with exactly the specified name (file names must match case exactly)");
        modErrors.Add(Localization.Translate("MOD_FILE_NAME_CASE_MISMATCH").FormatSafe(modName, relativePath));
        return false;
    }

    private Assembly LoadCodeAssembly(string path)
    {
        path = ProjectSettings.GlobalizePath(path);

        if (!File.Exists(path))
        {
            GD.PrintErr("Can't load assembly from non-existent path: ", path);
            throw new ArgumentException("Invalid given assembly path");
        }

        GD.Print("Loading mod C# assembly from: ", path);

        var folder = Path.GetDirectoryName(path) ?? throw new InvalidOperationException("Mod assembly has no folder");

        // Put the mod into our load context so it uses the same interfaces and types as us
        var context = AssemblyLoadContext.GetLoadContext(GetType().Assembly);

        Func<AssemblyLoadContext, AssemblyName, Assembly?> callback = OnResolve;

        if (context != null)
        {
            GD.Print("Loading mod into our primary assembly context");

            if (!primaryAssemblyResolveRegistered)
            {
                context.Resolving += callback;
                primaryAssemblyResolveRegistered = true;
            }
        }
        else
        {
            // This only really works in debug mode, but for now this is here as a fallback
            GD.PrintErr("Using a different load context for a mod, this is likely a sign of a problem");

            if (sharedAssembliesForMods.Count < 1)
            {
                // Initialize the assembly cache the first time it is required
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var name = assembly.GetName().Name;
                    if (name is "GodotSharp" or "Thrive" or "Arch" or "Arch.System" or "0Harmony" or "Harmony"
                        or "SharedBase" or "ThriveScriptsShared")
                    {
                        GD.Print($"Providing shared assembly for mods ({name}): {assembly}");
                        sharedAssembliesForMods[name] = assembly;
                    }
                }
            }

            context = new AssemblyLoadContext(null);
            context.Resolving += callback;
        }

        if (!modDirectoriesForAssemblyLoad.Contains(folder))
            modDirectoriesForAssemblyLoad.Add(folder);

        var result = context.LoadFromAssemblyPath(path);

        // It's unknown if the above approach allows Godot node types to be loaded, probably not

        // This version should load like that, however this still results in classes not being found from Godot
        // so special workaround is needed
        // TODO: now that upper call is changed to LoadFrom this might not work as a replacement anymore
        // var result = AppDomain.CurrentDomain.Load(File.ReadAllBytes(path));

        // We cannot unset the load as the mod can require new assemblies at any time due to triggering new code
        GD.Print("Assembly load succeeded");

        return result;
    }

    private Assembly? OnResolve(AssemblyLoadContext context, AssemblyName name)
    {
        if (name.Name == null)
        {
            GD.PrintErr($"Mod depends on a non-named assembly, can't load it: {name}");
            return null;
        }

        // Bind to already loaded assemblies
        // TODO: should there be a version check?
        // Things will probably fail with incompatible versions anyway.
        if (sharedAssembliesForMods.TryGetValue(name.Name, out var sharedAssembly))
            return sharedAssembly;

        // If mod included DLL files it wants to reference in its folder, load them
        foreach (var modDirectory in modDirectoriesForAssemblyLoad)
        {
            var candidate = Path.Combine(modDirectory, name.Name + ".dll");
            if (File.Exists(candidate))
            {
                GD.Print($"Mod assembly requested an extra DLL file, loading: {candidate}");
                return context.LoadFromAssemblyPath(candidate);
            }
        }

        return null;
    }
}
