using System;
using System.Globalization;
using Godot;

/// <summary>
///   Tooltip on the tolerances section of the editor. This shows information of the current state and advice.
/// </summary>
public partial class EnvironmentalToleranceToolTip : Control, ICustomToolTip
{
#pragma warning disable CA2213
    [Export]
    [ExportCategory("Internal")]
    private Label nameLabel = null!;

    [Export]
    private Label mpLabel = null!;

    [Export]
    private CustomRichTextLabel descriptionLabel = null!;

    [Export]
    private CustomRichTextLabel extraDescription = null!;

    [Export]
    private ModifierInfoLabel osmoregulationLabel = null!;

    [Export]
    private ModifierInfoLabel healthLabel = null!;

    [Export]
    private ModifierInfoLabel processSpeedLabel = null!;

    [Export]
    private Control badlyAdaptedWarning = null!;

    [Export]
    private LabelSettings goodStatFont = null!;

    [Export]
    private LabelSettings badStatFont = null!;

    private LabelSettings defaultStatFont = null!;
#pragma warning restore CA2213

    private string? displayName;
    private float mpCost;

    [Export]
    [ExportCategory("Configuration")]
    public string DisplayName
    {
        get => displayName ?? "EnvironmentalToleranceToolTip_unset";
        set
        {
            displayName = value;
            UpdateName();
        }
    }

    [Export]
    public float MPCost
    {
        get => mpCost;
        set
        {
            mpCost = value;
            UpdateMPCost();
        }
    }

    [Export]
    public string? Description { get; set; }

    [Export]
    public string? ExtraTextAfterDescription { get; set; }

    [Export]
    public float DisplayDelay { get; set; }

    public ToolTipPositioning Positioning { get; set; } = ToolTipPositioning.ControlBottomRightCorner;

    public ToolTipTransitioning TransitionType { get; set; } = ToolTipTransitioning.Immediate;

    public bool HideOnMouseAction { get; set; }

    public Control ToolTipNode => this;

    public override void _Ready()
    {
        base._Ready();

        descriptionLabel.ExtendedBbcode = Description;
        if (ExtraTextAfterDescription != null)
        {
            extraDescription.ExtendedBbcode = ExtraTextAfterDescription;
            extraDescription.Visible = true;
        }

        badlyAdaptedWarning.Visible = false;

        defaultStatFont = healthLabel.ModifierValueFont;

        UpdateName();
        UpdateMPCost();
    }

    /// <summary>
    ///   Sets the values shown in the description. Needs to be called again when the language changes.
    /// </summary>
    /// <param name="arguments">Values for the placeholders in the translated <see cref="Description"/></param>
    public void SetDescriptionValues(params object[] arguments)
    {
        if (Description == null)
            return;

        descriptionLabel.ExtendedBbcode = Localization.Translate(Description).FormatSafe(arguments);
    }

    public void UpdateStats(ResolvedMicrobeTolerances tolerances)
    {
        // Convert stats to percentages and show
        var percentageFormat = Localization.Translate("PERCENTAGE_VALUE");

        // Show both the debuff and slider costs in the same display to not show only partial data here
        var totalOsmoregulationModifier = tolerances.OsmoregulationModifier +
            tolerances.SliderOsmoregulationAdditionalModifier;

        osmoregulationLabel.ModifierValue =
            percentageFormat.FormatSafe(StringUtils.FormatPositiveWithLeadingPlus(MathF.Round(
                (totalOsmoregulationModifier - 1) * 100, 2)));
        healthLabel.ModifierValue =
            percentageFormat.FormatSafe(
                StringUtils.FormatPositiveWithLeadingPlus(MathF.Round((tolerances.HealthModifier - 1) * 100, 1)));
        processSpeedLabel.ModifierValue =
            percentageFormat.FormatSafe(
                StringUtils.FormatPositiveWithLeadingPlus(MathF.Round((tolerances.ProcessSpeedModifier - 1) * 100, 2)));

        bool adapted = true;

        // And apply colours to good and bad stats
        if (tolerances.OsmoregulationModifier > 1)
            adapted = false;

        if (totalOsmoregulationModifier > 1)
        {
            osmoregulationLabel.ModifierValueFont = badStatFont;
        }
        else if (totalOsmoregulationModifier < 1)
        {
            osmoregulationLabel.ModifierValueFont = goodStatFont;
        }
        else
        {
            osmoregulationLabel.ModifierValueFont = defaultStatFont;
        }

        if (tolerances.HealthModifier < 1)
        {
            healthLabel.ModifierValueFont = badStatFont;
            adapted = false;
        }
        else if (tolerances.HealthModifier > 1)
        {
            healthLabel.ModifierValueFont = goodStatFont;
        }
        else
        {
            healthLabel.ModifierValueFont = defaultStatFont;
        }

        if (tolerances.ProcessSpeedModifier < 1)
        {
            processSpeedLabel.ModifierValueFont = badStatFont;
            adapted = false;
        }
        else if (tolerances.ProcessSpeedModifier > 1)
        {
            processSpeedLabel.ModifierValueFont = goodStatFont;
        }
        else
        {
            processSpeedLabel.ModifierValueFont = defaultStatFont;
        }

        badlyAdaptedWarning.Visible = !adapted;
    }

    private void UpdateName()
    {
        if (!string.IsNullOrEmpty(displayName))
        {
            nameLabel.Text = displayName;
        }
    }

    private void UpdateMPCost()
    {
        mpLabel.Text = mpCost.ToString("0.##", CultureInfo.CurrentCulture);
    }
}
