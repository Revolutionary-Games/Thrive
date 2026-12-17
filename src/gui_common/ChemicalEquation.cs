using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
///   Shows a single chemical equation in a control
/// </summary>
public partial class ChemicalEquation : CheckButton
{
#pragma warning disable CA2213
    [Export]
    public LabelSettings DefaultTitleFont = null!;

    private readonly StringName rotationName = new("rotation");

    [Export]
    private Label? title;

    [Export]
    private TextureRect spinner = null!;

    [Export]
    private Control? spinnerController;

    [Export]
    private Container firstLineContainer = null!;

    [Export]
    private Container environmentalPartContainer = null!;

    [Export]
    private LabelSettings speedLimitedTitleFont = null!;

    [Export]
    private Texture2D equationArrowTexture = null!;

    [Export]
    private Control mainContainer = null!;

    [Export]
    private ProgressBar processSpeedBar = null!;

    [Export]
    private Control processInactiveMarker = null!;

    // Dynamically generated controls
    private CompoundListBox? leftSide;
    private TextureRect? equationArrow;
    private CompoundListBox? rightSide;
    private Label? perSecondLabel;
    private Label? environmentSeparator;
    private CompoundListBox? environmentSection;

    private ShaderMaterial spinnerMaterial = null!;
#pragma warning restore CA2213

    private IProcessDisplayInfo? equationFromProcess;
    private bool showSpinner;
    private bool showToggle;
    private bool showSpeedBar;

    // TODO: if some people prefer this on, add a GUI option to default this value as on
    private bool showFullSecondText;

    private Color defaultTitleColour = Colors.White;

    /// <summary>
    ///   For some reason resizing the process panel causes the spinner to reset to the initial rotation, so we use
    ///   this intermediate value to not have that happen.
    /// </summary>
    private float currentSpinnerRotation;

    /// <summary>
    ///   True when the process has no inputs (or only environmental inputs).
    ///   If true, a plus sign will be used before the output amounts.
    /// </summary>
    private bool hasNoInputs;

    [Signal]
    public delegate void ToggleProcessPressedEventHandler(ChemicalEquation thisEquation, bool enabled);

    public IProcessDisplayInfo? EquationFromProcess
    {
        get => equationFromProcess;
        set
        {
            if (equationFromProcess == null && value == null)
                return;

            if (value != null && equationFromProcess?.Equals(value) == true)
                return;

            equationFromProcess = value;
            UpdateEquation();
        }
    }

    public bool ShowSpinner
    {
        get => showSpinner;
        set
        {
            showSpinner = value;
            UpdateHeader();
        }
    }

    public bool ShowToggle
    {
        get => showToggle;
        set
        {
            showToggle = value;
            UpdateHeader();
        }
    }

    public bool ShowSpeedBar
    {
        get => showSpeedBar;
        set
        {
            showSpeedBar = value;
            UpdateSpeedBar();
        }
    }

    public bool ProcessEnabled
    {
        get
        {
            if (EquationFromProcess == null)
                return true;

            return EquationFromProcess.Enabled;
        }
        set
        {
            if (EquationFromProcess == null)
            {
                GD.PrintErr("Display info isn't assigned to a ChemicalEquation, can't toggle process");
                return;
            }

            EmitSignal(SignalName.ToggleProcessPressed, this, value);
        }
    }

    /// <summary>
    ///   If true, then "/ second" is shown after the process inputs and outputs
    /// </summary>
    public bool ShowPerSecondLabel { get; set; } = true;

    public float ExternalSpeedModifier { get; set; } = 1.0f;

    /// <summary>
    ///   Only if this is true, the text "/ second" is shown fully, instead of being abbreviated to ` / s`
    /// </summary>
    public bool ShowFullSecondText
    {
        get => showFullSecondText;
        set
        {
            if (value == showFullSecondText)
                return;

            showFullSecondText = value;
            UpdateSecondLabel();
        }
    }

    /// <summary>
    ///   If true, this will automatically check the set process for changes
    /// </summary>
    public bool AutoRefreshProcess { get; set; } = true;

    public float SpinnerBaseSpeed { get; set; } = Constants.DEFAULT_PROCESS_SPINNER_SPEED;

    /// <summary>
    ///   If true, the title colour will be changed to red if EquationFromProcess has any limiting compounds.
    /// </summary>
    public bool MarkRedOnLimitingCompounds { get; set; }

    public override void _Ready()
    {
        spinnerMaterial = (ShaderMaterial)spinner.Material;

        UpdateEquation();

        RecalculateMinimumSize();
    }

    public override void _EnterTree()
    {
        base._EnterTree();
        Localization.Instance.OnTranslationsChanged += OnTranslationsChanged;
    }

    public override void _ExitTree()
    {
        base._ExitTree();
        Localization.Instance.OnTranslationsChanged -= OnTranslationsChanged;
    }

    public override void _Process(double delta)
    {
        if (ShowSpinner && EquationFromProcess != null)
        {
            // Do not process the spinning if the game is paused (this node itself needs to be unpaused so that
            // scrolling works)
            if (!PauseManager.Instance.Paused)
            {
                double totalSpeed = EquationFromProcess.CurrentSpeed * SpinnerBaseSpeed * ExternalSpeedModifier;
                float rotationDelta = (float)(delta * totalSpeed);
                currentSpinnerRotation += rotationDelta;
                currentSpinnerRotation %= MathF.Tau;

                spinnerMaterial.SetShaderParameter(rotationName, currentSpinnerRotation);
            }
        }

        if (AutoRefreshProcess)
            UpdateEquation();
    }

    public override Vector2 _GetMinimumSize()
    {
        return mainContainer.GetMinimumSize();
    }

    public override void _Pressed()
    {
        ProcessEnabled = !ProcessEnabled;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            rotationName.Dispose();
        }

        base.Dispose(disposing);
    }

    private void OnTranslationsChanged()
    {
        UpdateHeader();

        UpdateSecondLabel();

        environmentSeparator?.Text = GetEnvironmentLabelText();
    }

    private void UpdateSecondLabel()
    {
        perSecondLabel?.Text = showFullSecondText ?
            Localization.Translate("PER_SECOND_SLASH") :
            Localization.Translate("PER_SECOND_ABBREVIATION");
    }

    private void UpdateEquation()
    {
        if (title == null)
            return;

        if (EquationFromProcess == null)
        {
            Visible = false;
            firstLineContainer.FreeChildren();
            environmentalPartContainer.FreeChildren();
            leftSide = null;
            equationArrow = null;
            rightSide = null;
            perSecondLabel = null;
            environmentSeparator = null;
            environmentSection = null;
            return;
        }

        Visible = true;

        // Title and spinner
        UpdateHeader();

        var normalInputs = EquationFromProcess.Inputs.ToList();
        var environmentalInputs = EquationFromProcess.EnvironmentalInputs.ToList();

        // TODO: add detection when this should be intelligently split onto multiple lines

        // Inputs of the process
        UpdateLeftSide(normalInputs);

        // Outputs of the process
        UpdateRightSide();

        if (perSecondLabel == null && ShowPerSecondLabel)
        {
            perSecondLabel = new Label
            {
                Text = showFullSecondText ?
                    Localization.Translate("PER_SECOND_SLASH") :
                    Localization.Translate("PER_SECOND_ABBREVIATION"),
            };
            firstLineContainer.AddChild(perSecondLabel);
        }

        // Environment conditions
        UpdateEnvironmentPart(environmentalInputs);

        UpdateSpeedBar();

        processInactiveMarker.Visible = EquationFromProcess.CurrentSpeed <= 0.0f;

        ApplyProcessToggleValue();

        RecalculateMinimumSize();
    }

    private void UpdateSpeedBar()
    {
        processSpeedBar.Visible = showSpeedBar;
        processSpeedBar.Value = EquationFromProcess?.CurrentSpeed ?? 0.0f;
    }

    private void UpdateHeader()
    {
        spinnerController?.Visible = ShowSpinner;

        if (title == null || EquationFromProcess == null)
            return;

        title.Text = EquationFromProcess.Name;

        if (MarkRedOnLimitingCompounds && EquationFromProcess.LimitingCompounds is { Count: > 0 })
        {
            title.LabelSettings = speedLimitedTitleFont;
        }
        else
        {
            title.LabelSettings = DefaultTitleFont;
        }
    }

    private void UpdateLeftSide(List<KeyValuePair<Compound, float>> normalInputs)
    {
        if (normalInputs.Count == 0)
        {
            // Just environmental stuff
            hasNoInputs = true;

            equationArrow?.Visible = false;

            leftSide?.Visible = false;
        }
        else
        {
            // Something turns into something else, uses the arrow notation
            hasNoInputs = false;

            // Show the inputs
            if (leftSide == null)
            {
                leftSide = new CompoundListBox
                {
                    MakeSureSmallValuesAreShown = true,
                };

                firstLineContainer.AddChild(leftSide);
            }

            leftSide.Visible = true;

            leftSide.UpdateCompounds(normalInputs, EquationFromProcess!.LimitingCompounds);

            // And the arrow
            if (equationArrow == null)
            {
                equationArrow = new TextureRect
                {
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    CustomMinimumSize = new Vector2(20, 20),
                    Texture = equationArrowTexture,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    SizeFlagsVertical = SizeFlags.ShrinkCenter,
                };
                firstLineContainer.AddChild(equationArrow);
            }

            equationArrow.Visible = true;
        }
    }

    private void UpdateRightSide()
    {
        if (rightSide == null)
        {
            rightSide = new CompoundListBox();
            firstLineContainer.AddChild(rightSide);
        }

        rightSide.PrefixPositiveWithPlus = hasNoInputs;

        rightSide.UpdateCompounds(EquationFromProcess!.Outputs, EquationFromProcess.LimitingCompounds);
    }

    private void UpdateEnvironmentPart(List<KeyValuePair<Compound, float>> environmentalInputs)
    {
        if (environmentalInputs.Count > 0)
        {
            if (environmentSeparator == null)
            {
                environmentSeparator = new Label
                {
                    Text = GetEnvironmentLabelText(),
                    CustomMinimumSize = new Vector2(30, 20),
                    HorizontalAlignment = HorizontalAlignment.Center,
                };

                environmentalPartContainer.AddChild(environmentSeparator);
            }

            environmentSeparator.Visible = true;

            if (environmentSection == null)
            {
                environmentSection = new CompoundListBox { PartSeparator = ", ", UsePercentageDisplay = true };
                environmentalPartContainer.AddChild(environmentSection);
            }

            environmentSection.Visible = true;

            environmentSection.UpdateCompounds(environmentalInputs, EquationFromProcess!.LimitingCompounds);
        }
        else
        {
            environmentSeparator?.Visible = false;

            environmentSection?.Visible = false;
        }
    }

    private string GetEnvironmentLabelText()
    {
        return Localization.Translate("PROCESS_ENVIRONMENT_SEPARATOR");
    }

    private void ApplyProcessToggleValue()
    {
        ButtonPressed = ProcessEnabled && showToggle;
    }

    private void RecalculateMinimumSize()
    {
        var newMinSize = _GetMinimumSize();

        if (newMinSize != CustomMinimumSize)
            CustomMinimumSize = newMinSize;
    }
}
