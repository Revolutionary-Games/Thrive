using System;
using System.IO;
using System.Linq;

/// <summary>
///   Helpers for file system operations that Godot or .NET don't directly provide
/// </summary>
public static class FileUtils
{
    /// <summary>
    ///   Checks that a file exists with exactly the given name casing even on case-insensitive file systems
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is used to make sure that content (for example mods) that works on case-insensitive file systems
    ///     (Windows and macOS by default) also works on case-sensitive ones (Linux).
    ///   </para>
    /// </remarks>
    /// <param name="baseFolder">
    ///   Folder that <paramref name="relativePath"/> is relative to. Must be a real (globalized) file system
    ///   path. The casing of this folder is not checked.
    /// </param>
    /// <param name="relativePath">
    ///   Path of the file relative to <paramref name="baseFolder"/>. Only '/' is accepted as a path separator.
    /// </param>
    /// <returns>True if the file exists and every path component has exactly the specified case</returns>
    public static bool FileExistsWithExactCase(string baseFolder, string relativePath)
    {
        // A trailing separator means a folder, which must not be accepted as a file
        if (string.IsNullOrEmpty(relativePath) || relativePath.EndsWith('/'))
            return false;

        // Rooted paths would make Path.Combine discard the base folder, so the checked file would not be the one
        // that is actually used
        if (relativePath.StartsWith('/') || Path.IsPathRooted(relativePath))
            return false;

        var parts = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();

        if (parts.Length < 1)
            return false;

        var current = baseFolder;

        for (int i = 0; i < parts.Length; ++i)
        {
            var part = parts[i];

            // Going up a folder can't be reliably verified, and content should not be accessing files outside
            // its folder anyway
            if (part == "..")
                return false;

            bool isLast = i == parts.Length - 1;

            if (!Directory.Exists(current))
                return false;

            try
            {
                // Ordinal comparison is used here to require the casing to match exactly. Listing the entries is
                // required as on case-insensitive file systems the existence checks don't care about the case.
                var entries = isLast ? Directory.EnumerateFiles(current) : Directory.EnumerateDirectories(current);

                if (!entries.Any(e => string.Equals(Path.GetFileName(e), part, StringComparison.Ordinal)))
                    return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }

            current = Path.Combine(current, part);
        }

        return true;
    }
}
