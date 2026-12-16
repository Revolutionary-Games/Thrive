using System;
using System.Runtime.CompilerServices;
using Godot;

/// <summary>
///   Helpers for querying the Godot features.
///   https://docs.godotengine.org/en/stable/getting_started/workflow/export/feature_tags.html#feature-tags
/// </summary>
public static class FeatureInformation
{
    private const string PlatformWindows = "windows";
    private const string PlatformLinux = "linux";

    private const string PlatformMac = "macos";

    private const string ExportTemplateFeature = "template";

    private static readonly Lazy<VideoDriver> CachedDriver = new(DetectRenderer);

    private static readonly Lazy<bool> RunningExported = new(() => OS.HasFeature(ExportTemplateFeature));

    private static readonly Lazy<string> ResolvedOS = new(GetOSHelper);

    private static readonly Lazy<bool> RunningHeadless = new(() => DisplayServer.GetName() == "headless");

    private static readonly string[] SimpleFeaturePlatforms =
    {
        PlatformLinux,
        PlatformWindows,
        PlatformMac,

        // TODO: check that these are correct for Godot 4
        "android",
        "html5",
        "iOS",
    };

    /// <summary>
    ///   The type of rendering driver in use. Godot's own OS.RenderingDriver enum is deprecated and not used
    ///   by the engine anymore, so this is used instead.
    /// </summary>
    public enum VideoDriver
    {
        Vulkan,
        D3D12,
        Metal,

        /// <summary>
        ///   Any of the OpenGL based drivers (OpenGL 3, OpenGL ES or ANGLE)
        /// </summary>
        Opengl3,
    }

    public static bool IsMobile => OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string GetOS()
    {
        return ResolvedOS.Value;
    }

    public static VideoDriver GetVideoDriver()
    {
        return CachedDriver.Value;
    }

    public static bool IsLinux()
    {
        return GetOS() == PlatformLinux;
    }

    public static bool IsWindows()
    {
        return GetOS() == PlatformWindows;
    }

    public static bool IsMac()
    {
        return GetOS() == PlatformMac;
    }

    /// <summary>
    ///   True when running an exported game instead of from the editor.
    /// </summary>
    public static bool IsExported()
    {
        return RunningExported.Value;
    }

    /// <summary>
    ///   True when running without a display (for example when running tests). In this mode only a dummy renderer
    ///   is available, so rendered images can't be read back.
    /// </summary>
    public static bool IsHeadless()
    {
        return RunningHeadless.Value;
    }

    private static string GetOSHelper()
    {
        foreach (var feature in SimpleFeaturePlatforms)
        {
            if (OS.HasFeature(feature))
                return feature;
        }

        GD.PrintErr("unknown current OS");
        return "unknown";
    }

    private static VideoDriver DetectRenderer()
    {
        var renderer = RenderingServer.GetCurrentRenderingDriverName();
        switch (renderer)
        {
            case "vulkan":
                return VideoDriver.Vulkan;
            case "d3d12":
                return VideoDriver.D3D12;
            case "metal":
                return VideoDriver.Metal;
            case "opengl3":
                return VideoDriver.Opengl3;

            // These are theoretically slightly different, but they are treated as the same type of driver
            case "opengl3_es":
                return VideoDriver.Opengl3;
            case "opengl3_angle":
                return VideoDriver.Opengl3;

            default:
                GD.PrintErr("Unknown rendering driver name: ", renderer);
                break;
        }

        // Fall back to basic detection if name-matching failed

        if (RenderingServer.GetRenderingDevice() == null)
            return VideoDriver.Opengl3;

        return VideoDriver.Vulkan;
    }
}
