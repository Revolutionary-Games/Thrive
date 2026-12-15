namespace ThriveTest.General.Utils.Tests;

using System;
using System.IO;
using Xunit;

public sealed class FileUtilsTests : IDisposable
{
    private readonly string testFolder;

    public FileUtilsTests()
    {
        testFolder = Path.Combine(Path.GetTempPath(), "thrive_file_utils_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(testFolder, "SubFolder"));

        File.WriteAllText(Path.Combine(testFolder, "MyMod.pck"), "test");
        File.WriteAllText(Path.Combine(testFolder, "SubFolder", "Icon.png"), "test");
    }

    [Theory]
    [InlineData("MyMod.pck")]
    [InlineData("./MyMod.pck")]
    [InlineData("SubFolder/Icon.png")]
    public void FileUtils_ExactCaseMatchIsFound(string path)
    {
        Assert.True(FileUtils.FileExistsWithExactCase(testFolder, path));
    }

    [Theory]
    [InlineData("mymod.pck")]
    [InlineData("MyMod.PCK")]
    [InlineData("subfolder/Icon.png")]
    [InlineData("SubFolder/icon.png")]
    public void FileUtils_WrongCaseIsRejected(string path)
    {
        Assert.False(FileUtils.FileExistsWithExactCase(testFolder, path));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("Missing.pck")]
    [InlineData("SubFolder")]
    [InlineData("SubFolder/")]
    [InlineData("MyMod.pck/")]
    [InlineData("/MyMod.pck")]
    [InlineData("SubFolder/../MyMod.pck")]
    public void FileUtils_InvalidOrMissingPathsAreRejected(string path)
    {
        Assert.False(FileUtils.FileExistsWithExactCase(testFolder, path));
    }

    public void Dispose()
    {
        Directory.Delete(testFolder, true);
    }
}
