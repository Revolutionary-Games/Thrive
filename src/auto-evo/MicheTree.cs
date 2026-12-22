using System;
using System.Collections.Generic;
using AutoEvo;
using Godot;

/// <summary>
///   A GUI miche tree for debugging the miche system. Supports dragging and zooming.
/// </summary>
/// <remarks>
///   <para>
///     To use this, simply add this inside any controller and adjust its size.
///     Don't put this under a draggable controller.
///   </para>
/// </remarks>
public partial class MicheTree : AutoEvoTree
{
    private const float TREE_LINE_THICKNESS = 4.0f;
    private const float MINIMUM_LINE_WIDTH = 1.0f;

    /// <summary>
    ///   Vertical separation between depths.
    /// </summary>
    private const float DEPTH_SEPARATION = 50.0f;

    /// <summary>
    ///   Horizontal separation between leafs.
    /// </summary>
    private const float LEAF_SEPARATION = 50.0f;

    /// <summary>
    ///   Draws outside this margin will be omitted to improve performance.
    /// </summary>
    private const float DRAW_MARGIN = 30.0f;

    private readonly List<MicheTreeNode> nodes = new();

    /// <summary>
    ///   All MicheTreeNodes are in this group so that they work as radio buttons.
    /// </summary>
    private readonly ButtonGroup nodesGroup = new();

#pragma warning disable CA2213
    private Miche? rootMiche;

    private PackedScene treeNodeScene = null!;
#pragma warning restore CA2213

    private int treeDepth;
    private float treeWidth;

    [Signal]
    public delegate void MicheSelectedEventHandler(MicheTreeNode node);

    private Vector2 TreeSize => new(treeWidth + 200, treeDepth * DEPTH_SEPARATION + 100);

    public override void _Ready()
    {
        base._Ready();

        treeNodeScene = GD.Load<PackedScene>("res://src/auto-evo/MicheTreeNode.tscn");
    }

    /// <summary>
    ///   Displays the given miche tree, keeping its rows when the same root is supplied again.
    /// </summary>
    /// <returns>True if the displayed tree was rebuilt.</returns>
    public bool SetMiche(Miche miche)
    {
        if (ReferenceEquals(rootMiche, miche))
            return false;

        Clear();

        rootMiche = miche;
        treeWidth = AddMiche(miche, null, 0, 0, false);
        return true;
    }

    public void Clear()
    {
        rootMiche = null;
        treeDepth = 0;
        treeWidth = 0;
        nodes.Clear();

        ClearTreeView(cancelDrag: true);
        RequestRefresh();
    }

    protected override void RefreshContent(Vector2 scaledNodeSize)
    {
        foreach (var node in nodes)
            PlaceNode(node, node.LogicalPosition, scaledNodeSize);
    }

    protected override Vector2 LimitDragOffset(Vector2 offset, Vector2 visibleSize)
    {
        // TreeSize can be smaller than the visible area, so the lower bound can exceed zero.
        // Apply the upper bound last to keep the offset non-positive on both axes.
        return offset.Max(visibleSize - TreeSize).Min(Vector2.Zero);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            nodesGroup.Dispose();
        }

        base.Dispose(disposing);
    }

    private float AddMiche(Miche miche, MicheTreeNode? parent, int depth, float left, bool showsOccupant)
    {
        var node = treeNodeScene.Instantiate<MicheTreeNode>();
        node.Miche = miche;

        // Older saves can contain an occupant row written into the miche tree by the viewer.
        node.ShowsOccupant = showsOccupant || miche.Pressure is NoOpPressure;
        node.ParentNode = parent;
        node.ButtonGroup = nodesGroup;
        node.Connect(BaseButton.SignalName.Pressed, Callable.From(() => EmitSignal(SignalName.MicheSelected, node)));

        nodes.Add(node);
        tree.AddChild(node);
        treeDepth = Math.Max(treeDepth, depth);

        float width;
        if (node.ShowsOccupant)
        {
            width = LEAF_SEPARATION;
        }
        else if (miche.IsLeafNode())
        {
            width = AddMiche(miche, node, depth + 1, left, true);
        }
        else
        {
            width = 0;
            foreach (var child in miche.Children)
            {
                width += AddMiche(child, node, depth + 1, left + width, false);
            }
        }

        node.LogicalPosition = new Vector2(left + width / 2, depth * DEPTH_SEPARATION);
        return width;
    }

    /// <summary>
    ///   <see cref="Control._Draw"/> of <see cref="AutoEvoTree.tree"/>
    /// </summary>
    private void TreeDraw()
    {
        var drawRegion = new Rect2(Vector2.Zero, tree.Size).Grow(DRAW_MARGIN);
        foreach (var node in nodes)
        {
            if (node.ParentNode == null)
                continue;

            var from = node.ParentNode.Center;
            var to = node.Center;
            if (to.Y < drawRegion.Position.Y || from.Y > drawRegion.End.Y ||
                Math.Max(from.X, to.X) < drawRegion.Position.X || Math.Min(from.X, to.X) > drawRegion.End.X)
            {
                continue;
            }

            TreeDrawLine(from, to);
        }
    }

    /// <summary>
    ///   Draw a line in <see cref="AutoEvoTree.tree"/>. For bends, join two vertical segments with a horizontal one.
    /// </summary>
    private void TreeDrawLine(Vector2 from, Vector2 to)
    {
        // A subpixel line can disappear when it falls between pixel centers
        var lineWidth = Math.Max(SizeFactor * TREE_LINE_THICKNESS, MINIMUM_LINE_WIDTH);
        var halfLineWidth = lineWidth / 2;

        if (MathF.Abs(to.X - from.X) < MathUtils.EPSILON)
        {
            tree.DrawLine(from, to, Colors.DarkCyan, lineWidth);
        }
        else
        {
            var mid = from + new Vector2(0, SizeFactor * DEPTH_SEPARATION / 2.0f);
            tree.DrawLine(from, new Vector2(mid.X, mid.Y), Colors.DarkCyan, lineWidth);

            if (mid.X > to.X)
                halfLineWidth = -halfLineWidth;

            // We draw horizontal line a little longer so the turning point looks better.
            tree.DrawLine(new Vector2(mid.X - halfLineWidth, mid.Y), new Vector2(to.X + halfLineWidth, mid.Y),
                Colors.DarkCyan, lineWidth);

            tree.DrawLine(new Vector2(to.X, mid.Y), to, Colors.DarkCyan, lineWidth);
        }
    }
}
