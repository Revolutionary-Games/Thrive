using System;
using Godot;

/// <summary>
///   Handles dragging, zooming and positioning the buttons in the evolutionary and miche trees.
/// </summary>
[GodotAbstract]
public partial class AutoEvoTree : Control
{
    /// <summary>
    ///   Default size of <see cref="EvolutionaryTreeNode"/> and <see cref="MicheTreeNode"/> before zooming.
    /// </summary>
    protected static readonly Vector2 TreeNodeSize = new(30, 30);

#pragma warning disable CA2213 // Godot frees the exported control with its parent
    /// <summary>
    ///   Contains the buttons and draws their connecting lines.
    /// </summary>
    [Export]
    protected Control tree = null!;
#pragma warning restore CA2213

    /// <summary>
    ///   Multiplying or dividing by this factor keeps zooming smooth at both small and large scales.
    /// </summary>
    private const float ZOOM_FACTOR = 0.9f;

    private const float SIZE_FACTOR_MIN = 0.2f;
    private const float SIZE_FACTOR_MAX = 1.0f;

    private bool dragging;
    private Vector2 lastMousePosition;
    private bool dirty;

    protected AutoEvoTree()
    {
    }

    /// <summary>
    ///   Drag offset in unscaled tree coordinates.
    /// </summary>
    protected Vector2 DragOffset { get; private set; }

    /// <summary>
    ///   The tree's size factor. We apply this directly instead of using <see cref="Control.Scale"/>
    ///   so we know which parts of the tree are visible when drawing.
    /// </summary>
    protected float SizeFactor { get; private set; } = 1.0f;

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (!dirty)
            return;

        RefreshContent(SizeFactor * TreeNodeSize);
        tree.QueueRedraw();
        dirty = false;
    }

    protected void RequestRefresh()
    {
        dirty = true;
    }

    /// <summary>
    ///   Clears the buttons and resets the offset. The caller decides when to request a refresh.
    /// </summary>
    protected void ClearTreeView(bool cancelDrag)
    {
        DragOffset = Vector2.Zero;
        if (cancelDrag)
            dragging = false;

        tree.QueueFreeChildren();
    }

    /// <summary>
    ///   Calls <see cref="PlaceNode"/> for each button and requests any additional redraws.
    /// </summary>
    protected virtual void RefreshContent(Vector2 scaledNodeSize)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected void PlaceNode(Control node, Vector2 logicalPosition, Vector2 scaledNodeSize)
    {
        node.CustomMinimumSize = scaledNodeSize;

        // Set the actual size explicitly so the button can also shrink
        node.Size = scaledNodeSize;
        node.Position = new Vector2(ToCanvasX(logicalPosition.X), SizeFactor * (logicalPosition.Y + DragOffset.Y));
    }

    /// <summary>
    ///   Converts a node's logical X coordinate to the canvas, optionally targeting a point within the node.
    ///   Apply the drag offset before the local offset to preserve precision when panning across large trees.
    /// </summary>
    protected float ToCanvasX(float logicalX, float offsetInNode = 0)
    {
        return SizeFactor * (DragOffset.X + logicalX + offsetInNode);
    }

    /// <summary>
    ///   Limits the offset after dragging or zooming. Both arguments are in unscaled tree coordinates.
    /// </summary>
    protected virtual Vector2 LimitDragOffset(Vector2 offset, Vector2 visibleSize)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    /// <summary>
    ///   Handles input from the tree area and the evolutionary tree's timeline.
    /// </summary>
    /// <param name="event">Godot input event, see <see cref="Control._GuiInput"/></param>
    /// <param name="horizontalDragOnly">The timeline allows only horizontal dragging but zooms on both axes.</param>
    private void GUIInput(InputEvent @event, bool horizontalDragOnly)
    {
        Vector2 offset;
        if (@event is InputEventMouseButton buttonEvent)
        {
            dragging = (buttonEvent.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0;
            if (dragging)
                lastMousePosition = buttonEvent.Position;

            if (!buttonEvent.Pressed || buttonEvent.ButtonIndex is not (MouseButton.WheelDown or MouseButton.WheelUp))
                return;

            bool zoomIn = buttonEvent.ButtonIndex == MouseButton.WheelUp;

            // Keep the same point in the tree under the mouse as the size factor changes
            var mouseTreePosition = buttonEvent.Position / SizeFactor - DragOffset;
            SizeFactor = Math.Clamp(SizeFactor * (float)Math.Pow(ZOOM_FACTOR, buttonEvent.Factor * (zoomIn ? -1 : 1)),
                SIZE_FACTOR_MIN, SIZE_FACTOR_MAX);
            offset = buttonEvent.Position / SizeFactor - mouseTreePosition;
        }
        else if (@event is InputEventMouseMotion motionEvent && dragging)
        {
            var delta = (motionEvent.Position - lastMousePosition) / SizeFactor;
            offset = DragOffset + (horizontalDragOnly ? new Vector2(delta.X, 0) : delta);
            lastMousePosition = motionEvent.Position;
        }
        else
        {
            return;
        }

        DragOffset = LimitDragOffset(offset, tree.Size / SizeFactor);
        RequestRefresh();
    }

    /// <summary>
    ///   Stops dragging when the mouse leaves the tree area or timeline.
    /// </summary>
    private void MouseExit()
    {
        dragging = false;
    }
}
