using System;
using System.IO;
using System.Linq;
using Godot;
using GodotPckTool;
using PckConstants = GodotPckTool.Constants;

/// <summary>
///   An extended version of <see cref="ModInfo"/> that contains non-mod author controlled data
/// </summary>
public class FullModDetails : IEquatable<FullModDetails>
{
    public FullModDetails(string internalName, string folder, ModInfo info)
    {
        InternalName = internalName;
        Folder = folder;
        Info = info;
    }

    public string InternalName { get; }

    public string Folder { get; set; }

    public ModInfo Info { get; set; }

    /// <summary>
    ///   Mod is from the workshop / downloaded
    /// </summary>
    public bool Workshop { get; set; }

    /// <summary>
    ///   Checks for assemblies, scripts, or resources that can embed scripts without mounting the mod's pack.
    /// </summary>
    public bool MayContainCode()
    {
        if (!string.IsNullOrEmpty(Info.ModAssembly))
            return true;

        if (string.IsNullOrEmpty(Info.PckToLoad))
            return false;

        var path = ProjectSettings.GlobalizePath(Path.Combine(Folder, Info.PckToLoad));
        using var pack = new PckFile(path);

        // If the pack cannot be inspected, we cannot rule out scripts.
        if (!pack.Load(false))
        {
            GD.PrintErr("Cannot inspect mod pack for code: ", path);
            return true;
        }

        // Sparse packs store their contents separately from the directory. (And are not supported currently)
        if ((pack.Flags & PckConstants.PckFileSparseBundle) != 0)
            return true;

        try
        {
            return pack.Contents.Values.Any(entry => IsPotentiallyExecutableResource(pack, entry));
        }
        catch (Exception e)
        {
            GD.PrintErr("Cannot inspect mod pack for code: ", path, " (", e.Message, ")");
            return true;
        }
    }

    public bool Equals(FullModDetails? other)
    {
        if (ReferenceEquals(null, other))
            return false;
        if (ReferenceEquals(this, other))
            return true;

        return InternalName == other.InternalName;
    }

    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(null, obj))
            return false;
        if (ReferenceEquals(this, obj))
            return true;
        if (obj.GetType() != GetType())
            return false;

        return Equals((FullModDetails)obj);
    }

    public override int GetHashCode()
    {
        return InternalName.GetHashCode();
    }

    private static bool IsPotentiallyExecutableResource(PckFile pack, ContainedFile entry)
    {
        if ((entry.Flags & PckConstants.PckFileDeleted) != 0)
            return false;

        if ((entry.Flags & PckConstants.PckFileEncrypted) != 0)
            return true;

        var extension = Path.GetExtension(entry.Path).ToLowerInvariant();

        if (extension is ".gd" or ".gdc" or ".gdextension" or ".tscn" or ".scn" or ".tres" or ".res")
            return true;

        const int headerSize = 4;

        if (entry.Size < headerSize)
            return false;

        // Specialised resources such as themes can also use Godot's binary resource format and embed scripts.
        // Check the uncompressed and compressed signatures without loading the resource.
        var header = pack.ReadContainedFileContents(entry.Offset, headerSize).AsSpan();
        return header.SequenceEqual("RSRC"u8) || header.SequenceEqual("RSCC"u8);
    }
}
