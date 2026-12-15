using System;
using System.Globalization;
using System.Threading.Tasks;
using Godot;
using Path = System.IO.Path;

/// <summary>
///   Singleton handling screenshot taking
/// </summary>
[GodotAutoload]
public partial class ScreenShotTaker : NodeWithInput
{
    private static ScreenShotTaker? instance;
    private bool isCurrentlyTakingScreenshot;
    private Step step;

    /// <summary>
    ///   True when the colourblind filter was hidden for taking a screenshot and needs to be shown again
    /// </summary>
    private bool restoreColourblindFilter;

    /// <summary>
    ///   Time left until the screenshot result notification can be shown. This is reset each time a new screenshot
    ///   is taken so that the notification doesn't end up in screenshots taken in quick succession.
    /// </summary>
    private double notificationTimer;

    private bool notificationPending;
    private bool notificationReportsFailure;

    private ScreenShotTaker()
    {
        instance = this;
    }

    private enum Step
    {
        Start,
        Wait,
        TakeAndSaveScreenshot,
    }

    public static ScreenShotTaker Instance => instance ?? throw new InstanceNotLoadedYetException();

    public override void _Ready()
    {
        // Keep this node running while paused
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        if (instance == this)
            instance = null;
    }

    public override void _Process(double delta)
    {
        if (!notificationPending)
            return;

        notificationTimer -= delta;

        // Only show the result once all in-progress screenshots are done
        if (notificationTimer > 0 || isCurrentlyTakingScreenshot)
            return;

        ShowResultNotification();
    }

    [RunOnKeyDown("screenshot", OnlyUnhandled = false, RunWhilePaused = true)]
    public void TakeScreenshotPressed()
    {
        GD.Print("Taking a screenshot");
        TakeScreenshot();
    }

    /// <summary>
    ///   Takes an image of the current viewport
    /// </summary>
    /// <returns>The image</returns>
    public Image GetViewportTextureAsImage()
    {
        var image = GetViewport().GetTexture().GetImage();

        // Viewport is no longer flipped in Godot 4 (hopefully this is not renderer specific)
        // image.FlipY();

        return image;
    }

    private void SaveScreenshotInBackground(Image image)
    {
        TaskExecutor.Instance.AddTask(new Task(() => SaveScreenshot(image)));
    }

    private void SaveScreenshot(Image image)
    {
        FileHelpers.MakeSureDirectoryExists(Constants.SCREENSHOT_FOLDER);

        var filename = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss.ffff", CultureInfo.CurrentCulture) + ".png";

        var path = Path.Combine(Constants.SCREENSHOT_FOLDER, filename);

        var error = image.SavePng(path);
        image.Dispose();

        bool success = error == Error.Ok;

        if (success)
        {
            GD.Print("Saved screenshot: ", path);
        }
        else
        {
            GD.PrintErr("Saving screenshot failed ", error);
        }

        // This is running in a background task, so the result needs to be handled on the main thread
        Invoke.Instance.Queue(() => OnScreenshotSaveFinished(success));
    }

    private void OnScreenshotSaveFinished(bool success)
    {
        isCurrentlyTakingScreenshot = false;
        notificationPending = true;

        // A failure is remembered until shown so that a later success doesn't hide it
        if (!success)
            notificationReportsFailure = true;
    }

    private void ShowResultNotification()
    {
        notificationPending = false;

        var message = notificationReportsFailure ?
            Localization.Translate("SCREENSHOT_SAVE_FAILED") :
            Localization.Translate("SCREENSHOT_SAVED");

        notificationReportsFailure = false;

        SaveStatusOverlay.Instance.ShowMessage(message, Constants.SCREENSHOT_NOTIFICATION_VISIBLE_TIME);
    }

    /// <summary>
    ///   Takes and saves a screenshot
    /// </summary>
    private void TakeScreenshot()
    {
        if (isCurrentlyTakingScreenshot)
        {
            GD.Print("Already in the process of taking a screenshot.");
            return;
        }

        if (SteamHandler.Instance.IsLoaded)
        {
            if (Input.IsKeyPressed(Key.F12))
            {
                GD.Print("Ignoring F12 as Steam is probably taking a screenshot with that");
                return;
            }
        }

        isCurrentlyTakingScreenshot = true;

        // Postpone the notification for any previous screenshots so that it doesn't show up when taking screenshots
        // in quick succession
        notificationTimer = Constants.SCREENSHOT_NOTIFICATION_DELAY;

        restoreColourblindFilter = ColourblindScreenFilter.Instance.Visible;

        // If ScreenFilter or a status message (for example from a previous screenshot) is visible, turn it off
        // before taking a screenshot.
        if (restoreColourblindFilter || SaveStatusOverlay.Instance.IsShowingMessage)
        {
            step = Step.Start;
            ScreenFilterScreenshotStepper();
            return;
        }

        SaveScreenshotInBackground(GetViewportTextureAsImage());
    }

    /// <summary>
    ///   Invokes itself to:
    ///   1: Hide the ScreenFilter and status message overlay and wait a frame.
    ///   2: Wait another frame.
    ///   3: Take the screenshot, show the filter (if it was hidden) and then save the screenshot in a task to not
    ///   block the game.
    /// </summary>
    private void ScreenFilterScreenshotStepper()
    {
        switch (step)
        {
            case Step.Start:
            {
                if (restoreColourblindFilter)
                    ColourblindScreenFilter.Instance.Hide();

                if (SaveStatusOverlay.Instance.IsShowingMessage)
                    SaveStatusOverlay.Instance.HideMessageImmediately();

                step = Step.Wait;
                break;
            }

            case Step.Wait:
                step = Step.TakeAndSaveScreenshot;
                break;
            case Step.TakeAndSaveScreenshot:
            {
                SaveScreenshotInBackground(GetViewportTextureAsImage());

                if (restoreColourblindFilter)
                    ColourblindScreenFilter.Instance.Show();

                return;
            }

            default:
                throw new InvalidOperationException("invalid step for ScreenShotTaker");
        }

        Invoke.Instance.Queue(ScreenFilterScreenshotStepper);
    }
}
