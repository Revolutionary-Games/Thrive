using System;
using Godot;

/// <summary>
///   Upgrade GUI for the flagellum that allows changing its length
/// </summary>
public partial class FlagellumUpgradeGUI : VBoxContainer, IOrganelleUpgrader
{
#pragma warning disable CA2213
    [Export]
    private Slider lengthSlider = null!;
#pragma warning restore CA2213

    /// <inheritdoc/>
    public event Action? OnSettingsChanged;

    public override void _Ready()
    {
        // Make sure GUI follows code constants
        lengthSlider.MaxValue = Constants.FLAGELLA_MAX_UPGRADE_LENGHT;
        lengthSlider.MinValue = Constants.FLAGELLA_MIN_UPGRADE_LENGHT;
    }

    public void OnStartFor(OrganelleTemplate organelle, GameProperties currentGame, float costMultiplier)
    {
        if (organelle.Upgrades?.CustomUpgradeData is FlagellumUpgrades flagellumUpgrades)
        {
            lengthSlider.Value = flagellumUpgrades.LengthFraction;
        }
        else
        {
            lengthSlider.Value = 0;
        }
    }

    public bool ApplyChanges(ICellEditorComponent editorComponent, OrganelleUpgrades organelleUpgrades)
    {
        organelleUpgrades.CustomUpgradeData = new FlagellumUpgrades((float)lengthSlider.Value);

        return true;
    }

    public bool IsCurrentStateDefault()
    {
        return MathUtils.IsEqualApproximately((float)lengthSlider.Value, 0, MathUtils.EPSILON);
    }

    public Vector2 GetMinDialogSize()
    {
        return new Vector2(420, 135);
    }

    private void OnLengthChanged(float value)
    {
        _ = value;
        OnSettingsChanged?.Invoke();
    }
}
