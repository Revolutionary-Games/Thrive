using System;
using Newtonsoft.Json;

/// <summary>
///   The info each mod's info JSON needs to contain
/// </summary>
public class ModInfo
{
    /// <summary>
    ///   Name of the mod. Needs to be user-readable. Should be unique.
    /// </summary>
    [JsonRequired]
    public string Name { get; set; } = null!;

    /// <summary>
    ///   Internal name of the mod. Needs to be unique. Shouldn't contain spaces and should match the name of the
    ///   folder the mod is distributed in.
    /// </summary>
    [JsonRequired]
    public string InternalName { get; set; } = null!;

    /// <summary>
    ///   Author of the mod
    /// </summary>
    [JsonRequired]
    public string Author { get; set; } = null!;

    /// <summary>
    ///   The version of the mod. No restriction on format except it shouldn't be super long.
    /// </summary>
    [JsonRequired]
    public string Version { get; set; } = null!;

    /// <summary>
    ///   Description of the mod. Should be short.
    /// </summary>
    [JsonRequired]
    public string Description { get; set; } = null!;

    /// <summary>
    ///   Extended description of the mod
    /// </summary>
    public string? LongDescription { get; set; }

    /// <summary>
    ///   Icon for the mod. Should be outside the mod's pck file to show in the mod loader GUI
    /// </summary>
    public string? Icon { get; set; }

    /// <summary>
    ///   Optional URL to specify a site where info regarding this mod can be found. For example, GitHub link to the
    ///   mod's source code.
    /// </summary>
    public Uri? InfoUrl { get; set; }

    /// <summary>
    ///   The licence the mod is licensed under. Recommended licenses are: MIT, LGPL, proprietary
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Note that any mods licensed under GPL or another similar infective licence are incompatible to be loaded
    ///     into versions of Thrive that are not GPL licensed (for example, the Steam release)
    ///   </para>
    /// </remarks>
    public string? License { get; set; }

    /// <summary>
    ///   This is shown as the version of Thrive this mod version is recommended to be used with
    /// </summary>
    [JsonRequired]
    public string RecommendedThriveVersion { get; set; } = null!;

    /// <summary>
    ///   The mod will refuse to be loaded if the current game version is lower than this version
    /// </summary>
    [JsonRequired]
    public string MinimumThriveVersion { get; set; } = null!;

    /// <summary>
    ///   The mod will refuse to be loaded if the current game version is higher than this version
    /// </summary>
    public string? MaximumThriveVersion { get; set; }

    // Start of technical properties

    /// <summary>
    ///   Specifies the relative path (from mod root folder) to a .pck file to load when enabling the mod
    /// </summary>
    public string? PckToLoad { get; set; }

    /// <summary>
    ///   If set, needs to point to a C# compiled DLL file that can be loaded. Needs to be outside any .pck files
    /// </summary>
    public string? ModAssembly { get; set; }

    /// <summary>
    ///   If ModAssembly is set, this needs to be a unique class name contained in ModAssembly (meaning that it must
    ///   be named differently than inbuilt Thrive classes and other mods) that inherits IMod interface. This will be
    ///   the entrypoint to executing code in the mod's assembly.
    /// </summary>
    public string? AssemblyModClass { get; set; }

    /// <summary>
    ///   If true, the mod specifies that the game needs to be restarted for the mod to properly load / unload
    /// </summary>
    public bool RequiresRestart { get; set; }

    /// <summary>
    ///   Checks the inclusive game version bounds. Blank bounds are unspecified.
    /// </summary>
    public bool IsCompatibleWithThriveVersion(string thriveVersion)
    {
        if (!string.IsNullOrWhiteSpace(MinimumThriveVersion) &&
            VersionUtils.Compare(MinimumThriveVersion.Trim(), thriveVersion) > 0)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(MaximumThriveVersion))
        {
            var comparison = VersionUtils.Compare(MaximumThriveVersion.Trim(), thriveVersion);

            if (comparison is < 0 or int.MaxValue)
                return false;
        }

        return true;
    }
}
