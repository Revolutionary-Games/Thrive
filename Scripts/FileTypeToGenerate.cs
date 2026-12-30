namespace Scripts;

public enum FileTypeToGenerate
{
    /// <summary>
    ///   Just lists available types
    /// </summary>
    List,

    OldReleaseNotes,

    /// <summary>
    ///   Small versions of the art gallery images. Needs to be run when images in the gallery are added or changed.
    /// </summary>
    GalleryThumbnails,
}
