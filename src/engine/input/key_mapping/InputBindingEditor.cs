using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
///   Displays the <see cref="InputBindingGroup"/> controls in the options menu.
/// </summary>
public partial class InputBindingEditor : VBoxContainer
{
    private IEnumerable<InputBindingGroup>? activeGroups;

#pragma warning disable CA2213
    [Export]
    private CustomConfirmationDialog conflictDialog = null!;

    [Export]
    private CustomConfirmationDialog resetInputsDialog = null!;

    private InputBindingControl? latestDialogCaller;
    private InputBindingControl? latestDialogConflict;
    private InputEvent? latestDialogNewEvent;
#pragma warning restore CA2213

    private FocusFlowDynamicChildrenHelper focusHelper = null!;

    /// <summary>
    ///   Signals the options menu to read and apply the pending controls after a binding changes.
    /// </summary>
    [Signal]
    public delegate void ControlsChangedEventHandler();

    public PackedScene InputBindingControlScene { get; private set; } = null!;
    public PackedScene InputBindingGroupScene { get; private set; } = null!;
    public PackedScene InputActionBindingRowScene { get; private set; } = null!;

    /// <summary>
    ///   True if any Input currently waiting for input
    /// </summary>
    public bool ListeningForInput => ActiveGroups
        .Any(g => g.Actions
            .Any(a => a.Bindings.Any(i => i.WaitingForInput)));

    public IEnumerable<InputBindingGroup> ActiveGroups => activeGroups ?? Array.Empty<InputBindingGroup>();

    public override void _Ready()
    {
        InputBindingControlScene = GD.Load<PackedScene>("res://src/engine/input/key_mapping/InputBindingControl.tscn");
        InputBindingGroupScene = GD.Load<PackedScene>("res://src/engine/input/key_mapping/InputBindingGroup.tscn");
        InputActionBindingRowScene =
            GD.Load<PackedScene>("res://src/engine/input/key_mapping/InputActionBindingRow.tscn");

        this.RegisterCustomFocusDrawer();

        focusHelper = new FocusFlowDynamicChildrenHelper(this,
            FocusFlowDynamicChildrenHelper.NavigationToChildrenDirection.VerticalToChildrenOnly,
            FocusFlowDynamicChildrenHelper.NavigationInChildrenDirection.Vertical);
    }

    public void InitGroups()
    {
        this.QueueFreeChildren();

        LoadFromData(Settings.Instance.CurrentControls);

        foreach (var inputGroup in ActiveGroups)
        {
            AddChild(inputGroup);
        }

        EnsureNavigationFlowIsCorrect();
    }

    public void ClearGroups()
    {
        this.QueueFreeChildren();

        activeGroups = null;
    }

    /// <summary>
    ///   Returns not only the applied controls, but the controls the user is currently editing before pressing save.
    /// </summary>
    /// <returns>
    ///   The not applied controls, contains the full set of controls, also ones that haven't been changed.
    /// </returns>
    public InputDataList GetCurrentlyPendingControls()
    {
        if (!ActiveGroups.Any())
            return Settings.GetDefaultControls();

        return new InputDataList(ActiveGroups.SelectMany(p => p.Actions)
            .ToDictionary(p => p.InputName,
                p => p.Bindings.Where(x => x.BoundInput != null).Select(x => x.BoundInput!).ToList()));
    }

    /// <summary>
    ///   Get the input conflicts if there are any
    /// </summary>
    /// <param name="binding">The binding control with the new input to check</param>
    /// <returns>The first conflicting binding in another action, or null</returns>
    public InputBindingControl? Conflicts(InputBindingControl binding)
    {
        var action = binding.Action;
        var group = action?.Group;
        if (group == null)
            return null;

        // Only actions in groups that share an input environment can conflict.
        var environments = group.EnvironmentId;
        return ActiveGroups.Where(g => g.EnvironmentId.Any(environments.Contains))
            .SelectMany(g => g.Actions)
            .Where(a => !Equals(action, a))
            .SelectMany(a => a.Bindings)
            .FirstOrDefault(b => Equals(b, binding));
    }

    /// <summary>
    ///   Sets up and displays the "There is a conflict" dialog.
    /// </summary>
    /// <param name="caller">The binding being edited</param>
    /// <param name="conflict">The existing binding that conflicts with the proposed input</param>
    /// <param name="newEvent">The proposed input event</param>
    public void ShowInputConflictDialog(InputBindingControl caller, InputBindingControl conflict,
        InputEvent newEvent)
    {
        var action = conflict.Action;
        if (action == null)
            return;

        latestDialogCaller = caller;
        latestDialogConflict = conflict;
        latestDialogNewEvent = newEvent;

        conflictDialog.DialogText = Localization.Translate("KEY_BINDING_CHANGE_CONFLICT")
            .FormatSafe(action.DisplayName, action.DisplayName);

        conflictDialog.PopupCenteredShrink();
    }

    public void OnResetInputs()
    {
        resetInputsDialog.PopupCenteredShrink();
    }

    public void OnConflictConfirmed()
    {
        if (latestDialogConflict == null || latestDialogCaller == null || latestDialogNewEvent == null)
        {
            GD.PrintErr("Key binding conflict was resolved but no active dialogs exist");
            return;
        }

        latestDialogConflict.Delete();

        // Pass the input event again to have the key be set where it was previously skipped
        latestDialogCaller.Rebind(latestDialogNewEvent);

        latestDialogCaller.MakeInputButtonGrabFocus();
    }

    public void OnConflictCancelled()
    {
        latestDialogCaller?.MakeInputButtonGrabFocus();
    }

    public bool IsConflictDialogOpen()
    {
        return conflictDialog.Visible;
    }

    internal void OnBindingsChanged()
    {
        EmitSignal(SignalName.ControlsChanged);

        Invoke.Instance.Queue(EnsureNavigationFlowIsCorrect);
    }

    /// <summary>
    ///   Builds the groups, action rows, and binding controls from the input data.
    /// </summary>
    /// <param name="data">The input data the input tab should be loaded with</param>
    private void LoadFromData(InputDataList data)
    {
        if (activeGroups != null)
        {
            foreach (var group in activeGroups)
                group.Free();
        }

        activeGroups = BuildGUI(SimulationParameters.Instance.InputGroups, data);
    }

    private IEnumerable<InputBindingGroup> BuildGUI(IEnumerable<NamedInputGroup> groupData, InputDataList data)
    {
        return groupData.Select(p => InputBindingGroup.BuildGUI(this, p, data)).ToList();
    }

    private void EnsureNavigationFlowIsCorrect()
    {
        // This needs to first set the top level items to have correct navigation as NotifyFocusAdjusted calls below
        // will use that info to further adjust the descendants
        focusHelper.ApplyNavigationFlow(ActiveGroups, ActiveGroups.SelectFirstFocusableChild(),
            ActiveGroups.Select(g => g.GetLastInputInGroup()).SelectFirstFocusableChild());

        foreach (var group in ActiveGroups)
        {
            group.NotifyFocusAdjusted();
        }
    }
}
