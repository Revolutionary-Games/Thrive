using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
///   Manages showing tab buttons and making them keyboard and controller navigable
/// </summary>
public partial class TabButtons : HBoxContainer
{
    /// <summary>
    ///   When true the tab left and right change buttons loop to the other side when the end is reached
    /// </summary>
    [Export]
    public bool TabsLoop;

    /// <summary>
    ///   When true, the tab buttons will not wrap if overflowing.
    /// </summary>
    [Export]
    public bool NoWrap;

    [Export]
    public PressType TabChangeTriggerMethod = PressType.PressedSignal;

    /// <summary>
    ///   If enabled the left/right tab switch indicators take up the same space they would even when they are
    ///   invisible
    /// </summary>
    [Export]
    public bool MoveIndicatorsTakeUpSpaceWhileInvisible;

    private readonly List<Control> tabButtons = new();

    private readonly Color enabledIndicatorModulate = new(1, 1, 1, 1);
    private readonly Color disabledIndicatorModulate = new(1, 1, 1, 0.35f);

    private TabLevel levelOnScreen = TabLevel.Primary;

#pragma warning disable CA2213
    [Export]
    private Container? leftContainer;

    [Export]
    private Control leftPadding = null!;

    [Export]
    private KeyPrompt? leftButtonIndicator;

    [Export]
    private Container rightContainer = null!;

    [Export]
    private Control rightPadding = null!;

    [Export]
    private KeyPrompt rightButtonIndicator = null!;

    [Export]
    private Container tabButtonsContainer = null!;

    [Export]
    private Container tabButtonsContainerNoWrap = null!;
#pragma warning restore CA2213

    private StringName? horizontalSeparationName;

    public enum PressType
    {
        SetPressedState,
        PressedSignal,
    }

    public bool NodeReferencesResolved { get; private set; }

    /// <summary>
    ///   The level of tabs this Control controls. Only one tab control of each level may be enabled at once, otherwise
    ///   unexpected stuff will happen
    /// </summary>
    [Export]
    public TabLevel LevelOnScreen
    {
        get => levelOnScreen;
        set
        {
            levelOnScreen = value;
            UpdateChangeButtonVisibility();
            UpdateChangeButtonActionNames();
        }
    }

    public override void _Ready()
    {
        ResolveNodeReferences();

        // This is hidden in the editor to make other scenes nicer that use the tab buttons
        tabButtonsContainer.Visible = !NoWrap;
        tabButtonsContainerNoWrap.Visible = NoWrap;

        UpdateChangeButtonActionNames();

        AdjustSceneAddedChildren();

        CheckControllerInput(null, EventArgs.Empty);

        UpdateIndicatorGreyOutState();
    }

    public void ResolveNodeReferences()
    {
        if (NodeReferencesResolved)
            return;

        NodeReferencesResolved = true;
    }

    public override void _EnterTree()
    {
        base._EnterTree();

        KeyPromptHelper.IconsChanged += CheckControllerInput;

        InputManager.RegisterReceiver(this);

        // Skip updating stuff before ready is called
        if (leftContainer == null)
            return;

        AdjustSceneAddedChildren();

        CheckControllerInput(null, EventArgs.Empty);
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        KeyPromptHelper.IconsChanged -= CheckControllerInput;

        InputManager.UnregisterReceiver(this);
    }

    public void AddNewTab(Button button)
    {
        button.FocusMode = FocusModeEnum.None;

        if (NoWrap)
        {
            tabButtonsContainerNoWrap.AddChild(button);
        }
        else
        {
            tabButtonsContainer.AddChild(button);
        }

        tabButtons.Add(button);
    }

    public void ClearTabButtons()
    {
        foreach (var tabButton in tabButtons)
        {
            tabButton.DetachAndQueueFree();
        }

        tabButtons.Clear();
    }

    /// <summary>
    ///   Maps a path from a static scene path to one that has been adjusted for the tab buttons modifying its children
    /// </summary>
    /// <param name="pathToTabs">The path to this instance of tabs</param>
    /// <param name="specificTabButtonPath">The specific button that needs adjusting</param>
    /// <returns>The adjusted path</returns>
    public NodePath GetAdjustedButtonPath(NodePath pathToTabs, NodePath specificTabButtonPath)
    {
        // When loading a save this can get called before _Ready is called so we ensure the node references are
        // up to date here
        ResolveNodeReferences();

        var inputString = specificTabButtonPath.ToString();
        var tabPathString = pathToTabs.ToString();

        if (inputString.StartsWith(tabPathString))
            inputString = inputString.Substring(tabPathString.Length + 1);

        return new NodePath(
            $"{tabPathString}/{(NoWrap ? tabButtonsContainerNoWrap.Name : tabButtonsContainer.Name)}/{inputString}");
    }

    // Due to the way our input system works, we need to listen to all the types of inputs at once and then after
    // receiving the input determine if those inputs were relevant for us

    [RunOnKeyDown("ui_tab_right", Priority = 1, RunWhilePaused = true)]
    public bool OnNextPrimaryTab()
    {
        if (LevelOnScreen != TabLevel.Primary)
            return false;

        if (!CanNavigateTabs())
            return false;

        TryToMoveToNextTab();

        // For now always consume without checking if tab change actually worked
        return true;
    }

    [RunOnKeyDown("ui_tab_secondary_right", Priority = 1, RunWhilePaused = true)]
    public bool OnNextSecondaryTab()
    {
        if (LevelOnScreen != TabLevel.Secondary)
            return false;

        if (!CanNavigateTabs())
            return false;

        TryToMoveToNextTab();

        return true;
    }

    [RunOnKeyDown("ui_tab_left", Priority = 1, RunWhilePaused = true)]
    public bool OnPreviousPrimaryTab()
    {
        if (LevelOnScreen != TabLevel.Primary)
            return false;

        if (!CanNavigateTabs())
            return false;

        TryToMoveToPreviousTab();

        return true;
    }

    [RunOnKeyDown("ui_tab_secondary_left", Priority = 1, RunWhilePaused = true)]
    public bool OnPreviousSecondaryTab()
    {
        if (LevelOnScreen != TabLevel.Secondary)
            return false;

        if (!CanNavigateTabs())
            return false;

        TryToMoveToPreviousTab();

        return true;
    }

    /// <summary>
    ///   Sets an appropriate custom minimum width in order to fit the real sizes of all the included buttons and both
    ///   indicators on a single line by finding the width of all the nodes that are being used.
    /// </summary>
    public void SetCustomMinimumSize()
    {
        // Start by adding together the widths of all the tab buttons
        float newCustomMinimum = 0.0f;
        foreach (var button in tabButtons)
        {
            newCustomMinimum += button.Size.X;
        }

        // Find the distance between each button (should get 0 if the constant doesn't exist, no need to check)
        horizontalSeparationName ??= new StringName("h_separation");
        var separationBetweenButtons = tabButtonsContainer.GetThemeConstant(horizontalSeparationName);

        // Add 2x because the distance appears to be applied on both sides of each button
        newCustomMinimum += (separationBetweenButtons * 2) * tabButtons.Count;

        // Add the size of the left and right containers if they are visible or take up space when invisible
        if ((leftContainer is { Visible: true } && rightContainer is { Visible: true }) ||
            (MoveIndicatorsTakeUpSpaceWhileInvisible && leftContainer is not null))
        {
            newCustomMinimum += rightContainer.Size.X + leftContainer.Size.X;
        }

        // Have to make a new vector to set as CustomMinimumSize's get only gets a temporary value
        CustomMinimumSize = new Vector2(newCustomMinimum, CustomMinimumSize.Y);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (horizontalSeparationName != null)
            {
                horizontalSeparationName.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    private bool CanNavigateTabs()
    {
        if (!IsVisibleInTree())
            return false;

        var pauseMenu = PauseMenu.Instance;
        return !pauseMenu.Visible || pauseMenu.IsAncestorOf(this);
    }

    private void TryToMoveToNextTab()
    {
        bool foundPressed = false;
        Button? firstTab = null;

        foreach (var potentialButton in tabButtons)
        {
            if (potentialButton is Button button)
            {
                if (!button.Visible || button.Disabled)
                    continue;

                firstTab ??= button;

                if (foundPressed)
                {
                    // Found an unpressed button
                    // We assume here that clicking the new button will correctly clear the old one as otherwise
                    // mouse control would be broken as well
                    PressButton(button);
                    return;
                }

                if (button.ButtonPressed)
                {
                    foundPressed = true;
                }
            }
        }

        if (firstTab == null)
        {
            GD.PrintErr("TabButtons not setup correctly");
            return;
        }

        // If we are specified as looping, move back to the start
        if (TabsLoop)
        {
            PressButton(firstTab);
        }
    }

    private void TryToMoveToPreviousTab()
    {
        Button? previousButton = null;

        foreach (var potentialButton in tabButtons)
        {
            if (potentialButton is Button button)
            {
                if (button.ButtonPressed)
                {
                    // When we find a pressed button, we want to move to press the previously seen button
                    if (previousButton != null)
                    {
                        PressButton(previousButton);
                        return;
                    }

                    // If we don't have a previous button, then we loop until the end and rely on the previous button
                    // variable
                }

                if (button.Visible && !button.Disabled)
                    previousButton = button;
            }
        }

        if (previousButton == null)
        {
            GD.PrintErr("TabButtons not setup correctly for previous tab action");
            return;
        }

        // If we are specified as looping, move to the last tab
        if (TabsLoop)
        {
            PressButton(previousButton);
        }
    }

    /// <summary>
    ///   Greys out the left/right tab change indicators when the currently pressed tab is at that end and the tabs
    ///   don't loop, to hint that pressing in that direction does nothing.
    /// </summary>
    private void UpdateIndicatorGreyOutState()
    {
        if (leftButtonIndicator == null)
            return;

        // When tabs loop there's never a real end, so both indicators stay fully visible
        if (TabsLoop)
        {
            leftButtonIndicator.Modulate = enabledIndicatorModulate;
            rightButtonIndicator.Modulate = enabledIndicatorModulate;
            return;
        }

        Button? firstVisibleButton = null;
        Button? lastVisibleButton = null;

        foreach (var potentialButton in tabButtons)
        {
            if (potentialButton is Button button)
            {
                if (!button.Visible || button.Disabled)
                    continue;

                firstVisibleButton ??= button;
                lastVisibleButton = button;
            }
        }

        var atFirst = firstVisibleButton != null && firstVisibleButton.ButtonPressed;
        var atLast = lastVisibleButton != null && lastVisibleButton.ButtonPressed;

        leftButtonIndicator.Modulate = atFirst ? disabledIndicatorModulate : enabledIndicatorModulate;
        rightButtonIndicator.Modulate = atLast ? disabledIndicatorModulate : enabledIndicatorModulate;
    }

    private void PressButton(Button button)
    {
        // None of the methods seem to work in all cases so we just allow the GUI creator to define which is the right
        // way
        switch (TabChangeTriggerMethod)
        {
            case PressType.SetPressedState:
                button.ButtonPressed = true;
                break;
            case PressType.PressedSignal:
            {
                button.EmitSignal("pressed");

                // These don't seem to work in any current case but might just be necessary in the future
                // button.EmitSignal("button_down");
                // button.EmitSignal("button_up");

                // If the button doesn't move to pressed state, set it here. This makes some differently made tab
                // controlled buttons work (auto-evo exploring tool, for example)
                if (!button.ButtonPressed)
                    button.ButtonPressed = true;

                break;
            }

            default:
                throw new ArgumentOutOfRangeException();
        }

        UpdateIndicatorGreyOutState();
    }

    /// <summary>
    ///   This control supports either dynamically adding the tabs through code or in the scene tree so this method is
    ///   needed to put the child buttons in the right place
    /// </summary>
    private void AdjustSceneAddedChildren()
    {
        foreach (var child in GetChildren().OfType<Control>())
        {
            // Move all children that aren't our own scene set children to the buttons container
            if (child.Equals(leftContainer) || child.Equals(rightContainer) || child.Equals(tabButtonsContainer) ||
                child.Equals(leftPadding) || child.Equals(rightPadding) || child.Equals(tabButtonsContainerNoWrap))
            {
                continue;
            }

            // Found a button to move
            tabButtons.Add(child);
            child.ReParent(NoWrap ? tabButtonsContainerNoWrap : tabButtonsContainer);

            // Make all of the added things visible, this is because line splitting doesn't work by default in the
            // editor so some scenes will want to hide the tab buttons in the editor
            child.Visible = true;

            // Auto disable the focus mode as that's not wanted for tab buttons, this makes things simpler in the
            // scenes that specify tab buttons
            if (child is Button button)
                button.FocusMode = FocusModeEnum.None;
        }
    }

    private void CheckControllerInput(object? sender, EventArgs e)
    {
        UpdateChangeButtonVisibility();
    }

    private void UpdateChangeButtonVisibility()
    {
        if (leftContainer == null)
            return;

        // TODO: for people who want to purely use a keyboard we need an option to always show the tab navigation
        // buttons
        if (KeyPromptHelper.InputMethod == ActiveInputMethod.Controller && LevelOnScreen != TabLevel.Uncontrollable)
        {
            leftContainer.Visible = true;
            rightContainer.Visible = true;

            leftPadding.Visible = false;
            rightPadding.Visible = false;
        }
        else
        {
            leftContainer.Visible = false;
            rightContainer.Visible = false;

            leftPadding.Visible = MoveIndicatorsTakeUpSpaceWhileInvisible;
            rightPadding.Visible = MoveIndicatorsTakeUpSpaceWhileInvisible;
        }
    }

    private void UpdateChangeButtonActionNames()
    {
        if (leftButtonIndicator == null)
            return;

        string wantedLeft;
        string wantedRight;

        switch (LevelOnScreen)
        {
            case TabLevel.Primary:
                wantedLeft = "ui_tab_left";
                wantedRight = "ui_tab_right";
                break;
            case TabLevel.Secondary:
                wantedLeft = "ui_tab_secondary_left";
                wantedRight = "ui_tab_secondary_right";
                break;
            case TabLevel.Uncontrollable:
                // When uncontrollable the control buttons are hidden so we don't need to update the actions
                return;
            default:
                throw new ArgumentOutOfRangeException();
        }

        leftButtonIndicator.ActionName = wantedLeft;
        rightButtonIndicator.ActionName = wantedRight;
    }
}
