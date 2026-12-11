using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
///   Shows keys associated with one Godot input action, for example g_move_forward.
///   Contains <see cref="InputBindingControl"/> instances that handle rebinding.
/// </summary>
/// <remarks>
///   <para>
///     The + button adds a binding control and prompts the user for its input.
///   </para>
/// </remarks>
public partial class InputActionBindingRow : VBoxContainer, IInputBindingContext
{
    private readonly List<InputBindingControl> bindings = new();

#pragma warning disable CA2213
    [Export]
    private Label inputActionHeader = null!;

    [Export]
    private HBoxContainer bindingsContainer = null!;

    [Export]
    private Button addBindingButton = null!;
#pragma warning restore CA2213

    private FocusFlowDynamicChildrenHelper focusHelper = null!;

    private WeakReference<InputBindingGroup>? associatedGroup;

    [Signal]
    public delegate void BindingsChangedEventHandler();

    /// <summary>
    ///   The Godot-specific action name
    /// </summary>
    /// <example>
    ///   g_move_left, g_zoom_in
    /// </example>
    public string InputName { get; set; } = string.Empty;

    /// <summary>
    ///   The string presented to the user
    /// </summary>
    /// <example>
    ///   Move left, Zoom in
    /// </example>
    public string? DisplayName { get; set; }

    /// <summary>
    ///   All the binding controls for this action.
    /// </summary>
    public IReadOnlyList<InputBindingControl> Bindings => bindings;

    InputBindingGroup? IInputBindingContext.Group => Group;

    internal InputBindingGroup? Group
    {
        get
        {
            if (associatedGroup == null)
                return null;

            associatedGroup.TryGetTarget(out var group);
            return group;
        }
    }

    /// <summary>
    ///   Sets up the inputs and adds them as children.
    /// </summary>
    public override void _Ready()
    {
        if (string.IsNullOrEmpty(InputName))
            throw new InvalidOperationException($"{nameof(InputName)} can't be empty");

        if (DisplayName == null)
            throw new InvalidOperationException($"{nameof(DisplayName)} can't be null");

        inputActionHeader.Text = DisplayName;

        foreach (var binding in bindings)
        {
            AttachBinding(binding);
        }

        bindingsContainer.MoveChild(addBindingButton, bindings.Count);

        focusHelper = new FocusFlowDynamicChildrenHelper(this,
            FocusFlowDynamicChildrenHelper.NavigationToChildrenDirection.None,
            FocusFlowDynamicChildrenHelper.NavigationInChildrenDirection.Horizontal);
    }

    public override void _EnterTree()
    {
        base._EnterTree();

        addBindingButton.RegisterToolTipForControl("addInputButton", "options", false);
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        addBindingButton.UnRegisterToolTipForControl("addInputButton", "options");
    }

    /// <summary>
    ///   Called by <see cref="InputBindingGroup.NotifyFocusAdjusted"/> to finish the recursive adjustment of navigation
    ///   flow
    /// </summary>
    public void NotifyFocusAdjusted()
    {
        focusHelper.ReReadOwnerNeighbours();

        var focusableChildren = bindings.SelectFirstFocusableChild().Append(addBindingButton).ToList();

        focusHelper.ApplyNavigationFlow(focusableChildren);

        // To make navigation a bit nicer we trap these like this as exiting the inputs list accidentally will
        // make it hard to get back to where the user was
        focusHelper.MakeFirstAndLastChildDeadEnds(focusableChildren);
    }

    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(null, obj))
            return false;
        if (ReferenceEquals(this, obj))
            return true;
        if (obj.GetType() != GetType())
            return false;

        return string.Equals(((InputActionBindingRow)obj).InputName, InputName, StringComparison.InvariantCulture);
    }

    public override int GetHashCode()
    {
        return InputName.GetHashCode();
    }

    internal static InputActionBindingRow BuildGUI(InputBindingGroup associatedGroup, NamedInputAction data,
        IEnumerable<SpecifiedInputKey> inputs)
    {
        if (!associatedGroup.AssociatedEditor.TryGetTarget(out var editor))
            throw new ArgumentException("Group has no binding editor", nameof(associatedGroup));

        var row = editor.InputActionBindingRowScene.Instantiate<InputActionBindingRow>();

        row.InputName = data.InputName;
        row.DisplayName = data.Name;
        row.associatedGroup = new WeakReference<InputBindingGroup>(associatedGroup);
        row.bindings.AddRange(inputs.Select(i => InputBindingControl.BuildGUI(row, editor, i)));
        row.Connect(SignalName.BindingsChanged, new Callable(editor, nameof(InputBindingEditor.OnBindingsChanged)));

        return row;
    }

    /// <summary>
    ///   The small + button has been pressed
    /// </summary>
    private void OnAddBindingButtonPressed()
    {
        var editor = ((IInputBindingContext)this).Editor;
        if (editor == null)
            throw new InvalidOperationException("Action row has no binding editor");

        var binding = InputBindingControl.BuildGUI(this, editor, null);
        bindings.Add(binding);
        AttachBinding(binding);
        bindingsContainer.MoveChild(addBindingButton, bindings.Count);
    }

    private void AttachBinding(InputBindingControl binding)
    {
        binding.Connect(InputBindingControl.SignalName.BindingChanged, new Callable(this, nameof(OnBindingChanged)));
        binding.Connect(InputBindingControl.SignalName.RemovalRequested,
            new Callable(this, nameof(OnBindingRemovalRequested)));
        bindingsContainer.AddChild(binding);
    }

    private void OnBindingChanged()
    {
        EmitSignal(SignalName.BindingsChanged);
    }

    private void OnBindingRemovalRequested(InputBindingControl binding)
    {
        // Bindings can compare equal during duplicate detection. Remove the control that requested it.
        var index = bindings.FindIndex(b => ReferenceEquals(b, binding));
        if (index < 0)
            return;

        // Focus needs to be moved before the binding is detached, otherwise the focus is lost or jumps away from this
        // action, which is especially annoying when using a controller
        var hadFocus = binding.ContainsFocus();

        bindings.RemoveAt(index);

        if (hadFocus)
            FocusNearRemovedBinding(index);

        binding.DetachAndQueueFree();
        EmitSignal(SignalName.BindingsChanged);
    }

    /// <summary>
    ///   Gives focus to a control in this row close to a removed binding. This doesn't use the focus neighbours as
    ///   they aren't set yet for newly added bindings and are only updated after a delay.
    /// </summary>
    /// <param name="removedIndex">The index the removed binding was at before it was removed</param>
    private void FocusNearRemovedBinding(int removedIndex)
    {
        // Prefer the binding to the left, then the one that took the place of the removed binding, and finally the
        // add button that always exists
        if (removedIndex > 0)
        {
            bindings[removedIndex - 1].MakeInputButtonGrabFocus();
        }
        else if (removedIndex < bindings.Count)
        {
            bindings[removedIndex].MakeInputButtonGrabFocus();
        }
        else
        {
            addBindingButton.GrabFocus();
        }
    }
}
