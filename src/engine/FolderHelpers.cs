using Godot;

public static class FolderHelpers
{
    /// <summary>
    ///   Open a folder in the platform native file browser
    /// </summary>
    /// <param name="path">The path to the folder</param>
    /// <returns>True on success, false if the folder doesn't exist</returns>
    /// <remarks>
    ///   <para>
    ///     The folder existence is checked separately as not all platforms (at least mac and probably Windows)
    ///     report an error when trying to open a folder that doesn't exist.
    ///   </para>
    /// </remarks>
    public static bool OpenFolder(string path)
    {
        var globalPath = ProjectSettings.GlobalizePath(path);

        return ShellOpenPath(globalPath, DirAccess.DirExistsAbsolute(globalPath));
    }

    /// <summary>
    ///   Open a file with the platform default handler for it
    /// </summary>
    /// <param name="path">The path to the file</param>
    /// <returns>True on success, false if the file doesn't exist</returns>
    public static bool OpenFile(string path)
    {
        var globalPath = ProjectSettings.GlobalizePath(path);

        return ShellOpenPath(globalPath, FileAccess.FileExists(globalPath));
    }

    private static bool ShellOpenPath(string globalPath, bool exists)
    {
        if (!exists)
            GD.PrintErr("Path to open doesn't exist: ", globalPath);

        // Try to open anyway in case the existence check is wrong for some reason (and to let the platform show an
        // error if it wants to)
        var result = OS.ShellOpen("file://" + globalPath);

        if (result != Error.Ok)
        {
            GD.PrintErr("Failed to open path: ", globalPath, " error: ", result);

            // The callers show a "not found" type of error message, so only that type of error is reported back
            if (result == Error.FileNotFound)
                return false;

            // TODO: it would be really nice to show in the GUI any potential error
        }

        return exists;
    }
}
