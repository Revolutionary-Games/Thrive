using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Range = Godot.Range;

/// <summary>
///   Common helpers for the GUI to work with. This is autoloaded.
/// </summary>
[GodotAutoload]
public partial class GUICommon : Node
{
    private static GUICommon? instance;

    private readonly NodePath valueReference = new("value");
    private readonly NodePath modulateAlphaReference = new("modulate:a");

#pragma warning disable CA2213
    private AudioStream buttonPressSound = null!;
    private Texture2D? requirementFulfilledIcon;
    private Texture2D? requirementInsufficientIcon;
#pragma warning restore CA2213

    private GUICommon()
    {
        instance = this;
    }

    public static GUICommon Instance => instance ?? throw new InstanceNotLoadedYetException();

    /// <summary>
    ///   Access to the logical size of the GUI drawing area for non-GUI components
    /// </summary>
    public Rect2 ViewportRect { get; private set; }

    public Vector2 ViewportSize => ViewportRect.Size;

    /// <summary>
    ///   Path for the generic icon representing a condition fulfilled.
    /// </summary>
    public string RequirementFulfilledIconPath => "res://assets/textures/gui/bevel/RequirementFulfilled.png";

    /// <summary>
    ///   Path for the generic icon representing a condition unfulfilled.
    /// </summary>
    public string RequirementInsufficientIconPath => "res://assets/textures/gui/bevel/RequirementInsufficient.png";

    /// <summary>
    ///   The audio players for UI sound effects.
    /// </summary>
    private List<AudioStreamPlayer> AudioSources { get; } = new();

    public static Vector2 GetFirstChildMinSize(Control control)
    {
        var child = control.GetChild<Control>(0);

        return child.CustomMinimumSize;
    }

    public static void SmoothlyUpdateBar(Range bar, float target, float delta)
    {
        if (delta <= 0)
        {
            GD.PrintErr("Tried to run SmoothlyUpdateBar with non-positive delta!");
            return;
        }

        var weight = Math.Min(3.0f * delta + 0.2f, 1.0f);
        bar.Value = MathUtils.Lerp((float)bar.Value, target, weight, 1.0f / (float)bar.MaxValue);
    }

    /// <summary>
    ///   Loads a Texture from predefined GUI asset texture folder path.
    /// </summary>
    public static Texture2D? LoadGuiTexture(string file)
    {
        var assumedPath = Path.Combine(Constants.ASSETS_GUI_BEVEL_FOLDER, file);

        if (ResourceLoader.Exists(assumedPath, "Texture2D"))
            return GD.Load<Texture2D>(assumedPath);

        // Fail-safe if file itself is the absolute path
        if (ResourceLoader.Exists(file, "Texture2D"))
            return GD.Load<Texture2D>(file);

        return GD.Load(file) as Texture2D;
    }

    public static string RequirementFulfillmentIconRichText(bool fulfilled)
    {
        if (fulfilled)
        {
            return "[thrive:icon]ConditionFulfilled[/thrive:icon]";
        }

        return "[thrive:icon]ConditionInsufficient[/thrive:icon]";
    }

    public static void MarkInputAsInvalid(LineEdit control)
    {
        control.AddThemeColorOverride("font_color", new Color(1.0f, 0.3f, 0.3f));
    }

    public static void MarkInputAsValid(LineEdit control)
    {
        control.AddThemeColorOverride("font_color", new Color(1, 1, 1));
    }

    /// <summary>
    ///   Swaps the positions of cancel and confirm buttons if the current platform wants the confirm button first
    ///   (as reported by <see cref="DisplayServer.GetSwapCancelOk"/>). Scenes should be designed with the cancel
    ///   button before the confirm button. The buttons must share the same parent container.
    /// </summary>
    /// <param name="cancelButton">The cancel button</param>
    /// <param name="confirmButton">The confirm button</param>
    /// <returns>True if the buttons were swapped</returns>
    /// <remarks>
    ///   <para>
    ///     Doesn't do anything when running in the editor to not mess up the predefined button order in scenes.
    ///     The focus neighbours (all directions and the next / previous ones) of the buttons are also swapped so
    ///     that keyboard / controller navigation matches the new visual order.
    ///   </para>
    /// </remarks>
    public static bool ApplyPlatformButtonOrder(Control cancelButton, Control confirmButton)
    {
        if (!DisplayServer.GetSwapCancelOk() || Engine.IsEditorHint())
            return false;

        var parent = cancelButton.GetParent();

        if (parent == null || parent != confirmButton.GetParent())
            throw new ArgumentException("Buttons to swap must have the same parent");

        int cancelIndex = cancelButton.GetIndex();
        int confirmIndex = confirmButton.GetIndex();

        // Move the later one first so that the earlier index stays valid
        if (cancelIndex < confirmIndex)
        {
            parent.MoveChild(confirmButton, cancelIndex);
            parent.MoveChild(cancelButton, confirmIndex);
        }
        else
        {
            parent.MoveChild(cancelButton, confirmIndex);
            parent.MoveChild(confirmButton, cancelIndex);
        }

        SwapFocusNeighbours(cancelButton, confirmButton);

        return true;
    }

    public override void _Ready()
    {
        base._Ready();

        // Keep this node running even while paused
        ProcessMode = ProcessModeEnum.Always;

        buttonPressSound = GD.Load<AudioStream>("res://assets/sounds/soundeffects/gui/button-hover-click.ogg");
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        if (instance == this)
            instance = null;
    }

    /// <summary>
    ///   Play the button click sound effect.
    /// </summary>
    public void PlayButtonPressSound()
    {
        PlayCustomSound(buttonPressSound, 0.4f);
    }

    /// <summary>
    ///   Plays the given sound non-positionally.
    /// </summary>
    public void PlayCustomSound(AudioStream sound, float volume = 1.0f)
    {
        volume = Math.Clamp(volume, 0.0f, 1.0f);

        // Find a player not in use or create a new one if none are available.
        var player = AudioSources.Find(p => !p.Playing);

        if (player == null)
        {
            // If we hit the player limit just return and ignore the sound.
            if (AudioSources.Count >= Constants.MAX_CONCURRENT_UI_AUDIO_PLAYERS)
                return;

            player = new AudioStreamPlayer();
            player.Bus = "GUI";

            AddChild(player);
            AudioSources.Add(player);
        }

        player.VolumeDb = Mathf.LinearToDb(volume);
        player.Stream = sound;
        player.Play();
    }

    /// <summary>
    ///   Smoothly interpolates the value of a progress bar.
    /// </summary>
    public void TweenBarValue(Range bar, double targetValue, double maxValue, double speed)
    {
        bar.MaxValue = maxValue;

        var tween = CreateTween();
        tween.SetTrans(Tween.TransitionType.Cubic);
        tween.SetEase(Tween.EaseType.Out);

        tween.TweenProperty(bar, valueReference, targetValue, speed);
    }

    public void ModulateFadeIn(Control control, double duration, double delay = 0,
        Tween.TransitionType transitionType = Tween.TransitionType.Sine, Tween.EaseType easeType = Tween.EaseType.In)
    {
        // Make sure the control is visible
        control.Show();

        var tween = CreateTween();
        tween.SetTrans(transitionType);
        tween.SetEase(easeType);

        tween.TweenProperty(control, modulateAlphaReference, 1, duration).SetDelay(delay);
    }

    public void ModulateFadeOut(Control control, double duration, double delay = 0,
        Tween.TransitionType transitionType =
            Tween.TransitionType.Sine, Tween.EaseType easeType = Tween.EaseType.In, bool hideOnFinished = true)
    {
        if (!control.Visible)
            return;

        var tween = CreateTween();
        tween.SetTrans(transitionType);
        tween.SetEase(easeType);

        tween.TweenProperty(control, modulateAlphaReference, 0, duration).SetDelay(delay);

        if (hideOnFinished)
        {
            tween.TweenCallback(Callable.From(control.Hide));
        }
    }

    /// <summary>
    ///   Creates an icon for the given compound name.
    /// </summary>
    public TextureRect CreateCompoundIcon(string compoundName, float sizeX = 20.0f, float sizeY = 20.0f)
    {
        return CreateIcon(SimulationParameters.Instance.GetCompoundDefinition(compoundName).LoadedIcon!, sizeX, sizeY);
    }

    /// <summary>
    ///   Creates an icon from the given texture.
    /// </summary>
    public TextureRect CreateIcon(Texture2D texture, float sizeX = 20.0f, float sizeY = 20.0f)
    {
        var element = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            CustomMinimumSize = new Vector2(sizeX, sizeY),
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Texture = texture,
        };

        return element;
    }

    /// <summary>
    ///   Loads a cached version of the generic icon texture representing a condition fulfilled or unfulfilled.
    /// </summary>
    public Texture2D GetRequirementFulfillmentIcon(bool fulfilled)
    {
        if (fulfilled)
        {
            return requirementFulfilledIcon ??= GD.Load<Texture2D>(RequirementFulfilledIconPath);
        }

        return requirementInsufficientIcon ??= GD.Load<Texture2D>(RequirementInsufficientIconPath);
    }

    /// <summary>
    ///   This method exists because Godot signals always need an object so this is here as it makes some sense for
    ///   <see cref="ControlHelpers"/> to rely on this class
    /// </summary>
    /// <param name="target">The target control that should forward focus</param>
    internal void ProxyFocusForward(Control target)
    {
        target.ForwardFocusToNext();
    }

    /// <summary>
    ///   Proxies requests to
    /// </summary>
    internal void ProxyDrawFocus(Control target)
    {
        target.DrawCustomFocusBorderIfFocused();
    }

    /// <summary>
    ///   Report a new viewport size. Should only be called by a single <see cref="Control"/> derived autoloaded
    ///   component.
    /// </summary>
    /// <param name="size">The new size</param>
    internal void ReportViewportRect(Rect2 size)
    {
        ViewportRect = size;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            valueReference.Dispose();
            modulateAlphaReference.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    ///   Swaps the focus neighbours of two controls that have swapped places. Each control takes over the focus
    ///   neighbours of the other, with references to the controls themselves swapped as well (for example a
    ///   reference from the first to the second becomes a reference from the second to the first).
    /// </summary>
    private static void SwapFocusNeighbours(Control first, Control second)
    {
        var firstNeighbours = GetFocusNeighbours(first);
        var secondNeighbours = GetFocusNeighbours(second);

        SetFocusNeighbours(first, RemapFocusNeighbours(second, secondNeighbours, first, second, first));
        SetFocusNeighbours(second, RemapFocusNeighbours(first, firstNeighbours, first, second, second));
    }

    private static NodePath[] GetFocusNeighbours(Control control)
    {
        return
        [
            control.FocusNeighborLeft, control.FocusNeighborTop, control.FocusNeighborRight,
            control.FocusNeighborBottom, control.FocusNext, control.FocusPrevious,
        ];
    }

    private static void SetFocusNeighbours(Control control, NodePath[] neighbours)
    {
        control.FocusNeighborLeft = neighbours[0];
        control.FocusNeighborTop = neighbours[1];
        control.FocusNeighborRight = neighbours[2];
        control.FocusNeighborBottom = neighbours[3];
        control.FocusNext = neighbours[4];
        control.FocusPrevious = neighbours[5];
    }

    /// <summary>
    ///   Converts focus neighbour paths of <paramref name="source"/> to be relative to <paramref name="target"/>
    ///   while swapping references to <paramref name="first"/> and <paramref name="second"/>
    /// </summary>
    private static NodePath[] RemapFocusNeighbours(Control source, NodePath[] neighbours, Control first,
        Control second, Control target)
    {
        var result = new NodePath[neighbours.Length];

        for (int i = 0; i < neighbours.Length; ++i)
        {
            var path = neighbours[i];

            var node = path.IsEmpty ? null : source.GetNodeOrNull(path);

            if (node == null)
            {
                // Empty (automatic) or unresolvable, the controls are siblings so the path is kept as-is
                result[i] = path;
                continue;
            }

            if (node == first)
            {
                node = second;
            }
            else if (node == second)
            {
                node = first;
            }

            result[i] = target.GetPathTo(node);
        }

        return result;
    }
}
