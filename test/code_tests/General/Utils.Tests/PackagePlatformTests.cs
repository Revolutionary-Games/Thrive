namespace ThriveTest.General.Utils.Tests;

using System;
using System.Runtime.InteropServices;
using DevCenterCommunication.Models.Enums;
using SharedBase.Models;
using SharedBase.Utilities;
using Xunit;

public class PackagePlatformTests
{
    [Fact]
    public static void LinuxArm64TargetsAreIndependentOfHost()
    {
        Assert.Equal("Linux/X11 (arm64)", ThriveProperties.GodotTargetFromPlatform(PackagePlatform.LinuxArm64, false));
        Assert.Equal("data_Thrive_linuxbsd_arm64", ThriveProperties.GetDataFolderName(PackagePlatform.LinuxArm64));
        Assert.NotEqual(ThriveProperties.GetBasePlatformPartOfFolderName(PackagePlatform.Linux),
            ThriveProperties.GetBasePlatformPartOfFolderName(PackagePlatform.LinuxArm64));

        var armPath = NativeConstants.GetPathToLibraryDll(NativeConstants.Library.ThriveNative,
            PackagePlatform.LinuxArm64, "26", true, PrecompiledTag.WithoutAvx);
        var x64Path = NativeConstants.GetPathToLibraryDll(NativeConstants.Library.ThriveNative,
            PackagePlatform.Linux, "26", true, PrecompiledTag.WithoutAvx);
        Assert.NotEqual(armPath, x64Path);
        Assert.Contains("linuxarm64", armPath);
        Assert.Contains("linux", x64Path);
    }

    [Fact]
    public static void LinuxHostSelectsProcessArchitecture()
    {
        if (!OperatingSystem.IsLinux())
            return;

        var expected = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ?
            PackagePlatform.LinuxArm64 : PackagePlatform.Linux;
        Assert.Equal(expected, PlatformUtilities.GetCurrentPlatform());
    }
}
