using System;
using Godot;
using ThriveScriptsShared;

/// <summary>
///   Loading task for a texture thumbnail. Falls back to the full size texture if it doesn't have a thumbnail.
/// </summary>
/// <remarks>
///   <para>
///     Thumbnails are generated with: <c>dotnet run --project Scripts -- generate GalleryThumbnails</c>
///   </para>
/// </remarks>
public class TextureThumbnailResource : ITextureResource
{
    private readonly string texturePath;

    private Texture2D? loadedTexture;

    public TextureThumbnailResource(string texturePath)
    {
        this.texturePath = texturePath;
    }

    // TODO: background loading once Godot supports it
    public bool RequiresSyncLoad => true;
    public bool UsesPostProcessing => false;
    public bool RequiresSyncPostProcess => true;

    public bool CancelRequested { get; set; }

    public float EstimatedTimeRequired => 0.015f;
    public bool LoadingPrepared { get; set; }
    public bool Loaded { get; private set; }
    public string Identifier => $"Thumbnail/{texturePath}";
    public Action<IResource>? OnComplete { get; set; }

    public Texture2D LoadedTexture => loadedTexture ?? throw new InstanceNotLoadedYetException();

    public void PrepareLoading()
    {
    }

    public void Load()
    {
        var thumbnailPath = GalleryThumbnails.GetThumbnailPath(texturePath);

        if (!ResourceLoader.Exists(thumbnailPath))
        {
            GD.PrintErr("Missing gallery thumbnail, using full size image: ", texturePath);
            thumbnailPath = texturePath;
        }

        loadedTexture = GD.Load<CompressedTexture2D>(thumbnailPath);
        Loaded = true;
    }

    public void PerformPostProcessing()
    {
    }

    public void UnLoad()
    {
        loadedTexture = null;
        Loaded = false;
    }
}
