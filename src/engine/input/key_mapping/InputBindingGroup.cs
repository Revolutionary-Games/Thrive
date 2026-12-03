using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
///   An input group shown in the input tab in the options.
///   Contains the <see cref="InputActionBindingRow"/> controls for its actions.
/// </summary>
public partial class InputBindingGroup : VBoxContainer
{
#pragma warning disable CA2213
    [Export]
    private Label? inputGroupHeader;

    [Export]
    private VBoxContainer inputActionsContainer = null!;
#pragma warning restore CA2213

    private string groupName = "error";

    private FocusFlowDynamicChildrenHelper focusHelper = null!;

    /// <summary>
    ///   The display name for the group
    /// </summary>
    /// <example>
    ///   Movement
    /// </example>
    public string GroupName
    {
        get => groupName;
        set
        {
            if (groupName == value)
                return;

            groupName = value;
            ApplyGroupName();
        }
    }

    /// <summary>
    ///   The associated actions the group contains
    /// </summary>
    public List<InputActionBindingRow> Actions { get; private set; } = null!;

    /// <summary>
    ///   A list of environments the actions of the group are associated with.
    ///   Used by the key conflict detection.
    /// </summary>
    public List<string> EnvironmentId { get; private set; } = null!;

    /// <summary>
    ///   The editor that owns this group
    /// </summary>
    internal WeakReference<InputBindingEditor> AssociatedEditor { get; private set; } = null!;

    public override void _Ready()
    {
        if (Actions == null)
            throw new InvalidOperationException($"{nameof(Actions)} can't be null");

        if (EnvironmentId == null)
            throw new InvalidOperationException($"{nameof(EnvironmentId)} can't be null");

        if (AssociatedEditor == null)
            throw new InvalidOperationException($"{nameof(AssociatedEditor)} can't be null");

        ApplyGroupName();

        // Add the actions to the godot scene tree
        foreach (var action in Actions)
        {
            inputActionsContainer.AddChild(action);
        }

        focusHelper = new FocusFlowDynamicChildrenHelper(this,
            FocusFlowDynamicChildrenHelper.NavigationToChildrenDirection.None,
            FocusFlowDynamicChildrenHelper.NavigationInChildrenDirection.Vertical);
    }

    public InputActionBindingRow GetLastInputInGroup()
    {
        return Actions.Last();
    }

    /// <summary>
    ///   Called when the parent has tweaked navigation layout and this object should tweak its children's layouts
    /// </summary>
    public void NotifyFocusAdjusted()
    {
        focusHelper.ReReadOwnerNeighbours();
        focusHelper.ApplyNavigationFlow(Actions, Actions.SelectFirstFocusableChild());

        // focusHelper.ApplyNavigationFlow(Actions.SelectFirstFocusableChild());

        foreach (var action in Actions)
        {
            action.NotifyFocusAdjusted();
        }
    }

    internal static InputBindingGroup BuildGUI(InputBindingEditor editor, NamedInputGroup data,
        InputDataList inputData)
    {
        var result = editor.InputBindingGroupScene.Instantiate<InputBindingGroup>();

        result.AssociatedEditor = new WeakReference<InputBindingEditor>(editor);
        result.EnvironmentId = data.EnvironmentId.ToList();
        result.GroupName = data.GroupName;

        // Build child objects
        result.Actions = data.Actions
            .Select(x => InputActionBindingRow.BuildGUI(result, x, inputData[x.InputName].WhereNotNull())).ToList();

        // When the result is attached to the scene tree, it attaches the child objects. So it *must* be attached
        // to at least one otherwise the child objects leak
        return result;
    }

    private void ApplyGroupName()
    {
        inputGroupHeader?.Text = GroupName;
    }
}
