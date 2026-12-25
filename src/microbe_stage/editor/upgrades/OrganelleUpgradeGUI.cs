using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
///   Upgrade GUI that can be opened for organelle. This manages loading custom elements for different organelle types
///   and provides the base upgrade selection.
/// </summary>
public partial class OrganelleUpgradeGUI : Control
{
    private readonly Dictionary<string, MicrobePartSelection> generalUpgradeSelectorButtons = new();

#pragma warning disable CA2213
    [Export]
    private CustomConfirmationDialog popup = null!;

    [Export]
    private Container organelleSpecificContent = null!;

    [Export]
    private ScrollContainer scrollContainer = null!;

    [Export]
    private Control generalUpgradesContainer = null!;

    [Export]
    private Container upgradeSelectorButtonsContainer = null!;

    private PackedScene upgradeSelectionButtonScene = null!;
    private ButtonGroup generalUpgradeButtonGroup = null!;

    private PackedScene upgradeTooltipScene = null!;
#pragma warning restore CA2213

    private ICellEditorComponent? storedEditor;
    private IOrganelleUpgrader? upgrader;
    private OrganelleTemplate? openedForOrganelle;

    private bool registeredTooltips;
    private List<string>? currentlySelectedGeneralUpgrades;

    [Signal]
    public delegate void AcceptedEventHandler();

    public override void _Ready()
    {
        upgradeSelectionButtonScene = GD.Load<PackedScene>("res://src/microbe_stage/editor/MicrobePartSelection.tscn");
        generalUpgradeButtonGroup = new ButtonGroup();

        upgradeTooltipScene = GD.Load<PackedScene>("res://src/microbe_stage/editor/tooltips/SelectionMenuToolTip.tscn");
    }

    public void OpenForOrganelle(OrganelleTemplate organelle, string upgraderScene,
        ICellEditorComponent editorComponent, ICellEditorData editorData,
        float costMultiplier, GameProperties currentGame)
    {
        // Clear the previous editor to not send cost previews for it while setting up
        storedEditor?.EndOrganelleUpgradeCostPreview();
        storedEditor = null;

        openedForOrganelle = organelle;

        // Organelles that have no special upgrades, specify no scene, but they must have general upgrades in that case
        var availableGeneralUpgrades = organelle.Definition.AvailableUpgrades;

        bool somethingAdded = false;

        if (!string.IsNullOrEmpty(upgraderScene))
        {
            var scene = GD.Load<PackedScene>(upgraderScene);

            if (scene == null)
            {
                GD.PrintErr($"Failed to load upgrader scene for organelle of type {organelle.Definition.InternalName}");
                return;
            }

            var instance = scene.Instantiate();
            upgrader = (IOrganelleUpgrader)instance;
            upgrader.OnSettingsChanged += UpdateCostPreview;

            organelleSpecificContent.FreeChildren();
            organelleSpecificContent.AddChild(instance);

            scrollContainer.CustomMinimumSize = upgrader.GetMinDialogSize();

            somethingAdded = true;
        }
        else
        {
            organelleSpecificContent.FreeChildren();
            upgrader = null;
        }

        upgradeSelectorButtonsContainer.FreeChildren();
        generalUpgradeSelectorButtons.Clear();
        ReleaseTooltips();

        if (availableGeneralUpgrades.Count > 0 && !organelle.Definition.UpgraderSkipDefaultControls)
        {
            var tooltipGroup = GetTooltipGroup();

            var oldUpgrade = organelle.ModifiableUpgrades ?? new OrganelleUpgrades();

            // Set up the buttons for each of the available upgrades
            foreach (var availableUpgrade in availableGeneralUpgrades)
            {
                var upgrade = availableUpgrade.Value;

                var selectionButton = upgradeSelectionButtonScene.Instantiate<MicrobePartSelection>();

                var newUpgrade = new OrganelleUpgrades();
                newUpgrade.ModifiableUnlockedFeatures.Add(availableUpgrade.Key);

                var data = new OrganelleUpgradeActionData(oldUpgrade, newUpgrade, organelle);

                var cost = editorData.WhatWouldActionsCost([data]);

                selectionButton.Name = availableUpgrade.Key;
                selectionButton.SelectionGroup = generalUpgradeButtonGroup;
                selectionButton.PartName = upgrade.Name;
                selectionButton.MPCost = cost;
                selectionButton.PartIcon = upgrade.LoadedIcon;

                selectionButton.Connect(MicrobePartSelection.SignalName.OnPartSelected, new Callable(this,
                    nameof(OnGeneralUpgradeSelected)));

                // Tooltip
                var tooltip = upgradeTooltipScene.Instantiate<SelectionMenuToolTip>();
                tooltip.DisplayName = upgrade.Name;
                tooltip.Description = upgrade.Description;
                tooltip.MutationPointCost = cost;
                tooltip.ShowOsmoregulation = false;

                // TODO: add support for flavour text
                // tooltip.ProcessesDescription = upgrade.Description;
                // tooltip.Description = ...

                selectionButton.RegisterToolTipForControl(tooltip, false);
                ToolTipManager.Instance.AddToolTip(tooltip, tooltipGroup);
                registeredTooltips = true;

                upgradeSelectorButtonsContainer.AddChild(selectionButton);
                generalUpgradeSelectorButtons[availableUpgrade.Key] = selectionButton;
            }

            // Intentionally not using collection expression to avoid temporary memory allocation
            currentlySelectedGeneralUpgrades = organelle.Upgrades != null ?
                new List<string>(organelle.Upgrades.UnlockedFeatures) :
                [];

            UpdateSelectedUpgradeButton();

            generalUpgradesContainer.Visible = true;
            somethingAdded = true;
        }
        else
        {
            generalUpgradesContainer.Visible = false;
            currentlySelectedGeneralUpgrades = null;
        }

        if (!somethingAdded)
        {
            GD.PrintErr("Organelle must have at least an upgrader scene or general upgrades, " +
                $"type: {organelle.Definition.InternalName}");
            return;
        }

        popup.PopupCenteredShrink();

        scrollContainer.ScrollVertical = 0;
        upgrader?.OnStartFor(organelle, currentGame, costMultiplier);
        storedEditor = editorComponent;

        UpdateCostPreview();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleaseTooltips();
        }

        base.Dispose(disposing);
    }

    private void OnGeneralUpgradeSelected(string upgradeName)
    {
        GUICommon.Instance.PlayButtonPressSound();

        // Remove all options that are not selected
        currentlySelectedGeneralUpgrades = currentlySelectedGeneralUpgrades!.Where(u => u == upgradeName).ToList();

        // Add the new upgrade to the list to be selected (except if it is the special none value)
        if (upgradeName != Constants.ORGANELLE_UPGRADE_SPECIAL_NONE)
            currentlySelectedGeneralUpgrades.Add(upgradeName);

        UpdateSelectedUpgradeButton();
        UpdateCostPreview();
    }

    private void OnAccept()
    {
        if (storedEditor == null || openedForOrganelle == null)
        {
            GD.PrintErr("Can't apply organelle upgrades as this upgrade GUI was not opened properly");
            return;
        }

        GUICommon.Instance.PlayButtonPressSound();

        if (!TryCreateUpgradeAction(out var action))
        {
            GD.Print("Upgrader can't apply changes, not closing upgrade GUI");
            return;
        }

        // The preview must not be included in the cost calculations once the real action is applied
        storedEditor.EndOrganelleUpgradeCostPreview();

        // Only create an action and apply changes if changes were actually made
        if (action != null && !storedEditor.ApplyOrganelleUpgrade(action))
        {
            GD.Print("Can't apply organelle upgrade action");
            return;
        }

        EmitSignal(SignalName.Accepted);
    }

    /// <summary>
    ///   Creates the upgrade action matching the current GUI state
    /// </summary>
    /// <param name="action">
    ///   The created action, null if there is nothing to change compared to the current organelle state
    /// </param>
    /// <returns>False if the current settings can't be applied</returns>
    private bool TryCreateUpgradeAction(out OrganelleUpgradeActionData? action)
    {
        action = null;

        if (storedEditor == null || openedForOrganelle == null)
            return false;

        // Use the existing data as the old data or create new data if the organelle didn't have upgrades data yet
        var oldUpgrades = openedForOrganelle.ModifiableUpgrades ?? new OrganelleUpgrades();
        var newUpgrades = oldUpgrades.Clone();

        if (currentlySelectedGeneralUpgrades != null)
        {
            // Apply the general upgrades. A copy is used so that the action doesn't share the list with this GUI.
            newUpgrades.ModifiableUnlockedFeatures = new List<string>(currentlySelectedGeneralUpgrades);
        }

        if (upgrader != null)
        {
            if (!upgrader.ApplyChanges(storedEditor, newUpgrades))
                return false;
        }

        // If there was no previous upgrade, we want to skip creating an upgrade if the GUI was left in the default
        // state (i.e. the user didn't actually change anything).
        // So this check prevents creating an action if the current state is the default state.
        if (openedForOrganelle.ModifiableUpgrades == null && newUpgrades.UnlockedFeatures.Count < 1 &&
            (upgrader == null || upgrader.IsCurrentStateDefault()))
        {
            return true;
        }

        // Only create an action if changes were actually made
        if (!newUpgrades.Equals(oldUpgrades))
            action = new OrganelleUpgradeActionData(oldUpgrades, newUpgrades, openedForOrganelle);

        return true;
    }

    /// <summary>
    ///   Shows the cost of the currently selected upgrades in the editor's MP bar
    /// </summary>
    private void UpdateCostPreview()
    {
        if (storedEditor == null || openedForOrganelle == null)
            return;

        // Failure to create the action just means no cost can be shown (usually due to invalid settings that are
        // currenly picked by the player)
        TryCreateUpgradeAction(out var action);

        storedEditor.ShowOrganelleUpgradeCostPreview(action);
    }

    /// <summary>
    ///   Called whenever the popup is hidden, also after accepting
    /// </summary>
    private void OnCancel()
    {
        GUICommon.Instance.PlayButtonPressSound();

        storedEditor?.EndOrganelleUpgradeCostPreview();
    }

    private void UpdateSelectedUpgradeButton()
    {
        bool selectedAButton = false;
        MicrobePartSelection? defaultOption = null;

        foreach (var selectorButton in generalUpgradeSelectorButtons)
        {
            // Select the upgrade button that is currently in the organelle data
            if (currentlySelectedGeneralUpgrades!.Contains(selectorButton.Key))
            {
                selectorButton.Value.Selected = true;
                selectedAButton = true;
            }
            else
            {
                selectorButton.Value.Selected = false;
            }

            if (selectorButton.Key == Constants.ORGANELLE_UPGRADE_SPECIAL_NONE)
                defaultOption = selectorButton.Value;
        }

        // Select the default button if nothing else is selected
        if (!selectedAButton && defaultOption != null)
        {
            defaultOption.Selected = true;
        }
    }

    private void ReleaseTooltips()
    {
        if (registeredTooltips)
            ToolTipManager.Instance.ClearToolTips(GetTooltipGroup());

        registeredTooltips = false;
    }

    private string GetTooltipGroup()
    {
        return $"organelleUpgradeGUI_{GetInstanceId()}";
    }
}
