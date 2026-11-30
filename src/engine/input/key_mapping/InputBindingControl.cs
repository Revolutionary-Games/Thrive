using System;
using Godot;

/// <summary>
///   Displays one input binding for an <see cref="InputActionBindingRow"/> and prompts the user for a replacement.
/// </summary>
public partial class InputBindingControl : MarginContainer, IInputBindingContext
{
    private readonly StringName uiSelectAction = new("ui_select");
    private readonly StringName uiAcceptAction = new("ui_accept");

#pragma warning disable CA2213
    [Export]
    private LabelSettings graphicalLabelSettings = null!;

    [Export]
    private Button button = null!;

    [Export]
    private Button xButton = null!;

    private bool wasPressingButton;

    private Control? alternativeButtonContentToText;
#pragma warning restore CA2213

    /// <summary>
    ///   Keeps track of binding modifier keys directly as inputs and not as part of a combination
    /// </summary>
    private ModifierKeyMode modifierKeyStatus;

    private double timeSinceModifier;

    private WeakReference<InputActionBindingRow>? associatedAction;
    private bool justAdded;

    [Signal]
    public delegate void BindingChangedEventHandler();

    [Signal]
    public delegate void RemovalRequestedEventHandler(InputBindingControl binding);

    private enum ModifierKeyMode
    {
        None,
        ShiftPressed,
        AltPressed,
        CtrlPressed,
    }

    /// <summary>
    ///   If this is currently awaiting the user to press a button (for rebinding purposes)
    /// </summary>
    public bool WaitingForInput { get; private set; }

    /// <summary>
    ///   The currently bound input, or null while a new binding is awaiting its first input.
    /// </summary>
    public SpecifiedInputKey? BoundInput { get; private set; }

    InputBindingGroup? IInputBindingContext.Group => Action?.Group;

    internal InputActionBindingRow? Action
    {
        get
        {
            if (associatedAction == null || !associatedAction.TryGetTarget(out var action))
                return null;

            return action;
        }
    }

    private InputBindingEditor? Editor => ((IInputBindingContext)this).Editor;

    public override void _Ready()
    {
        if (justAdded)
        {
            OnRebindButtonPressed();
        }
        else
        {
            UpdateButtonText();
        }

        // ESC must not be re-assignable or removable, otherwise it can't be added back because ESC is the only key
        // reserved this way to serve as the way to cancel a rebind action.
        if (BoundInput?.Code == (uint)Key.Escape)
        {
            button.Disabled = true;
            xButton.Disabled = true;
        }
    }

    public override void _EnterTree()
    {
        base._EnterTree();

        KeyPromptHelper.IconsChanged += OnIconsChanged;

        // We need to also listen for this as when controller type changes even when not using controller input,
        // we want to know about that
        KeyPromptHelper.ControllerTypeChanged += OnControllerChanged;
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        KeyPromptHelper.IconsChanged -= OnIconsChanged;
        KeyPromptHelper.ControllerTypeChanged -= OnControllerChanged;
    }

    public override void _Process(double delta)
    {
        // Delayed key binding (to allow shift to be used in modifier combinations, for example)
        if (modifierKeyStatus == ModifierKeyMode.None)
            return;

        timeSinceModifier += delta;
        if (timeSinceModifier < Constants.MODIFIER_KEY_REBIND_DELAY)
            return;

        // Reset state first to prevent errors being able to trigger this multiple times in a row
        timeSinceModifier = 0;
        var keyToBind = modifierKeyStatus;
        modifierKeyStatus = ModifierKeyMode.None;

        GD.Print("Delay-binding a modifier key as an input");

        // TODO: allow controlling if physical keys or key labels should be used when rebinding by the user
        InputEventKey newInput;

        switch (keyToBind)
        {
            case ModifierKeyMode.ShiftPressed:
            {
                newInput = new InputEventKey
                {
                    Keycode = Key.Shift,
                    Pressed = true,
                };
                break;
            }

            case ModifierKeyMode.AltPressed:
            {
                newInput = new InputEventKey
                {
                    Keycode = Key.Alt,
                    Pressed = true,
                };
                break;
            }

            case ModifierKeyMode.CtrlPressed:
            {
                newInput = new InputEventKey
                {
                    Keycode = Key.Ctrl,
                    Pressed = true,
                };
                break;
            }

            default:
                GD.PrintErr("Unknown modifier key state");
                return;
        }

        var editor = Editor;

        if (editor == null)
        {
            GD.PrintErr("InputBindingControl has no binding editor");
            return;
        }

        if (editor.IsConflictDialogOpen())
            return;

        try
        {
            var old = BoundInput;
            BoundInput = new SpecifiedInputKey(newInput);

            // Check conflicts, and don't proceed if there is a conflict
            if (CheckNewKeyConflicts(newInput, editor, old))
                return;

            OnKeybindingSuccessfullyChanged();
        }
        catch (Exception e)
        {
            GD.PrintErr("Failed to delay-bind a key: ", e);
        }
    }

    /// <summary>
    ///   Performs the key reassigning.
    ///   Checks if it is waiting for a user input and if there are any conflicts (opens a warning dialog
    ///   if there is any).
    ///   Overrides the old input with the new one and update the godot InputMap.
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        var editor = Editor;

        if (editor == null)
        {
            GD.PrintErr("InputBindingControl has no binding editor");
            return;
        }

        if (editor.IsConflictDialogOpen())
            return;

        // Ignore some unbindable inputs event types
        if (@event is InputEventMidi or InputEventScreenDrag or InputEventScreenTouch or InputEventGesture
            or InputEventMouseMotion)
        {
            return;
        }

        // Hacky custom button press detection
        if (@event is InputEventMouseButton mouseEvent)
        {
            if (xButton.IsHovered() && !xButton.Disabled)
            {
                GetViewport().SetInputAsHandled();

                Delete();

                // Rebind canceled, alert the InputManager so it can resume getting input
                InputManager.PerformingRebind = false;

                return;
            }

            if (button.IsHovered() && !WaitingForInput && mouseEvent.Pressed && !button.Disabled)
            {
                GetViewport().SetInputAsHandled();
                OnButtonPressed(mouseEvent);
                return;
            }
        }
        else if (!WaitingForInput && @event is InputEventJoypadButton joypadButton && button.HasFocus())
        {
            if (joypadButton.IsActionPressed(uiSelectAction))
            {
                // TODO: show somewhere in the GUI that this is for unbinding inputs

                GetViewport().SetInputAsHandled();
                OnButtonPressed(new InputEventMouseButton
                {
                    ButtonIndex = MouseButton.Right,
                });
            }
            else if (joypadButton.IsActionPressed(uiAcceptAction))
            {
                GetViewport().SetInputAsHandled();
                OnButtonPressed(new InputEventMouseButton
                {
                    ButtonIndex = MouseButton.Left,
                });
            }
        }

        if (!WaitingForInput)
            return;

        if (wasPressingButton)
        {
            wasPressingButton = false;
            return;
        }

        // We ignore a bunch of events that are not pressed events, additionally we have special handing for escape
        // and the modifier keys
        if (@event is InputEventKey key)
        {
            if (!key.Pressed)
                return;

            switch (key.Keycode)
            {
                case Key.Escape:
                {
                    GetViewport().SetInputAsHandled();

                    WaitingForInput = false;
                    alternativeButtonContentToText?.Visible = true;

                    // Rebind canceled, alert the InputManager so it can resume getting input
                    InputManager.PerformingRebind = false;

                    if (BoundInput == null)
                    {
                        Delete();
                    }
                    else
                    {
                        UpdateButtonText();
                    }

                    return;
                }

                // Binding these are delayed operations to allow binding key combinations
                case Key.Alt:
                    modifierKeyStatus = ModifierKeyMode.AltPressed;
                    timeSinceModifier = 0;
                    return;
                case Key.Shift:
                    modifierKeyStatus = ModifierKeyMode.ShiftPressed;
                    timeSinceModifier = 0;
                    return;
                case Key.Ctrl:
                    modifierKeyStatus = ModifierKeyMode.CtrlPressed;
                    timeSinceModifier = 0;
                    return;
            }
        }
        else if (@event is InputEventMouseButton mouse)
        {
            if (!mouse.Pressed)
                return;
        }
        else if (@event is InputEventJoypadButton controllerButton)
        {
            if (!controllerButton.Pressed)
                return;

            // TODO: controller device keybinding mode setting
            controllerButton.Device = -1;
        }
        else if (@event is InputEventJoypadMotion controllerAxis)
        {
            // Ignore too low values to disallow this accidentally happening
            if (Math.Abs(controllerAxis.AxisValue) < Constants.CONTROLLER_AXIS_REBIND_REQUIRED_STRENGTH)
                return;

            // TODO: should we allow binding L2 and R2 as axis inputs
            if (controllerAxis.Axis is JoyAxis.TriggerLeft or JoyAxis.TriggerRight)
                return;

            // TODO: controller device keybinding mode setting
            controllerAxis.Device = -1;
        }

        // If receiving another input to rebind, then queued modifier key rebinding is cancelled
        modifierKeyStatus = ModifierKeyMode.None;

        GetViewport().SetInputAsHandled();

        Rebind(@event);
    }

    /// <summary>
    ///   Rebinds the control to the given input event after checking for conflicts.
    /// </summary>
    public void Rebind(InputEvent inputEvent)
    {
        // The old key input event. Null if this event is assigned a value the first time.
        var old = BoundInput;

        try
        {
            // TODO: allow controlling if physical keys or key labels should be used when rebinding by the user
            BoundInput = new SpecifiedInputKey(inputEvent);
        }
        catch (Exception e)
        {
            GD.PrintErr("Unbindable input got too far, error: ", e);
            return;
        }

        var editor = Editor;
        if (editor != null)
        {
            // Check conflicts, and don't proceed if there is a conflict
            if (CheckNewKeyConflicts(inputEvent, editor, old))
                return;
        }
        else
        {
            GD.PrintErr("InputBindingControl has no binding editor");
        }

        OnKeybindingSuccessfullyChanged();
    }

    public void MakeInputButtonGrabFocus()
    {
        button.GrabFocus();
    }

    /// <summary>
    ///   Request removal of this binding from the action and an update of the Godot InputMap.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Also changes GUI focus to another close button so that the focus doesn't default elsewhere
    ///   </para>
    /// </remarks>
    public void Delete()
    {
        var path = BestNodeToSwitchFocusTo();

        if (!path.IsEmpty)
            GetNode<Control>(path).GrabFocus();

        EmitSignal(SignalName.RemovalRequested, this);
    }

    public override bool Equals(object? obj)
    {
        if (!(obj is InputBindingControl input))
            return false;

        return Equals(BoundInput, input.BoundInput);
    }

    public override int GetHashCode()
    {
        return BoundInput?.GetHashCode() ?? 13;
    }

    internal static InputBindingControl BuildGUI(InputActionBindingRow action, InputBindingEditor editor,
        SpecifiedInputKey? input)
    {
        var result = editor.InputBindingControlScene.Instantiate<InputBindingControl>();

        result.associatedAction = new WeakReference<InputActionBindingRow>(action);
        result.BoundInput = input;
        result.justAdded = input == null;
        return result;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            uiSelectAction.Dispose();
            uiAcceptAction.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    ///   Finds a good neighbooring node to switch focus to. Returns an empty path if no such node is found.
    /// </summary>
    private NodePath BestNodeToSwitchFocusTo()
    {
        NodePath root = ".";

        if (!button.FocusNeighborLeft.IsEmpty && button.FocusNeighborLeft != root)
        {
            return button.FocusNeighborLeft;
        }

        if (!button.FocusNeighborRight.IsEmpty && button.FocusNeighborRight != root)
        {
            return button.FocusNeighborRight;
        }

        if (Action != null)
        {
            if (!Action.FocusNeighborTop.IsEmpty && Action.FocusNeighborTop != root)
            {
                return Action.FocusNeighborTop;
            }

            if (!Action.FocusNeighborBottom.IsEmpty && Action.FocusNeighborBottom != root)
            {
                return Action.FocusNeighborBottom;
            }
        }

        return new NodePath();
    }

    private bool CheckNewKeyConflicts(InputEvent @event, InputBindingEditor editor, SpecifiedInputKey? old)
    {
        // Get the conflicts with the new input.
        var conflict = editor.Conflicts(this);
        if (conflict != null)
        {
            BoundInput = old;

            // If there are conflicts detected reset the changes and ask the user.
            editor.ShowInputConflictDialog(this, conflict, @event);
            return true;
        }

        var associatedAction = Action;

        if (associatedAction?.Bindings == null)
        {
            GD.PrintErr("Can't check conflicts because associated action or its inputs is null");
            return false;
        }

        // Check if the input is already defined for this action
        // This code works by finding a pair
        for (var i = 0; i < associatedAction.Bindings.Count; ++i)
        {
            for (var x = i + 1; x < associatedAction.Bindings.Count; ++x)
            {
                // Pair found (input already defined)
                if (!associatedAction.Bindings[i].Equals(associatedAction.Bindings[x]))
                    continue;

                // Remove the binding being edited and keep the existing binding.
                Delete();
                return true;
            }
        }

        return false;
    }

    private void OnKeybindingSuccessfullyChanged()
    {
        WaitingForInput = false;
        justAdded = false;

        // Alternative button content doesn't need to become visible as it will be recreated in UpdateButtonText

        // Notify the editor so the new binding can be applied to the Godot InputMap
        EmitSignal(SignalName.BindingChanged);

        // Update the button text
        UpdateButtonText();

        // Rebind succeeded, alert the InputManager so it can resume getting input
        InputManager.PerformingRebind = false;
    }

    /// <summary>
    ///   Detect mouse button presses on this input key Control
    /// </summary>
    private void OnButtonPressed(InputEventMouseButton @event)
    {
        var editor = Editor;

        if (editor == null)
        {
            GD.PrintErr($"Can't handle button press in {nameof(InputBindingControl)} due to missing binding editor");
            return;
        }

        if (editor.IsConflictDialogOpen())
            return;

        if (editor.ListeningForInput)
            return;

        switch (@event.ButtonIndex)
        {
            case MouseButton.Left:
                wasPressingButton = true;
                OnRebindButtonPressed();
                break;
            case MouseButton.Right:
                Delete();
                break;
        }
    }

    private void OnRebindButtonPressed()
    {
        WaitingForInput = true;
        button.Text = Localization.Translate("PRESS_KEY_DOT_DOT_DOT");
        xButton.Visible = true;

        alternativeButtonContentToText?.Visible = false;

        // Notify InputManager that input rebinding has started and it should not react to input
        InputManager.PerformingRebind = true;
    }

    private void UpdateButtonText()
    {
        xButton.Visible = false;

        if (alternativeButtonContentToText != null)
        {
            alternativeButtonContentToText.QueueFree();
            alternativeButtonContentToText = null;
        }

        if (BoundInput == null)
        {
            button.Text = "error";
            button.TooltipText = string.Empty;
            return;
        }

        UpdateButtonContentFromEvent();
    }

    private void UpdateButtonContentFromEvent()
    {
        if (BoundInput!.PrefersGraphicalRepresentation)
        {
            button.Text = string.Empty;

            alternativeButtonContentToText = BoundInput.GenerateGraphicalRepresentation(graphicalLabelSettings);

            button.AddChild(alternativeButtonContentToText);

            button.CustomMinimumSize = new Vector2(alternativeButtonContentToText.Size.X + 1,
                alternativeButtonContentToText.Size.Y + 1);

            // To guard against broken inputs being entirely unknown, show the name of the key on hover
            button.TooltipText = BoundInput.ToString();
        }
        else
        {
            button.Text = BoundInput.ToString();
            button.CustomMinimumSize = new Vector2(0, 0);
            button.TooltipText = string.Empty;
        }
    }

    private void OnIconsChanged(object? sender, EventArgs eventArgs)
    {
        if (BoundInput != null && alternativeButtonContentToText != null)
        {
            UpdateButtonContentFromEvent();
        }
    }

    private void OnControllerChanged(object? sender, EventArgs eventArgs)
    {
        // This avoids duplicate refresh with the general icons changed signal
        if (KeyPromptHelper.InputMethod == ActiveInputMethod.Controller)
            return;

        OnIconsChanged(sender, eventArgs);
    }
}
