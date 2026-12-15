using System.Linq;
using Godot;

/// <summary>
///   A custom <see cref="Control"/> that displays a list of options. Opening and closing can be animated.
///   For the built-in engine version, see <see cref="PopupMenu"/>.
/// </summary>
/// <remarks>
///   <para>
///     Like a normal context menu, this closes automatically when GUI focus moves outside it (for example with
///     keyboard navigation). Otherwise, other GUI elements could be activated while this is still open.
///   </para>
/// </remarks>
public partial class CustomPopupMenu : TopLevelContainer
{
    private readonly Callable onFocusChangedCallable;

#pragma warning disable CA2213 // Disposable fields should be disposed
    [Export]
    private PanelContainer panelContainer = null!;

    [Export]
    private Container container = null!;
#pragma warning restore CA2213 // Disposable fields should be disposed

    public CustomPopupMenu()
    {
        onFocusChangedCallable = new Callable(this, nameof(OnGuiFocusChanged));
    }

    public override void _Ready()
    {
        ResolveNodeReferences();
        RemapDynamicChildren();
    }

    public override void _EnterTree()
    {
        base._EnterTree();

        GetViewport().Connect(Viewport.SignalName.GuiFocusChanged, onFocusChangedCallable);
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        GetViewport().Disconnect(Viewport.SignalName.GuiFocusChanged, onFocusChangedCallable);
    }

    public void RemapDynamicChildren()
    {
        foreach (var child in GetChildren().OfType<Control>())
        {
            if (child.Equals(panelContainer))
                continue;

            child.ReParent(container);
        }
    }

    protected virtual void ResolveNodeReferences()
    {
    }

    protected override void OnOpen()
    {
        CreateTween().TweenProperty(this, "scale", Vector2.One, 0.2)
            .From(Vector2.Zero)
            .SetTrans(Tween.TransitionType.Circ)
            .SetEase(Tween.EaseType.Out);
    }

    protected override void OnClose()
    {
        var tween = CreateTween();
        tween.TweenProperty(this, "scale", Vector2.Zero, 0.15)
            .From(Vector2.One)
            .SetTrans(Tween.TransitionType.Circ)
            .SetEase(Tween.EaseType.Out);
        tween.TweenCallback(new Callable(this, nameof(OnClosingAnimationFinished)));
    }

    private void OnGuiFocusChanged(Control newFocus)
    {
        if (!Visible || Closing)
            return;

        if (newFocus == this || IsAncestorOf(newFocus))
            return;

        // Focus moved away from this menu, so this should no longer be open
        Close();
    }
}
