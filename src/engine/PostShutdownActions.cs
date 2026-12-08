using Godot;

/// <summary>
///   Allows running some last bits of code before the game process exits
/// </summary>
/// <remarks>
///   <para>
///     This is implemented by having this node last in the scene tree, which ensures that this is the last node to
///     be removed from the scene tree. That is handled by <see cref="SceneManager"/>.
///   </para>
/// </remarks>
public partial class PostShutdownActions : Node
{
    public override void _ExitTree()
    {
        base._ExitTree();

        LogInterceptor.Remove();
        OnGameSceneTreeReleased();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            OnAfterGameShutdown();
        }

        base.Dispose(disposing);
    }

    private void OnGameSceneTreeReleased()
    {
    }

    /// <summary>
    ///   Called after the game shutdown to allow some checks to run then.
    ///   Note that the Dispose calls order doesn't seem to follow the scene tree order, so this is not exact
    /// </summary>
    private void OnAfterGameShutdown()
    {
        // Scenes queued for deletion while not being in the tree (for example, the stage an editor would return to)
        // would otherwise be deleted only after the native library shutdown below, which would make their
        // native resource release unsafe
        SceneManager.FreeQueuedDetachedScenes();

        // This is done this late to ensure that game scenes exiting the tree won't put things in the cache after
        // it is cleared
        ToolTipHelper.ReleaseToolTipsCache();

        if (ToolTipHelper.CountRegisteredToolTips() > 0)
        {
            GD.PrintErr("Some tooltips have not been unregistered on game shutdown");
        }

        // Let ECS multithreading end
        TaskExecutor.Instance.OnProgramExit();

        GD.Print("Shutting down native library");

        if (!ExtensionInterop.ShutdownExtension())
            GD.PrintErr("Thrive Extension failure on shutdown");

        NativeInterop.Shutdown();

        GD.Print("Shutdown actions complete");
    }
}
