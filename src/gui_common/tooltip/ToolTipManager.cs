using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

/// <summary>
///   Holds and handles a collection of custom tooltip Controls.
/// </summary>
[GodotAutoload]
public partial class ToolTipManager : CanvasLayer
{
    /// <summary>
    ///   This must be in sync with the name of the default group node in the ToolTipManager scene.
    /// </summary>
    public const string DEFAULT_GROUP_NAME = "default";

    private const double AUTO_SCROLLING_DELAY = 2.0f;
    private const float AUTO_SCROLLING_SPEED = 40.0f;

    /// <summary>
    ///   How many frames (game updates) a tooltip stays transparent before it is made visible to avoid re-layout
    ///   causing visible jumps to a tooltip that just appeared. This has to be at least 3 to remove the flicker, 2
    ///   is too little.
    /// </summary>
    private const int TOOLTIP_INVISIBLE_FRAMES = 3;

    private static ToolTipManager? instance;

    /// <summary>
    ///   Collection of tooltips in a group, with Key being the group node
    ///   and Value the tooltips inside it
    /// </summary>
    private readonly Dictionary<Control, List<ICustomToolTip>> tooltips = new();

    private readonly Dictionary<string, Control> groupsByName = new();

#pragma warning disable CA2213
    private Control groupHolder = null!;
#pragma warning restore CA2213

    private bool display;
    private int tooltipNonTransparentDelay;
    private double displayTimer;
    private double hideTimer;

    /// <summary>
    ///   Flags whether MainToolTip should be shown temporarily (automatically hides once the timer reaches
    ///   the threshold).
    /// </summary>
    private bool currentIsTemporary;

    private Vector2 lastMousePosition;

    private ICustomToolTip? previousToolTip;

    /// <summary>
    ///   Used to know what the last hidden tooltip is (even if it was a while ago) to know when the same tooltip is
    ///   shown again, used to reduce flicker.
    /// </summary>
    private WeakReference<ICustomToolTip>? lastHiddenToolTip;

    private bool nodeReferencesResolved;

    private double currentAutoScrollingDelay = AUTO_SCROLLING_DELAY;
    private float currentAutoScrollingOffset;
    private bool isAutoScrollingMovingDown = true;
    private bool visibleLastFrame;

    private ToolTipManager()
    {
        if (Engine.IsEditorHint())
            return;

        instance = this;
    }

    public static ToolTipManager Instance => instance ?? throw new InstanceNotLoadedYetException();

    /// <summary>
    ///   The tooltip to be shown
    /// </summary>
    public ICustomToolTip? MainToolTip
    {
        get;
        set
        {
            if (field != value)
                ResetAutoScrolling();

            previousToolTip = field;
            field = value;
        }
    }

    /// <summary>
    ///   If true displays the current tooltip with a set delay of <see cref="ICustomToolTip.DisplayDelay"/>.
    ///   It's preferable to set this rather than directly from the tooltip
    /// </summary>
    public bool Display
    {
        get => display;
        set
        {
            display = value;

            if (previousToolTip != null)
                UpdateToolTipVisibility(previousToolTip, false);

            if (display)
            {
                if (MainToolTip == null)
                    throw new InvalidOperationException("Can't set display to true without main tooltip");

                // Set timer
                displayTimer = MainToolTip.DisplayDelay;
            }
        }
    }

    public override void _Ready()
    {
        if (tooltips.Count < 1)
            GD.PrintErr("No tooltips have been detected");

        ResolveNodeReferences();

        CreateOrganelleTooltips();

        // Make sure the tooltip parent control is visible
        groupHolder.Show();
    }

    public void ResolveNodeReferences()
    {
        if (nodeReferencesResolved)
            return;

        groupHolder = GetNode<Control>("GroupHolder");

        nodeReferencesResolved = true;
    }

    public override void _EnterTree()
    {
        base._EnterTree();

        // This node may not be added back to the scene after removing, so we don't guard against double initialization
        // here

        ResolveNodeReferences();

        Localization.Instance.OnTranslationsChanged += OnLanguageChanged;

        // The tooltip initialization logic needs to run in _EnterTree as the initial scene may want to already
        // register tooltips before _Ready methods are called
        FetchToolTips();
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        Localization.Instance.OnTranslationsChanged -= OnLanguageChanged;
    }

    public override void _Process(double delta)
    {
        if (MainToolTip == null)
            return;

        // Wait for duration of the delay and then show the tooltip
        if (displayTimer >= 0 && !MainToolTip.ToolTipNode.Visible)
        {
            displayTimer -= delta;

            // To avoid tooltip "jumping" to the correct position once it's visible
            UpdateCurrentTooltip(0);

            if (displayTimer < 0)
            {
                lastMousePosition = GetViewport().GetMousePosition();
                UpdateToolTipVisibility(MainToolTip, true);
            }
        }

        if (MainToolTip.ToolTipNode.Visible)
            UpdateCurrentTooltip(delta);
    }

    public override void _Input(InputEvent @event)
    {
        if (MainToolTip?.HideOnMouseAction == true)
        {
            // For mouse press, only trigger when it's button down, we don't want the tooltip to be hidden
            // the second the mouse is released
            // NOTE: Notice mouse motion needs extra check for zero vector relative value,
            // see: https://github.com/godotengine/godot/issues/20357
            if ((@event is InputEventMouseButton button && button.Pressed) ||
                (@event is InputEventMouseMotion motion && motion.Relative != Vector2.Zero))
            {
                // This is to avoid flickering when smashing mouse press multiple times
                // on the transient tooltip
                if (currentIsTemporary && !MainToolTip.ToolTipNode.Visible)
                    return;

                UpdateToolTipVisibility(MainToolTip, false);
                displayTimer = MainToolTip.DisplayDelay;

                if (currentIsTemporary)
                {
                    currentIsTemporary = false;
                    MainToolTip = null;
                }
            }
        }
    }

    /// <summary>
    ///   Shows a tooltip (popup) with a specified message for a given duration.
    /// </summary>
    public void ShowPopup(string message, float duration)
    {
        var popup = GetToolTip<DefaultToolTip>("popup");

        if (popup == null)
        {
            popup = ToolTipHelper.GetDefaultToolTip();
            popup.Name = "popup";
            AddToolTip(popup);
        }

        popup.Description = message;
        popup.HideOnMouseAction = true;
        popup.TransitionType = ToolTipTransitioning.Fade;
        popup.DisplayDelay = 0;

        MainToolTip = popup;
        Display = true;

        currentIsTemporary = true;
        hideTimer = duration;
    }

    /// <summary>
    ///   Adds tooltip into a collection. Creates a new group if group node with the given name doesn't exist
    /// </summary>
    public void AddToolTip(ICustomToolTip tooltip, string group = DEFAULT_GROUP_NAME)
    {
        tooltip.ToolTipNode.Visible = false;

        var groupNode = GetGroup(group, false) ?? AddGroup(group);

        tooltips[groupNode].Add(tooltip);
        groupNode.AddChild(tooltip.ToolTipNode);
    }

    /// <summary>
    ///   Removes a tooltip based on the name, if it is a default type tooltip it is returned to the cache
    /// </summary>
    /// <param name="name">Name of the tooltip</param>
    /// <param name="group">Group to look for in for the tooltip</param>
    public void RemoveToolTip(string name, string group = DEFAULT_GROUP_NAME)
    {
        var tooltip = GetToolTip(name, group);

        if (tooltip == null)
        {
            GD.PrintErr("Can't remove non-existent tooltip ", name, " in group ", group);
            return;
        }

        tooltip.ToolTipNode.Detach();

        if (tooltip is DefaultToolTip defaultToolTip)
        {
            ToolTipHelper.ReturnDefaultToolTip(defaultToolTip);
        }
        else
        {
            tooltip.ToolTipNode.QueueFree();
        }

        var retrievedGroup = GetGroup(group);
        if (retrievedGroup == null)
        {
            GD.PrintErr("Failed to retrieve group (", group, ") of an existing tooltip");
            return;
        }

        tooltips[retrievedGroup].Remove(tooltip);
    }

    /// <summary>
    ///   Deletes all tooltip from a group. Note that this automatically returns default tooltips to the cache.
    /// </summary>
    /// <param name="group">Name of the group node</param>
    /// <param name="deleteGroup">Removes the group node if true</param>
    public void ClearToolTips(string group, bool deleteGroup = false)
    {
        var groupNode = GetGroup(group, false);

        if (groupNode == null)
            return;

        var tooltipList = tooltips[groupNode];

        if (tooltipList.Count <= 0)
            return;

        var intermediateList = new List<ICustomToolTip>(tooltipList);

        foreach (var item in intermediateList)
        {
            // When the game is closing, the tooltip nodes might already be freed when something (like a chart) tries
            // to clear its tooltips from its Dispose method, so just stop tracking those tooltips
            if (!IsInstanceValid(item.ToolTipNode))
            {
                tooltipList.Remove(item);
                continue;
            }

            RemoveToolTip(item.ToolTipNode.Name, group);
        }

        if (deleteGroup)
        {
            if (IsInstanceValid(groupNode))
                groupNode.DetachAndQueueFree();

            tooltips.Remove(groupNode);
            groupsByName.Remove(group);
        }
    }

    /// <summary>
    ///   Returns tooltip with the given name and group.
    /// </summary>
    /// <param name="name">The name of the tooltip's node (not display name)</param>
    /// <param name="group">The name of the group the tooltip belongs to</param>
    public ICustomToolTip? GetToolTip(string name, string group = DEFAULT_GROUP_NAME)
    {
        var retrievedGroup = GetGroup(group);
        if (retrievedGroup == null)
        {
            GD.PrintErr("Failed to find tooltip group: ", group);
            return null;
        }

        var tooltip = tooltips[retrievedGroup].Find(t => t.ToolTipNode.Name == name);

        if (tooltip == null)
        {
            GD.PrintErr("Couldn't find tooltip with node name: " + name + " in group " + group);
            return null;
        }

        return tooltip;
    }

    /// <summary>
    ///   Tries to find a tooltip but doesn't consider it an error if one is not found. Useful when caching tooltips
    ///   and checking if one already exists is needed.
    /// </summary>
    /// <param name="name">The name of the tooltip's node (not display name)</param>
    /// <param name="group">The name of the group the tooltip belongs to</param>
    public ICustomToolTip? GetToolTipIfExists(string name, string group = DEFAULT_GROUP_NAME)
    {
        var retrievedGroup = GetGroup(group, false);
        if (retrievedGroup == null)
            return null;

        var tooltip = tooltips[retrievedGroup].Find(t => t.ToolTipNode.Name == name);

        return tooltip;
    }

    /// <summary>
    ///   Generic version of <see cref="GetToolTip"/> method.
    /// </summary>
    /// <typeparam name="T">Type of tooltip to retrieve</typeparam>
    public T? GetToolTip<T>(string name, string group = DEFAULT_GROUP_NAME)
        where T : ICustomToolTip
    {
        return (T?)GetToolTip(name, group);
    }

    /// <summary>
    ///   Generic version of <see cref="GetToolTipIfExists"/> method.
    /// </summary>
    /// <typeparam name="T">Type of tooltip to retrieve</typeparam>
    public T? GetToolTipIfExists<T>(string name, string group = DEFAULT_GROUP_NAME)
        where T : ICustomToolTip
    {
        return (T?)GetToolTipIfExists(name, group);
    }

    /// <summary>
    ///   Creates a new group node to contain tooltips
    /// </summary>
    public Control AddGroup(string name)
    {
        var groupNode = new Control();
        groupNode.Name = name;
        groupNode.MouseFilter = Control.MouseFilterEnum.Ignore;
        groupHolder.AddChild(groupNode);
        groupsByName.Add(name, groupNode);

        tooltips.Add(groupNode, new List<ICustomToolTip>());

        return groupNode;
    }

    public void OnLanguageChanged()
    {
        // Organelle tooltips
        foreach (var organelle in SimulationParameters.Instance.GetAllOrganelles())
        {
            var tooltip = GetToolTip(organelle.InternalName, "organelleSelection");

            if (tooltip == null)
                continue;

            if (tooltip is not SelectionMenuToolTip selectionMenuToolTip)
            {
                GD.PrintErr("Organelle selection menu tooltip has a wrong type");
                continue;
            }

            UpdateModifierInfoWithTranslations(organelle, selectionMenuToolTip);

            tooltip.DisplayName = organelle.Name;
        }
    }

    /// <summary>
    ///   Adjusts <see cref="MainToolTip"/>'s position and size.
    /// </summary>
    private void UpdateCurrentTooltip(double delta)
    {
        if (MainToolTip == null)
            return;

        Vector2 position;
        var offset = new Vector2(Constants.TOOLTIP_OFFSET, Constants.TOOLTIP_OFFSET);

        switch (MainToolTip.Positioning)
        {
            case ToolTipPositioning.LastMousePosition:
                position = lastMousePosition;
                break;
            case ToolTipPositioning.FollowMousePosition:
                position = GetViewport().GetMousePosition();
                break;
            case ToolTipPositioning.ControlBottomRightCorner:
            {
                var control = ToolTipHelper.GetControlAssociatedWithToolTip(MainToolTip);
                if (control != null)
                {
                    position = new Vector2(control.GlobalPosition.X + control.Size.X,
                        control.GlobalPosition.Y);
                    offset = new Vector2(0, control.Size.Y);
                }
                else
                {
                    position = new Vector2(0, 0);
                    GD.PrintErr("Failed to find control associated with main tooltip");
                }

                break;
            }

            default:
                throw new Exception("Invalid tooltip positioning type");
        }

        var screenRect = GetViewport().GetVisibleRect();
        var newPos = new Vector2(position.X + offset.X, position.Y + offset.Y);
        var tooltipSize = MainToolTip.ToolTipNode.Size;

        if (newPos.X + tooltipSize.X > screenRect.Size.X)
        {
            newPos.X -= tooltipSize.X + offset.X;

            if (newPos.X < screenRect.Position.X)
                newPos.X = position.X + offset.X;
        }

        if (newPos.Y + tooltipSize.Y > screenRect.Size.Y)
        {
            newPos.Y -= tooltipSize.Y + offset.Y;

            if (newPos.Y < screenRect.Position.Y)
                newPos.Y = position.Y + offset.Y;
        }

        UpdateAutoScrollingOffset(delta);

        // Clamp tooltip position so it doesn't go offscreen
        // TODO: Take into account viewport (window) resizing for the offsetting.
        MainToolTip.ToolTipNode.Position = new Vector2(
            Math.Clamp(newPos.X, 0, Math.Max(screenRect.Size.X - tooltipSize.X, 0)),
            Math.Clamp(newPos.Y, 0, Math.Max(screenRect.Size.Y - tooltipSize.Y, 0)) + currentAutoScrollingOffset);

        MainToolTip.ToolTipNode.Size = Vector2.Zero;

        // Handle initial transparency to avoid visual jumps in position after the initial display.
        // Being transparent but `Visible` allows the layout and position to settle before we make the tooltip
        // user-visible.
        if (tooltipNonTransparentDelay > 0 && delta > 0)
        {
            if (--tooltipNonTransparentDelay <= 0)
            {
                // The initial show made things transparent, so we are only responsible for making things visible again
                MainToolTip.ToolTipNode.Modulate = Colors.White;
            }

            return;
        }

        // Handle temporary tooltips/popup
        if (currentIsTemporary && hideTimer >= 0)
        {
            hideTimer -= delta;

            if (hideTimer < 0)
            {
                currentIsTemporary = false;
                UpdateToolTipVisibility(MainToolTip, false);
                MainToolTip = null;
            }
        }
    }

    private Control? GetGroup(string name, bool verbose = true)
    {
        if (!groupsByName.TryGetValue(name, out var group) && verbose)
            GD.PrintErr("Tooltip group with name '" + name + "' not found");

        return group;
    }

    /// <summary>
    ///   Gets all the existing groups and tooltips into the dictionary
    /// </summary>
    private void FetchToolTips()
    {
        foreach (var group in groupHolder.GetChildren().OfType<Control>())
        {
            var collectedTooltips = new List<ICustomToolTip>();

            foreach (var tooltip in group.GetChildren().OfType<ICustomToolTip>())
            {
                tooltip.ToolTipNode.Visible = false;
                collectedTooltips.Add(tooltip);
            }

            groupsByName.Add(group.Name, group);
            tooltips.Add(group, collectedTooltips);
        }
    }

    private void UpdateToolTipVisibility(ICustomToolTip tooltip, bool visible)
    {
        if (tooltip.ToolTipNode.Visible == visible)
            return;

        switch (tooltip.TransitionType)
        {
            case ToolTipTransitioning.Immediate:
            {
                // When becoming visible, tooltips will flicker for one frame, so we force them transparent.
                // This only applies on the initial display when the tooltip needs to lay out its content.
                // The tooltip processing later will make it then visible.
                if (visible)
                {
                    bool doTransparencyFix = true;

                    // If we just hid this tooltip, we don't need to re-layout it, so we don't need to use the
                    // invisible time
                    if (lastHiddenToolTip != null && lastHiddenToolTip.TryGetTarget(out var lastHidden))
                    {
                        if (lastHidden == tooltip)
                            doTransparencyFix = false;
                    }

                    if (doTransparencyFix)
                    {
                        tooltip.ToolTipNode.Modulate = Colors.Transparent;
                        tooltipNonTransparentDelay = TOOLTIP_INVISIBLE_FRAMES;
                    }
                }
                else
                {
                    lastHiddenToolTip = new WeakReference<ICustomToolTip>(tooltip);
                }

                tooltip.ToolTipNode.Visible = visible;
                break;
            }

            case ToolTipTransitioning.Fade:
            {
                // TODO: Fix fading when tooltip display delay is less than the tooltip fade speed, some kind of
                // flickering happens
                if (visible)
                {
                    GUICommon.Instance.ModulateFadeIn(tooltip.ToolTipNode, Constants.TOOLTIP_FADE_SPEED);
                }
                else
                {
                    GUICommon.Instance.ModulateFadeOut(tooltip.ToolTipNode, Constants.TOOLTIP_FADE_SPEED);
                }

                break;
            }

            default:
                throw new Exception("Invalid tooltip visibility transition type");
        }
    }

    private void HideAllToolTips()
    {
        foreach (var group in tooltips.Keys)
        {
            foreach (var tooltip in tooltips[group])
            {
                UpdateToolTipVisibility(tooltip, false);
            }
        }
    }

    private void CreateOrganelleTooltips()
    {
        var packedTooltip = GD.Load<PackedScene>("res://src/microbe_stage/editor/tooltips/SelectionMenuToolTip.tscn");

        foreach (var organelle in SimulationParameters.Instance.GetAllOrganelles())
        {
            var tooltip = packedTooltip.Instantiate<SelectionMenuToolTip>();

            tooltip.Name = organelle.InternalName;
            Instance.AddToolTip(tooltip, "organelleSelection");

            tooltip.Description = organelle.Description;
            tooltip.MutationPointCost = organelle.MPCost;
            tooltip.DisplayName = organelle.Name;
            tooltip.RequiresNucleus = organelle.RequiresNucleus;
            tooltip.ThriveopediaPageName = organelle.InternalName;
            tooltip.ProcessesDescription = organelle.ProcessesDescription ?? string.Empty;

            FillOrganelleToolTipModifierInfo(organelle, tooltip);
        }
    }

    private void FillOrganelleToolTipModifierInfo(OrganelleDefinition organelle, SelectionMenuToolTip tooltip)
    {
        // The order of these is important to have the most important info towards the top of the tooltip
        if (organelle.Components.Movement != null)
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/SpeedIcon.png", "thrustForce");
        }

        if (organelle.Components.Cilia != null)
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/RotationIcon.png", "rotationForce");
        }

        if (organelle.Components.Actomyosin != null)
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/SpeedIcon.png", "colonyBaseSpeed");

            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/RotationIcon.png", "colonyBaseRotation");
        }

        if (organelle.FeatureTags.Contains(OrganelleFeatureTag.Axon))
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/SpeedIcon.png", "colonyOrganelleSpeed");

            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/RotationIcon.png", "colonyOrganelleRotation");
        }

        if (organelle.Components.Lysosome != null)
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/DigestionSpeedIcon.png", "digestionSpeed");

            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/DigestionIcon.png", "digestionEfficiency");
        }

        if (organelle.Components.Storage != null)
        {
            // Modifier info is filled into later (so this uses blank values)
            // This is done just on startup, so it isn't super important, but this allocates a bunch of StringNames
            // for the modifier info sections for each organelle unnecessarily (when the StringNames could be reused)
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/StorageIcon.png", "storage");
        }

        if (organelle.ToleranceModifierTemperatureRange != 0)
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/Temperature.svg", "temperatureTolerance");
        }

        if (organelle.ToleranceModifierPressureTolerance != 0)
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/Pressure.svg", "pressureTolerance");
        }

        if (organelle.ToleranceModifierOxygen != 0)
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/Oxygen.svg", "oxygenResistance");
        }

        if (organelle.ToleranceModifierUV != 0)
        {
            tooltip.AddModifierInfo(string.Empty, string.Empty, 0,
                "res://assets/textures/gui/bevel/Sunlight.svg", "uvResistance");
        }

        tooltip.AddOrganelleCostInfo("AMMONIA_COST",
            "+" + organelle.InitialComposition.GetValueOrDefault(Compound.Ammonia, 0), 0,
            "res://assets/textures/gui/bevel/Ammonia.svg", "ammoniaCost");

        tooltip.AddOrganelleCostInfo("PHOSPHATES_COST",
            "+" + organelle.InitialComposition.GetValueOrDefault(Compound.Phosphates, 0), 0,
            "res://assets/textures/gui/bevel/Phosphates.svg", "phosphateCost");

        UpdateModifierInfoWithTranslations(organelle, tooltip);
    }

    private void UpdateModifierInfoWithTranslations(OrganelleDefinition organelle,
        SelectionMenuToolTip selectionMenuTooltip)
    {
        // TODO WARNING: This method does not change previously red (due to being negative) values to white if they
        // are now positive. If organelle values dynamically change for any reason, this will have to be changed.
        var modifierInfo = selectionMenuTooltip.GetModifierInfo("storage");

        if (modifierInfo != null)
        {
            // The translations here are kept by KeepModifierInfoTranslations
            modifierInfo.DisplayName = "STORAGE";
            modifierInfo.ModifierValue =
                "+" + organelle.Components.Storage!.Capacity.ToString(CultureInfo.CurrentCulture);
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("digestionSpeed");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "DIGESTION_SPEED";
            modifierInfo.ModifierValue = "+" + (Constants.ENGULF_COMPOUND_ABSORBING_PER_SECOND *
                Constants.ENZYME_DIGESTION_SPEED_UP_FRACTION).ToString("F2", CultureInfo.CurrentCulture);
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("digestionEfficiency");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "DIGESTION_EFFICIENCY";
            modifierInfo.ModifierValue = "+" + Localization
                .Translate("PERCENTAGE_VALUE").FormatSafe((Constants.ENGULF_BASE_COMPOUND_ABSORPTION_YIELD * 100 *
                    Constants.ENZYME_DIGESTION_EFFICIENCY_BUFF_FRACTION).ToString("F1", CultureInfo.CurrentCulture));
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("thrustForce");

        if (modifierInfo != null)
        {
            var movementComponent = organelle.Components.Movement
                ?? throw new InvalidOperationException("Movement component is null for organelle with thrust tooltip");

            modifierInfo.DisplayName = "THRUST_FORCE";
            modifierInfo.ModifierValue = "+" + MathF.Round(Constants.FLAGELLA_BASE_FORCE * movementComponent.Momentum
                / Constants.FLAGELLA_FORCE_DISPLAY_DIVISOR);
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("rotationForce");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "ROTATION_FORCE";
            modifierInfo.ModifierValue = "+" + Constants.CILIA_ROTATION_FORCE_DISPLAY;
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("colonyBaseSpeed");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "COLONY_BASE_SPEED_INCREASE";
            modifierInfo.ModifierValue = "+" + Localization.Translate("PERCENTAGE_VALUE")
                .FormatSafe(Math.Round(Constants.ACTOMYOSIN_MOVEMENT_BUFF_PER * 100, 1));
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("colonyBaseRotation");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "COLONY_BASE_ROTATION_INCREASE";
            modifierInfo.ModifierValue = "+" + Localization.Translate("PERCENTAGE_VALUE")
                .FormatSafe(Math.Round(Constants.ACTOMYOSIN_ROTATION_BUFF_PER * 100, 1));
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("colonyOrganelleSpeed");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "COLONY_ORGANELLE_SPEED_INCREASE";
            modifierInfo.ModifierValue = "+" + Localization.Translate("PERCENTAGE_VALUE")
                .FormatSafe(Math.Round(Constants.AXON_MOVEMENT_BUFF_PER * 100, 1));
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("colonyOrganelleRotation");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "COLONY_ORGANELLE_ROTATION_INCREASE";
            modifierInfo.ModifierValue = "+" + Localization.Translate("PERCENTAGE_VALUE")
                .FormatSafe(Math.Round(Constants.AXON_ROTATION_BUFF_PER * 100, 1));
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("temperatureTolerance");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "TEMPERATURE_TOLERANCE_RANGE";
            var value = MathF.Round(organelle.ToleranceModifierTemperatureRange, 1);

            if (value < 0)
                modifierInfo.AdjustValueColor(value);

            modifierInfo.ModifierValue = Localization.Translate("VALUE_WITH_UNIT").FormatSafe(
                StringUtils.FormatPositiveWithLeadingPlus(value),
                SimulationParameters.Instance.GetCompoundDefinition(Compound.Temperature).Unit);
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("pressureTolerance");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "PRESSURE_TOLERANCE";
            var value = MathF.Round(organelle.ToleranceModifierPressureTolerance / 1000, 1);

            if (value < 0)
                modifierInfo.AdjustValueColor(value);

            modifierInfo.ModifierValue = Localization.Translate("VALUE_WITH_UNIT").FormatSafe(
                StringUtils.FormatPositiveWithLeadingPlus(value), "kPa");
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("oxygenResistance");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "OXYGEN_RESISTANCE";
            var value = MathF.Round(organelle.ToleranceModifierOxygen * 100, 1);

            if (value < 0)
                modifierInfo.AdjustValueColor(value);

            modifierInfo.ModifierValue = Localization.Translate("PERCENTAGE_VALUE")
                .FormatSafe(StringUtils.FormatPositiveWithLeadingPlus(value));
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("uvResistance");

        if (modifierInfo != null)
        {
            modifierInfo.DisplayName = "UV_PROTECTION";
            var value = MathF.Round(organelle.ToleranceModifierUV * 100, 1);

            if (value < 0)
                modifierInfo.AdjustValueColor(value);

            modifierInfo.ModifierValue = Localization.Translate("PERCENTAGE_VALUE")
                .FormatSafe(StringUtils.FormatPositiveWithLeadingPlus(value));
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("ammoniaCost");

        if (modifierInfo != null)
        {
            var amount = organelle.InitialComposition[Compound.Ammonia];
            modifierInfo.DisplayName = "AMMONIA";
            modifierInfo.ModifierValue = amount.ToString(CultureInfo.CurrentCulture);
            modifierInfo.Visible = amount != 0;
        }

        modifierInfo = selectionMenuTooltip.GetModifierInfo("phosphateCost");

        if (modifierInfo != null)
        {
            var amount = organelle.InitialComposition[Compound.Phosphates];
            modifierInfo.DisplayName = "PHOSPHATE";
            modifierInfo.ModifierValue = amount.ToString(CultureInfo.CurrentCulture);
            modifierInfo.Visible = amount != 0;
        }
    }

    private void KeepModifierInfoTranslations()
    {
        Localization.Translate("STORAGE");
        Localization.Translate("DIGESTION_SPEED");
        Localization.Translate("DIGESTION_EFFICIENCY");
        Localization.Translate("THRUST_FORCE");
        Localization.Translate("ROTATION_FORCE");
        Localization.Translate("PRESSURE_TOLERANCE");
        Localization.Translate("TEMPERATURE_TOLERANCE_RANGE");
        Localization.Translate("COLONY_BASE_SPEED_INCREASE");
        Localization.Translate("COLONY_BASE_ROTATION_INCREASE");
        Localization.Translate("COLONY_ORGANELLE_SPEED_INCREASE");
        Localization.Translate("COLONY_ORGANELLE_ROTATION_INCREASE");
    }

    private void UpdateAutoScrollingOffset(double delta)
    {
        if (MainToolTip == null)
            throw new InvalidOperationException("This is only valid when there is an active tooltip");

        if (currentAutoScrollingDelay <= 0.0)
        {
            var scrollHeightThreshold = groupHolder.GetViewportRect().Size.Y;

            float excessHeight = MainToolTip.ToolTipNode.GetMinimumSize().Y - scrollHeightThreshold;

            if (excessHeight <= 0.0f)
            {
                currentAutoScrollingOffset = 0.0f;
                return;
            }

            if (isAutoScrollingMovingDown)
            {
                // To move the content down, the tooltip has to go up
                currentAutoScrollingOffset -= (float)delta * AUTO_SCROLLING_SPEED;

                if (currentAutoScrollingOffset < -excessHeight)
                {
                    currentAutoScrollingOffset = -excessHeight;
                    currentAutoScrollingDelay = AUTO_SCROLLING_DELAY;
                    isAutoScrollingMovingDown = false;
                }
            }
            else
            {
                currentAutoScrollingOffset += (float)delta * AUTO_SCROLLING_SPEED;

                if (currentAutoScrollingOffset > 0.0f)
                {
                    ResetAutoScrolling();
                }
            }
        }
        else
        {
            currentAutoScrollingDelay -= delta;
        }
    }

    private void ResetAutoScrolling()
    {
        currentAutoScrollingOffset = 0.0f;
        currentAutoScrollingDelay = AUTO_SCROLLING_DELAY;
        isAutoScrollingMovingDown = true;
    }
}
