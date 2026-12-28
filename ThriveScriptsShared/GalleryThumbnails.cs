namespace ThriveScriptsShared;

/// <summary>
///   Info on the pre-generated art gallery thumbnails that is needed by both the game and the script generating them
/// </summary>
public static class GalleryThumbnails
{
    public const string GALLERY_FILE = "simulation_parameters/common/gallery.json";

    /// <summary>
    ///   Length of the shorter side of the thumbnails. The gallery cards crop images to fill the card, so the shorter
    ///   side is what determines how sharp the thumbnail looks.
    /// </summary>
    public const int THUMBNAIL_SIZE = 256;

    private const string THUMBNAIL_FOLDER = "res://assets/gallery_thumbnails/";

    /// <summary>
    ///   Gets the thumbnail path for a gallery image. All thumbnails are in a single folder, so image names need to be
    ///   unique.
    /// </summary>
    /// <param name="imagePath">Godot path to the full size image</param>
    /// <returns>Godot path to the thumbnail</returns>
    public static string GetThumbnailPath(string imagePath)
    {
        return $"{THUMBNAIL_FOLDER}{Path.GetFileNameWithoutExtension(imagePath)}.jpg";
    }
}
