using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SharedBase.Archive;
using Systems;

/// <summary>
///   Body plan editor component for making body plans from hexes (that represent cells)
/// </summary>
public partial class CellBodyPlanEditorComponent :
    HexEditorComponentBase<MulticellularEditor, CombinedEditorAction, EditorAction, HexWithData<CellTemplate>,
        MulticellularSpecies>, IArchiveUpdatable
{
    public const ushort SERIALIZATION_VERSION = 13;

    private static Vector3 microbeModelOffset = new(0, -0.1f, 0);

    private readonly EditorAutoEvoPrediction autoEvoPrediction;

    private readonly Dictionary<string, CellTypeSelection> cellTypeSelectionButtons = new();

    private readonly IndividualHexLayout<CellTemplate> tempFreshlyUpdatedCells = [];

    /// <summary>
    ///   Limits for processes that use compounds the organism makes itself, for the organism balance display
    /// </summary>
    private readonly EditorSupplyLimits supplyLimits = new();

    /// <summary>
    ///   Separate limits for cell type tooltips as those use the base patch conditions
    /// </summary>
    private readonly EditorSupplyLimits cellTypeSupplyLimits = new();

    /// <summary>
    ///   Limits for a cell type tooltip when the type is not in the body plan
    /// </summary>
    private readonly EditorSupplyLimits unplacedCellTypeSupplyLimits = new();

    private readonly Dictionary<CellType, int> supplyLimitGroups = new();
    private readonly Dictionary<CellType, int> cellTypeSupplyLimitGroups = new();

    private readonly List<Hex> hexTemporaryMemory = [];
    private readonly List<Hex> hexTemporaryMemory2 = [];
    private readonly HashSet<Hex> hexTemporaryMemory3 = [];
    private readonly List<Hex> islandResults = [];
    private readonly HashSet<Hex> islandsWorkMemory1 = [];
    private readonly List<Hex> islandsWorkMemory2 = [];
    private readonly Queue<Hex> islandsWorkMemory3 = new();

    private readonly List<EditorUserOverride> ignoredEditorWarnings = [];

    private readonly Dictionary<Compound, float> processSpeedWorkMemory = new();

    private readonly Dictionary<CellType, int> cellTypesCount = new();

    /// <summary>
    ///   Stores cells that end up being disconnected from the colony because of growth order
    /// </summary>
    private readonly HashSet<Hex> wrongGrowthOrderCells = [];

    private readonly Dictionary<Compound, List<Compound>> tempCompoundSources = new();

    private readonly HashSet<Compound> compoundsThatDependOnDay = [];

#pragma warning disable CA2213

    // Selection menu tab selector buttons
    [Export]
    private Button structureTabButton = null!;

    [Export]
    private Button reproductionTabButton = null!;

    [Export]
    private Button behaviourTabButton = null!;

    [Export]
    private Button growthOrderTabButton = null!;

    [Export]
    private Button tolerancesTabButton = null!;

    [Export]
    private Button layoutTabButton = null!;

    [Export]
    private PanelContainer structureTab = null!;

    [Export]
    private PanelContainer reproductionTab = null!;

    [Export]
    private BehaviourEditorSubComponent behaviourEditor = null!;

    [Export]
    private PanelContainer growthOrderTab = null!;

    [Export]
    private GrowthOrderPicker growthOrderGUI = null!;

    [Export]
    private CheckBox showGrowthOrderCoordinates = null!;

    [Export]
    private TolerancesEditorSubComponent tolerancesEditor = null!;

    [Export]
    private PanelContainer toleranceTab = null!;

    [Export]
    private ToleranceWarningsPanel toleranceWarningsPanel = null!;

    [Export]
    private PanelContainer layoutTab = null!;

    [Export]
    private Button automaticLayoutButton = null!;

    [Export]
    private Button reapplyAutomaticLayoutButton = null!;

    [Export]
    private Label layoutExplanationLabel = null!;

    [Export]
    private Label layoutShiftNoteLabel = null!;

    [Export]
    private Control layoutCalculationSpinner = null!;

    [Export]
    private Label layoutErrorLabel = null!;

    [Export]
    private CollapsibleList cellTypeSelectionList = null!;

    [Export]
    private Button modifyTypeButton = null!;

    [Export]
    private Button deleteTypeButton = null!;

    [Export]
    private Button duplicateTypeButton = null!;

    [Export]
    private Button endosymbiosisButton = null!;

    [Export]
    private EndosymbiosisPopup endosymbiosisPopup = null!;

    [Export]
    private CustomConfirmationDialog pendingEndosymbiosisPopup = null!;

    [Export]
    private CustomConfirmationDialog generalDataErrorPopup = null!;

    [Export]
    private CustomWindow cannotDeleteInUseTypeDialog = null!;

    [Export]
    private UnusedCellTypePopup unusedCellTypePopup = null!;

    [Export]
    private CustomWindow duplicateCellTypeDialog = null!;

    [Export]
    private LineEdit duplicateCellTypeName = null!;

    private PackedScene cellTypeSelectionButtonScene = null!;

    private PackedScene cellTypeTooltipButtonScene = null!;

    private ButtonGroup cellTypeButtonGroup = new();

    [Export]
    private CellPopupMenu cellPopupMenu = null!;

    private PackedScene billboardScene = null!;

    [Export]
    private OrganismStatisticsPanel organismStatisticsPanel = null!;

    [Export]
    private EditorAutoEvoPredictionPanel autoEvoPredictionPanel = null!;

    [Export]
    private ScrollContainer rightPanelScrollContainer = null!;

    [Export]
    private CustomConfirmationDialog negativeAtpPopup = null!;

    [Export]
    private CustomConfirmationDialog wrongGrowthOrderPopup = null!;

    [Export]
    private SpecialCellTypeUnsetPopup specialCellTypeUnsetPopup = null!;

    [Export]
    private OptionButton reproductionMethodDropdown = null!;

    [Export]
    private CellTypeMakerButton sporeCellTypeMakerButton = null!;

    [Export]
    private CellTypeMakerButton gameteACellTypeMakerButton = null!;

    [Export]
    private CellTypeMakerButton gameteBCellTypeMakerButton = null!;

    [Export]
    private CellTypePickerPopup cellTypePickerPopup = null!;

    [Export]
    private Slider massBuddingCellCountSlider = null!;

    [Export]
    private Label massBuddingCellCountLabel = null!;

    [Export]
    private Label massBuddingMinSizeLabel = null!;

    [Export]
    private Control buddingReproductionSection = null!;

    [Export]
    private Control sporeReproductionSection = null!;

    [Export]
    private Control sexualReproductionSection = null!;

    [Export]
    private Button sexualAnisogamyUpgradeButton = null!;

    [Export]
    private Label sexualBenefitsExplanationLabel = null!;

    [Export]
    private Label sexualBenefitsActiveLabel = null!;

    [Export]
    private Container anisogamySettingsContainer = null!;

    [Export]
    private Button playerGameteSelectionA = null!;

    [Export]
    private Label gameteSelectionALabel = null!;

    [Export]
    private Button playerGameteSelectionB = null!;

    [Export]
    private Control massBuddingReproductionSection = null!;

    [Export]
    private Button macroscopicConditionsViewButton = null!;

    [Export]
    private CustomConfirmationDialog macroscopicConditionsView = null!;

    [Export]
    private CellLayoutBorderDisplay cellLayoutBorderDisplay = null!;

    [Export]
    private CellLayoutBorderDisplay hoveringCellBorderDisplay = null!;

    private Material cavityMaterial = null!;
    private Material invalidCavityMaterial = null!;
#pragma warning restore CA2213

    private string newName = "unset";

    private IndividualHexLayout<CellTemplate> editedMicrobeCells = null!;

    private Dictionary<OrganelleDefinition, int> tempMemory3 = new();

    /// <summary>
    ///   Energy warning state of each placed cell (by position) based on the last energy balance calculation
    /// </summary>
    private Dictionary<Hex, CellBillboard.WarningFlashMode> cellEnergyWarnings = new();

    private EnergyBalanceInfoSimple singleCellEnergyBalance = new();

    /// <summary>
    ///   True, when visuals of already placed things need to be updated
    /// </summary>
    private bool cellDataDirty = true;

    private bool refreshTolerancesWarnings = true;

    private SelectionMenuTab selectedSelectionMenuTab = SelectionMenuTab.Structure;

    // CameraHeight stores the zoom for the current view. This stores the zoom for the other view.
    private float inactiveViewCameraHeight = Constants.EDITOR_DEFAULT_CAMERA_HEIGHT;

    private bool forceUpdateCellGraphics;

    private bool hasNegativeATPCells;

    private bool showGrowthOrderNumbers;

    private CellType? sporeCellType;

    private CellType? gameteACellType;
    private CellType? gameteBCellType;

    private EnergyBalanceInfoFull? energyBalanceInfo;

    private StorageValueBreakdown? storageValueBreakdown;

    public CellBodyPlanEditorComponent()
    {
        autoEvoPrediction = new EditorAutoEvoPrediction(_ => CreateAutoEvoPrediction(),
            species => new EditorAutoEvoRun(Editor.CurrentGame.GameWorld,
                Editor.CurrentGame.GameWorld.AutoEvoGlobalCache, Editor.EditedSpecies, species, Editor.TargetPatch),
            () => Editor.EditedSpecies, () => autoEvoPredictionPanel.ShowWaiting(), OnAutoEvoPredictionComplete);
    }

    [Signal]
    public delegate void OnCellTypeToEditSelectedEventHandler(string name, bool switchTab);

    public enum SelectionMenuTab
    {
        Structure,
        Reproduction,
        Behaviour,
        GrowthOrder,
        Tolerance,
        Layout,
    }

    public override bool HasIslands =>
        editedMicrobeCells.GetIslandHexes(islandResults, islandsWorkMemory1, islandsWorkMemory2,
            islandsWorkMemory3) > 0;

    public override bool ShowFinishButtonWarning
    {
        get
        {
            if (base.ShowFinishButtonWarning)
                return true;

            if (IsNegativeAtpProduction())
                return true;

            if (HasIslands)
                return true;

            if (wrongGrowthOrderCells.Count > 0)
                return true;

            if (FirstCellIsCavity() || CellBodyPlanInternalCalculations.HasUnsupportedCavities(editedMicrobeCells))
                return true;

            if (ReproductionMethod == MulticellularReproductionMethod.Sporulation && SporeCellType == null)
                return true;

            if (ReproductionMethod is MulticellularReproductionMethod.SexualAnisogamy
                or MulticellularReproductionMethod.SexualIsogamy)
            {
                if (GameteACellType == null)
                {
                    return true;
                }

                if (GameteBCellType == null && ReproductionMethod == MulticellularReproductionMethod.SexualAnisogamy)
                {
                    return true;
                }
            }

            if (ReproductionMethod == MulticellularReproductionMethod.MassBudding &&
                (DesiredMassBuddingCellCount < Constants.MASS_BUDDING_MINIMUM_BUD_SIZE ||
                    editedMicrobeCells.Count < Constants.MASS_BUDDING_MINIMUM_BUD_SIZE))
            {
                return true;
            }

            if (HasFinishedPendingEndosymbiosis)
                return true;

            if (UsesManualPlayerLayout && manualLayoutHasErrors)
                return true;

            return false;
        }
    }

    /// <summary>
    ///   When not null, this is used to retrieve updated visuals during editing a species rather than reading the
    ///   outdated data from the species object.
    /// </summary>
    public CellTypeEditsHolder? CellTypeVisualsOverride { get; set; }

    /// <summary>
    ///   True when there are pending endosymbiosis actions. Only works after the editor is fully initialized.
    /// </summary>
    public bool HasFinishedPendingEndosymbiosis =>
        Editor.EditorReady && Editor.EditedBaseSpecies.Endosymbiosis.HasCompleteEndosymbiosis();

    public override ushort CurrentArchiveVersion => SERIALIZATION_VERSION;

    public override ArchiveObjectType ArchiveObjectType =>
        (ArchiveObjectType)ThriveArchiveObjectType.CellBodyPlanEditorComponent;

    public bool CanBeSpecialReference => true;

    /// <summary>
    ///   When enabled numbers are shown above the organelles to indicate their growth order
    /// </summary>
    public bool ShowGrowthOrder
    {
        get => showGrowthOrderNumbers;
        set
        {
            showGrowthOrderNumbers = value;

            UpdateGrowthOrderUI();
        }
    }

    public MulticellularReproductionMethod ReproductionMethod { get; private set; }

    public CellType? SporeCellType
    {
        get => sporeCellType;
        set
        {
            if (ReferenceEquals(sporeCellType, value))
                return;

            sporeCellType = value;

            UpdateSpecialCellTypeDisplays();
        }
    }

    public GameteType SelectedGameteTypeForPlayer { get; private set; } = GameteType.A;

    public CellType? GameteACellType
    {
        get => gameteACellType;
        set
        {
            if (ReferenceEquals(gameteACellType, value))
                return;

            gameteACellType = value;

            UpdateSpecialCellTypeDisplays();
        }
    }

    public CellType? GameteBCellType
    {
        get => gameteBCellType;
        set
        {
            if (ReferenceEquals(gameteBCellType, value))
                return;

            gameteBCellType = value;

            UpdateSpecialCellTypeDisplays();
        }
    }

    /// <summary>
    ///   This variable should be clamped before use. It's intentional that it can exceed the number of cells, to make
    ///   it easier to e.g. undo cell removal action.
    /// </summary>
    public int DesiredMassBuddingCellCount { get; private set; } = Constants.MASS_BUDDING_MINIMUM_BUD_SIZE;

    public bool UsesManualPlayerLayout { get; private set; }

    protected override bool ShowFloatingLabels => ShowGrowthOrder;

    protected override bool ForceHideHover => false;

    /// <summary>
    ///   Size cost multiplier for the edited species
    /// </summary>
    private float SizeCostMultiplier =>
        Editor.EditedBaseSpecies.GetSizeCostMultiplier(Editor.CurrentGame.GameWorld.WorldSettings);

    public override void _Ready()
    {
        base._Ready();

        growthOrderGUI.ShowCoordinates = showGrowthOrderCoordinates.ButtonPressed;

        cellTypeSelectionButtonScene =
            GD.Load<PackedScene>("res://src/multicellular_stage/editor/CellTypeSelection.tscn");

        cellTypeTooltipButtonScene = GD.Load<PackedScene>("res://src/multicellular_stage/editor/CellTypeTooltip.tscn");

        billboardScene = GD.Load<PackedScene>("res://src/multicellular_stage/CellBillboard.tscn");

        RegisterTooltips();
    }

    public override void Init(MulticellularEditor owningEditor, bool fresh)
    {
        base.Init(owningEditor, fresh);
        autoEvoPredictionPanel.ConfigureHost(finishOrNextButton,
            () => (Editor.CurrentPatch, Editor.CurrentGame.GameWorld.WorldSettings));
        autoEvoPredictionPanel.ShowWaiting();

        behaviourEditor.Init(owningEditor, fresh);
        tolerancesEditor.Init(owningEditor, fresh);

        var newLayout = new IndividualHexLayout<CellTemplate>(OnCellAdded, OnCellRemoved);

        if (fresh)
        {
            editedMicrobeCells = newLayout;
        }
        else
        {
            // We assume that the loaded save layout did not have anything weird set for the callbacks as we
            // do this rather than use SaveApplyHelpers
            var workMemory1 = new List<Hex>();
            var workMemory2 = new List<Hex>();

            foreach (var editedCellTemplate in editedMicrobeCells.AsModifiable())
            {
                newLayout.AddFast(editedCellTemplate, workMemory1, workMemory2);
            }

            editedMicrobeCells = newLayout;

            // These mappings use runtime object identities and therefore aren't serialized. Restore them before any
            // loaded manual layout is displayed or synchronized with the compact editor layout.
            if (UsesManualPlayerLayout && manualFullLayout.Count > 0)
                RestoreManualLayoutMappings();

            UpdateGUIAfterLoadingSpecies(Editor.EditedSpecies);
            UpdateArrow(false);

            UpdateCellTypeSelections();

            newName = Editor.EditedSpecies.FormattedName;

            tolerancesEditor.OnEditorSpeciesSetup(Editor.EditedBaseSpecies);

            UpdateAnisogamyStateAndCost();
        }

        // Applying the saved selection can enter the full layout preview. Defer this until Init has assigned the
        // owning editor and restored the layout data, as the preview needs to create editor-owned hex nodes.
        ApplySelectionMenuTab();

        float sexualBonus = MathF.Round(100 * (1 - Constants.SEXUAL_REPRODUCTION_MP_COST_FACTOR), 1);

        if (Editor.UsedSexualReproduction)
        {
            sexualBenefitsExplanationLabel.Visible = false;
            sexualBenefitsActiveLabel.Visible = true;

            sexualBenefitsActiveLabel.Text =
                Localization.Translate("SEXUAL_REPRODUCTION_BENEFITS_EXPLANATION_ACTIVE").FormatSafe(sexualBonus);
        }
        else
        {
            sexualBenefitsExplanationLabel.Visible = true;
            sexualBenefitsActiveLabel.Visible = false;

            sexualBenefitsExplanationLabel.Text =
                Localization.Translate("SEXUAL_REPRODUCTION_BENEFITS_EXPLANATION").FormatSafe(sexualBonus);
        }

        organismStatisticsPanel.UpdateLightSelectionPanelVisibility(
            Editor.CurrentGame.GameWorld.WorldSettings.DayNightCycleEnabled && Editor.CurrentPatch.HasDayAndNight);

        var buddingBalanceInfoText = Localization.Translate("MASS_BUDDING_MINIMUM_SIZE_EXPLANATION")
            .FormatSafe(Constants.MASS_BUDDING_MINIMUM_BUD_SIZE);
        massBuddingMinSizeLabel.Text = buddingBalanceInfoText;

        UpdateCancelButtonVisibility();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (pendingLayoutCalculation is { IsCompleted: true } calculation)
        {
            pendingLayoutCalculation = null;
            layoutCalculationSpinner.Hide();

            if (calculation.IsFaulted)
            {
                GD.PrintErr("Failed to calculate the full cell layout: ", calculation.Exception);
            }
            else if (!LayoutCalculationSourcesAreValid(calculation.Result))
            {
                layoutCalculationRequested = true;
            }
            else if (!layoutCalculationRequested)
            {
                SetFullLayoutPreview(calculation.Result.Wrapped);
                RebuildFullLayoutGrowthOrderSources(fullLayoutPreview, calculation.Result);
                if (UsesManualPlayerLayout)
                {
                    if (manualFullLayout.Count == 0)
                    {
                        CopyLayout(fullLayoutPreview, manualFullLayout);
                    }
                    else
                    {
                        RebuildManualLayoutGrowthOrderSources();
                    }
                }

                if (layoutPreviewActive)
                {
                    UpdateFullLayoutVisuals();
                    UpdateGrowthOrderNumbers();
                }
            }

            if (layoutCalculationRequested)
                StartLayoutCalculation();
        }

        if (!Visible)
            return;

        var debugOverlay = DebugOverlays.Instance;

        if (debugOverlay.PerformanceMetricsVisible)
        {
            var roughCount = Editor.RootOfDynamicallySpawned.GetChildCount();
            debugOverlay.ReportEntities(roughCount);
        }

        if (cellDataDirty)
        {
            OnCellsChanged();
            cellDataDirty = false;
        }

        autoEvoPrediction.Process(delta, Editor.EditorReady, false);

        if (refreshTolerancesWarnings)
        {
            refreshTolerancesWarnings = false;

            // These are all also affected by the environmental tolerances
            CalculateEnergyAndCompoundBalance(GetCurrentCellsWithLatestTypes());
            UpdateCellTypesSecondaryInfo();

            // Health is also affected
            UpdateStats();

            CalculateAndDisplayToleranceWarnings();
        }

        // Show the cell that is about to be placed
        if (Editor.ShowHover && !layoutPreviewActive)
        {
            GetMouseHex(out int q, out int r);

            var effectiveSymmetry = Symmetry;

            CellType? cellType = null;

            if (MovingPlacedHex == null && activeActionName != null)
            {
                cellType = CellTypeFromName(activeActionName);

                var position = new Hex(q, r);

                // Can place stuff at all?
                isPlacementProbablyValid =
                    IsValidPlacement(new HexWithData<CellTemplate>(
                        new CellTemplate(cellType, position, placementRotation), position, placementRotation));
            }
            else if (MovingPlacedHex != null)
            {
                isPlacementProbablyValid = IsMoveTargetValid(new Hex(q, r), placementRotation, MovingPlacedHex);

                if (MovingPlacedHex.Data != null)
                {
                    cellType = MovingPlacedHex.Data.ModifiableCellType;
                }
                else
                {
                    GD.PrintErr("Moving placed hex has no cell data");
                }

                if (!Settings.Instance.MoveOrganellesWithSymmetry)
                    effectiveSymmetry = HexEditorSymmetry.None;
            }

            if (cellType != null)
            {
                HashSet<(Hex Hex, int Orientation)> hoveredHexes = [];

                /*if (!componentBottomLeftButtons.SymmetryEnabled)
                    effectiveSymmetry = HexEditorSymmetry.None;*/

                RunWithSymmetry(q, r,
                    (finalQ, finalR, rotation, main) =>
                    {
                        RenderHighlightedCell(finalQ, finalR, rotation, cellType, main);

                        var finalHex = new Hex(finalQ, finalR);

                        // Only add unique positions so that duplicate actions are not attempted
                        bool exists = false;
                        foreach (var existingHex in hoveredHexes)
                        {
                            if (existingHex.Hex == finalHex)
                            {
                                exists = true;
                                break;
                            }
                        }

                        if (exists)
                            return;

                        hoveredHexes.Add((finalHex, rotation));
                    },
                    effectiveSymmetry);

                MouseHoverPositions = hoveredHexes.ToList();
            }
        }
        else if (Editor.ShowHover && layoutPreviewActive && UsesManualPlayerLayout && MovingPlacedHex != null)
        {
            RenderFullLayoutMoveHover();
        }
        else if (layoutPreviewActive && UsesManualPlayerLayout)
        {
            DisplayManualLayoutAdjacencyErrors();

            if (MovingPlacedHex != null && !Editor.ShowHover)
            {
                hoveringCellBorderDisplay.HideBorders();
                hoveringCellBorderDisplay.ClearCellTypeCache();
            }
        }
        else if (forceUpdateCellGraphics)
        {
            // Make sure all cell graphics holders are updated
            foreach (var hoverModel in HoverModels)
            {
                if (hoverModel.InstancedNode is CellBillboard billboard)
                    billboard.NotifyCellTypeMayHaveChanged();
            }
        }

        forceUpdateCellGraphics = false;
    }

    public override void WritePropertiesToArchive(ISArchiveWriter writer)
    {
        writer.Write(SERIALIZATION_VERSION_HEX);
        base.WritePropertiesToArchive(writer);

        writer.WriteObjectProperties(behaviourEditor);
        writer.Write(newName);
        writer.WriteObject(editedMicrobeCells);
        writer.Write((int)selectedSelectionMenuTab);
        writer.WriteObjectProperties(growthOrderGUI);

        writer.WriteObjectProperties(tolerancesEditor);

        writer.Write((int)ReproductionMethod);
        writer.WriteObjectOrNull(SporeCellType);
        writer.Write(DesiredMassBuddingCellCount);
        writer.WriteObjectOrNull(GameteACellType);
        writer.WriteObjectOrNull(GameteBCellType);
        writer.Write((int)SelectedGameteTypeForPlayer);
        writer.Write(UsesManualPlayerLayout);
        writer.WriteObjectOrNull(UsesManualPlayerLayout ? manualFullLayout : null);

        List<CellTemplate>? manualLayoutSourcesToSave = null;
        if (UsesManualPlayerLayout)
        {
            manualLayoutSourcesToSave = new List<CellTemplate>(manualFullLayout.Count);
            foreach (var manualCell in manualFullLayout)
            {
                if (!manualLayoutSources.TryGetValue(manualCell, out var source))
                {
                    manualLayoutSourcesToSave = null;
                    break;
                }

                manualLayoutSourcesToSave.Add((CellTemplate)source.Data!.Clone());
            }
        }

        writer.WriteObjectOrNull(manualLayoutSourcesToSave);
        writer.Write(inactiveViewCameraHeight);
    }

    public override void ReadPropertiesFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION);

        base.ReadPropertiesFromArchive(reader, reader.ReadUInt16());

        reader.ReadObjectProperties(behaviourEditor);

        newName = reader.ReadString() ?? throw new NullArchiveObjectException();
        editedMicrobeCells = reader.ReadObject<IndividualHexLayout<CellTemplate>>();
        selectedSelectionMenuTab = (SelectionMenuTab)reader.ReadInt32();

        if (version < 2)
        {
            // Need to fix duplicated data references in older saves
            var newLayout = new IndividualHexLayout<CellTemplate>();

            foreach (var cell in editedMicrobeCells.AsModifiable())
            {
                // Fix cell references being shared in older saves
                newLayout.AddFast(cell.Clone(), hexTemporaryMemory, hexTemporaryMemory2);

                if (cell.Data != null)
                {
                    if (cell.Data.Position != cell.Position || cell.Data.Orientation != cell.Orientation)
                    {
                        GD.PrintErr("Expected edited cells in editor (even in old save) to have updated positions");
                    }
                }
            }

            if (editedMicrobeCells.Count != newLayout.Count)
                throw new Exception("Couldn't copy data correctly from old save");

            editedMicrobeCells = newLayout;
        }

        if (version >= 3)
        {
            reader.ReadObjectProperties(growthOrderGUI);
        }

        if (version >= 4)
        {
            reader.ReadObjectProperties(tolerancesEditor);
        }

        if (version >= 5)
        {
            ReproductionMethod = (MulticellularReproductionMethod)reader.ReadInt32();
            SporeCellType = reader.ReadObjectOrNull<CellType>();
        }

        if (version >= 6)
        {
            DesiredMassBuddingCellCount = reader.ReadInt32();
        }

        if (version >= 7)
        {
            GameteACellType = reader.ReadObjectOrNull<CellType>();
            GameteBCellType = reader.ReadObjectOrNull<CellType>();
        }

        if (version >= 8)
        {
            SelectedGameteTypeForPlayer = (GameteType)reader.ReadInt32();
        }

        if (version < 9)
        {
            // Unset sporulation as it can be problematic
            sporeCellType = null;
            if (ReproductionMethod == MulticellularReproductionMethod.Sporulation)
            {
                ReproductionMethod = MulticellularReproductionMethod.Budding;
            }
        }

        if (version > 9)
        {
            UsesManualPlayerLayout = reader.ReadBool();
        }

        if (version < 10)
        {
            GameteACellType = null;
            GameteBCellType = null;
        }

        if (version > 10)
        {
            manualFullLayout = reader.ReadObjectOrNull<List<HexWithData<CellTemplate>>>() ?? [];

            // Older saves wrote this list even in automatic mode. It is stale in that mode and must not prevent a
            // freshly generated layout from being copied when manual mode is enabled later.
            if (!UsesManualPlayerLayout)
                manualFullLayout.Clear();
        }

        if (version > 11)
            savedManualLayoutSources = reader.ReadObjectOrNull<List<CellTemplate>>();

        // Older saves stored one zoom for both views.
        inactiveViewCameraHeight = version >= 13 ? reader.ReadFloat() : CameraHeight;
    }

    public override void OnEditorSpeciesSetup(Species species)
    {
        behaviourEditor.OnEditorSpeciesSetup(species);
        tolerancesEditor.OnEditorSpeciesSetup(species);

        foreach (var cell in Editor.EditedSpecies.ModifiableEditorCells.AsModifiable())
        {
            // Clone here so that we don't directly modify the original data which will cause errors with MP
            // comparisons
            editedMicrobeCells.AddFast(cell.Clone(), hexTemporaryMemory, hexTemporaryMemory2);
        }

        newName = species.FormattedName;

        var multicellularSpecies = (MulticellularSpecies)species;

        ReproductionMethod = multicellularSpecies.ReproductionMethod;
        SporeCellType = multicellularSpecies.ModifiableSporeCellType;
        GameteACellType = multicellularSpecies.ModifiableGameteTypeA;
        GameteBCellType = multicellularSpecies.ModifiableGameteTypeB;
        DesiredMassBuddingCellCount = multicellularSpecies.MassBuddingCellCount;
        UsesManualPlayerLayout = multicellularSpecies.UsesManualPlayerLayout;

        if (UsesManualPlayerLayout)
        {
            manualFullLayout.Clear();
            manualLayoutSources.Clear();
            manualLayoutSourceData.Clear();
            foreach (var cell in multicellularSpecies.ModifiableGameplayCells)
            {
                var clone = (CellTemplate)cell.Clone();
                var copied = new HexWithData<CellTemplate>(clone, clone.Position, clone.Orientation);
                manualFullLayout.Add(copied);
            }

            RestoreManualLayoutMappings();
        }

        // Ignore invalid species data
        if (species.PlayerGamete != GameteType.All || (multicellularSpecies.ReproductionMethod !=
                MulticellularReproductionMethod.SexualAnisogamy && multicellularSpecies.ReproductionMethod !=
                MulticellularReproductionMethod.SexualIsogamy))
        {
            SelectedGameteTypeForPlayer = species.PlayerGamete;
        }
        else
        {
            GD.Print("Player gamete type might be bad when entering the editor, setting it to A");
            SelectedGameteTypeForPlayer = GameteType.A;
        }

        UpdateCellTypeSelections();

        UpdateGUIAfterLoadingSpecies(species);

        UpdateArrow(false);

        // Make sure initial tolerance warnings are shown
        OnTolerancesChanged(tolerancesEditor.CurrentTolerances);

        UpdateAnisogamyStateAndCost();
    }

    public override void OnFinishEditing()
    {
        var editedSpecies = Editor.EditedSpecies;

        if (CellTypeVisualsOverride == null)
        {
            GD.PrintErr("Cell body plan doesn't have visuals holder, so something went wrong and final position " +
                "apply will fail");
        }
        else
        {
            // Apply all queued cell type edits so that we can work with fully final data here
            GD.Print("Applying cell type edits to real species data");
            CellTypeVisualsOverride.ApplyChanges();
        }

        // Note that for the below calculations to work, all cell types need to be positioned correctly. So we need
        // to force that to happen here first. This also ensures that the skipped positioning to the origin of the cell
        // editor component (that is used as a special mode in multicellular) is performed.
        PrepareBodyPlanLayout(Editor.EditedSpecies, editedMicrobeCells,
            editedMicrobeCells.AsModifiable().Select(cell => (cell, cell)));

        if (UsesManualPlayerLayout)
        {
            if (manualFullLayout.Count < 1)
                throw new InvalidOperationException("Full layout should not be empty here");

            // Manual positions are already final gameplay positions.
            ReorderManualLayoutToGrowthOrderAndFixRootPosition();
            editedSpecies.ModifiableGameplayCells.Clear();
            foreach (var cell in manualFullLayout)
            {
                var type = editedSpecies.ModifiableCellTypes.First(t =>
                    t.CellTypeName == cell.Data!.ModifiableCellType.CellTypeName);
                var template = new CellTemplate(type, cell.Position, cell.Orientation, cell.Data!.IsCavity);
                editedSpecies.ModifiableGameplayCells.AddFast(template, hexTemporaryMemory, hexTemporaryMemory2);
            }

            // Keep the compact layout as the editor layout, so opening the other tabs still edits the cell instances
            // in the usual way and returning to the editor shows exactly what the player did.
            editedSpecies.CopyEditorLayout(editedMicrobeCells.AsModifiable(), hexTemporaryMemory, hexTemporaryMemory2);
        }
        else
        {
            // TODO: as this is a long operation, it would be very nice to be able to run this in a background thread
            // This uses high quality as extra time spent doesn't matter here and is important for the player species.
            MulticellularLayoutHelpers.UpdateGameplayLayout(editedSpecies.ModifiableGameplayCells,
                editedSpecies.ModifiableEditorCells, editedMicrobeCells, AlgorithmQuality.High, hexTemporaryMemory,
                hexTemporaryMemory2, hexTemporaryMemory3);
        }

        editedSpecies.ReproductionMethod = ReproductionMethod;
        editedSpecies.UsesManualPlayerLayout = UsesManualPlayerLayout;
        editedSpecies.ModifiableSporeCellType = SporeCellType;
        editedSpecies.ModifiableGameteTypeA = GameteACellType;
        editedSpecies.ModifiableGameteTypeB = GameteBCellType;

        // MassBuddingCellCount changes are free if the resulting reproduction method isn't mass budding, so this check
        // needs to exist to prevent exploits
        if (ReproductionMethod == MulticellularReproductionMethod.MassBudding)
        {
            editedSpecies.MassBuddingCellCount = Math.Min(DesiredMassBuddingCellCount,
                CellBodyPlanInternalCalculations.MaxBudSize(editedMicrobeCells.Count));
        }

        if (ReproductionMethod is MulticellularReproductionMethod.SexualIsogamy
            or MulticellularReproductionMethod.SexualAnisogamy)
        {
            editedSpecies.ModifiableGameteTypeA = GameteACellType;

            if (SelectedGameteTypeForPlayer == GameteType.All)
                throw new InvalidOperationException("Player gamete type cannot be set to All for sexual reproduction");

            if (ReproductionMethod is MulticellularReproductionMethod.SexualIsogamy)
            {
                // Isogamy doesn't allow changing this
                editedSpecies.PlayerGamete = GameteType.A;
            }
            else
            {
                editedSpecies.PlayerGamete = SelectedGameteTypeForPlayer;
            }
        }
        else
        {
            editedSpecies.PlayerGamete = GameteType.All;

            if (editedSpecies.ReproductionMethod == MulticellularReproductionMethod.SexualAnisogamy)
                throw new Exception("Logic error in player gamete type setting");
        }

        tempFreshlyUpdatedCells.Clear();
        editedSpecies.OnEdited();

        editedSpecies.UpdateNameIfValid(newName);

        behaviourEditor.OnFinishEditing();
        tolerancesEditor.OnFinishEditing();
    }

    public override void SetEditorWorldGuideObjectVisibility(bool shown)
    {
        base.SetEditorWorldGuideObjectVisibility(shown);

        cellLayoutBorderDisplay.Visible = shown;
        hoveringCellBorderDisplay.Visible = shown;
    }

    public override bool CanFinishEditing(IEnumerable<EditorUserOverride> userOverrides)
    {
        var editorUserOverrides = userOverrides.ToList();
        if (!base.CanFinishEditing(editorUserOverrides))
            return false;

        if (FirstCellIsCavity())
        {
            ToolTipManager.Instance.ShowPopup(Localization.Translate("FIRST_CELL_CANNOT_BE_CAVITY"), 5);
            return false;
        }

        if (CellBodyPlanInternalCalculations.HasUnsupportedCavities(editedMicrobeCells))
        {
            ToolTipManager.Instance.ShowPopup(Localization.Translate("CAVITY_CELLS_NEED_NEIGHBOURS")
                .FormatSafe(Constants.CAVITY_CELL_MINIMUM_NEIGHBOURS), 5);
            return false;
        }

        if (UsesManualPlayerLayout)
        {
            if (pendingLayoutCalculation != null || manualFullLayout.Count == 0)
            {
                ToolTipManager.Instance.ShowPopup(Localization.Translate("CELL_LAYOUT_IS_BEING_CALCULATED"), 4);
                return false;
            }

            if (!ManualLayoutHasValidFirstCell())
            {
                ToolTipManager.Instance.ShowPopup(Localization.Translate("FIRST_CELL_CANNOT_BE_CAVITY"), 5);
                return false;
            }

            // Revalidate from the actual cell footprints when leaving the editor. The manual list can contain
            // overlapping cells while it is being edited, so relying only on placement-time checks is insufficient.
            UpdateFullLayoutVisuals();
        }

        if (UsesManualPlayerLayout && manualLayoutHasErrors)
        {
            ToolTipManager.Instance.ShowPopup(Localization.Translate("CELL_BODY_MANUAL_LAYOUT_ERROR"), 4);
            return false;
        }

        // Manual layout always reflects the small layout, so we can ignore it in this check:
        foreach (var cellType in Editor.EditedSpecies.ModifiableCellTypes)
        {
            var editedCellType = GetEditedCellDataIfEdited(cellType);
            bool isUsed = false;

            foreach (var cell in editedMicrobeCells.AsModifiable())
            {
                if (cell.Data != null && ReferenceEquals(GetEditedCellDataIfEdited(cell.Data.ModifiableCellType),
                        editedCellType))
                {
                    isUsed = true;
                    break;
                }
            }

            if (!isUsed)
            {
                // Reproduction cell types are considered used even when they aren't placed as regular cells
                // (as they cannot be placed)
                if (ReferenceEquals(GetEditedCellDataIfEditedAndNotNull(SporeCellType), editedCellType) ||
                    ReferenceEquals(GetEditedCellDataIfEditedAndNotNull(GameteACellType), editedCellType) ||
                    ReferenceEquals(GetEditedCellDataIfEditedAndNotNull(GameteBCellType), editedCellType))
                {
                    isUsed = true;
                }
            }

            if (isUsed)
                continue;

            unusedCellTypePopup.DisplayForCellType(editedCellType.CellTypeName);
            return false;
        }

        if (IsNegativeAtpProduction() &&
            !editorUserOverrides.Contains(EditorUserOverride.NotProducingEnoughATP))
        {
            negativeAtpPopup.PopupCenteredShrink();
            return false;
        }

        if (wrongGrowthOrderCells.Count > 0)
        {
            wrongGrowthOrderPopup.PopupCenteredShrink();
            return false;
        }

        if (ReproductionMethod == MulticellularReproductionMethod.Sporulation && SporeCellType == null)
        {
            specialCellTypeUnsetPopup.DisplayForCellType(SpecialCellArchetype.Spore);
            return false;
        }

        if (ReproductionMethod is MulticellularReproductionMethod.SexualIsogamy
            or MulticellularReproductionMethod.SexualAnisogamy)
        {
            // This is checked due to a species data requirement
            if (editedMicrobeCells.Count < 2)
            {
                ToolTipManager.Instance.ShowPopup(
                    Localization.Translate("ERROR_REQUIRED_AT_LEAST_TWO_CELLS_FOR_SEXUAL_REPRODUCTION"), 5);
                return false;
            }

            if (GameteACellType == null)
            {
                specialCellTypeUnsetPopup.DisplayForCellType(SpecialCellArchetype.GameteA);
                return false;
            }

            if (GameteBCellType == null && ReproductionMethod == MulticellularReproductionMethod.SexualAnisogamy)
            {
                specialCellTypeUnsetPopup.DisplayForCellType(SpecialCellArchetype.GameteB);
                return false;
            }
        }

        if (ReproductionMethod == MulticellularReproductionMethod.MassBudding &&
            (DesiredMassBuddingCellCount < Constants.MASS_BUDDING_MINIMUM_BUD_SIZE ||
                editedMicrobeCells.Count < Constants.MASS_BUDDING_MINIMUM_BUD_SIZE))
        {
            ToolTipManager.Instance.ShowPopup(Localization.Translate("ERROR_REQUIRED_AT_LEAST_X_CELLS_FOR_MASS_BUDDING")
                .FormatSafe(Constants.MASS_BUDDING_MINIMUM_BUD_SIZE), 5);
            return false;
        }

        // Show a warning if the editor has an endosymbiosis that should be finished
        if (HasFinishedPendingEndosymbiosis && !editorUserOverrides.Contains(EditorUserOverride.EndosymbiosisPending))
        {
            pendingEndosymbiosisPopup.PopupCenteredShrink();
            return false;
        }

        // General data error
        bool badData = false;

        // Using a cell type that doesn't exist in the body plan
        foreach (var editedMicrobeCell in editedMicrobeCells)
        {
            bool found = false;
            bool foundInDataList = false;

            if (editedMicrobeCell.Data?.CellType == null || editedMicrobeCell.Data?.ModifiableCellType == null)
            {
                badData = true;
                GD.PrintErr("Edited cells has a null type");
                break;
            }

            // Using the same type as the spore leads to various errors, so don't allow
            if (sporeCellType != null && (ReferenceEquals(sporeCellType, editedMicrobeCell.Data?.CellType) ||
                    ReferenceEquals(GetEditedCellDataIfEdited(sporeCellType),
                        GetEditedCellDataIfEdited(editedMicrobeCell.Data!.ModifiableCellType)) ||
                    ReferenceEquals(sporeCellType,
                        GetEditedCellDataIfEdited(editedMicrobeCell.Data!.ModifiableCellType))))
            {
                badData = true;
                GD.PrintErr($"Edited cell has the same type as the spore: {editedMicrobeCell}");
                break;
            }

            foreach (var cellType in Editor.EditedSpecies.ModifiableCellTypes)
            {
                if (ReferenceEquals(GetEditedCellDataIfEdited(cellType),
                        GetEditedCellDataIfEdited(editedMicrobeCell.Data!.ModifiableCellType)))
                {
                    found = true;
                    break;
                }
            }

            if (found)
            {
                // Check the cell type actually exists as selectable option
                foreach (var entry in cellTypeSelectionButtons)
                {
                    if (entry.Key == editedMicrobeCell.Data?.CellType.CellTypeName && IsInstanceValid(entry.Value))
                    {
                        foundInDataList = true;
                    }
                }
            }

            if (!found)
            {
                GD.PrintErr(
                    $"Cell type with name '{editedMicrobeCell.Data?.CellType.CellTypeName}' does not exist in " +
                    $"the species list of cell types");
                badData = true;
                continue;
            }

            if (!foundInDataList)
            {
                GD.PrintErr($"Cell type with name '{editedMicrobeCell.Data?.CellType.CellTypeName}' is not in " +
                    $"selectable cell types list");
                badData = true;
            }
        }

        if (badData)
        {
            generalDataErrorPopup.PopupCenteredShrink();
            return false;
        }

        return true;
    }

    public void OnCellTypeEdited(CellType changedType)
    {
        // Make sure specialization is calculated
        changedType.CalculateSpecialization();

        // Update all cell graphics holders
        forceUpdateCellGraphics = true;

        // Cell type editing happens in a different tab, where the full layout preview is inactive. Remember the
        // change, so entering the layout tab rebuilds its footprint and rechecks manual overlap errors.
        fullLayoutNeedsRefresh = true;

        // This may be called while hidden from the undo/redo system. The full layout still needs to be refreshed in
        // that case, otherwise returning to the layout tab can show old cell footprints until a manual reapply.
        if (layoutPreviewActive)
        {
            if (UsesManualPlayerLayout)
            {
                // The body-plan component remains logically in the layout preview while its parent editor tab is
                // hidden. Therefore, returning straight from the cell-type editor does not call
                // EnterFullLayoutPreview, which is where this refresh normally happens. Rebuild the manual
                // templates here so every cell instance gets the newly edited type before its footprint is drawn.
                SynchronizeManualLayoutWithEditorCells();
                RefreshManualFullLayoutCellTypes();
                fullLayoutNeedsRefresh = false;
                UpdateFullLayoutVisuals();
            }
            else
            {
                StartLayoutCalculation();
            }
        }
        else if (Visible)
        {
            UpdateAlreadyPlacedVisuals();
        }

        UpdateCellTypeSelections();

        RegenerateCellTypeIcon(changedType);

        UpdateStats();
        tolerancesEditor.OnDataTolerancesDependOnChanged();
        refreshTolerancesWarnings = true;

        autoEvoPrediction.MarkDirty();

        UpdateFinishButtonWarningVisibility();

        UpdateSpecializationDisplay();

        UpdateSpecialCellTypeDisplays();

        hoveringCellBorderDisplay.ClearCellTypeCache();
        cellLayoutBorderDisplay.ClearCellTypeCache();
    }

    /// <summary>
    ///   Checks if a cell type is one of the reproductive types (spore or gamete) that are not part of the body plan
    /// </summary>
    /// <param name="originalCellType">The original (not the in-progress edit copy) cell type to check</param>
    /// <returns>True if the type is a reproductive type</returns>
    public bool IsReproductiveCellType(CellType originalCellType)
    {
        return ReferenceEquals(originalCellType, SporeCellType) || ReferenceEquals(originalCellType, GameteACellType) ||
            ReferenceEquals(originalCellType, GameteBCellType);
    }

    /// <summary>
    ///   Gets the current body plan that is being edited. For calculating stats etc. based on this in other editor
    ///   parts. This also makes sure the latest cell types are applied to the layout, so this is a bit of an expensive
    ///   method to call.
    /// </summary>
    /// <returns>Current cells. Should not be edited directly.</returns>
    public IndividualHexLayout<CellTemplate> GetCurrentCellsWithLatestTypes()
    {
        tempFreshlyUpdatedCells.Clear();

        foreach (var editedMicrobeCell in editedMicrobeCells)
        {
            if (editedMicrobeCell.Data == null)
                throw new InvalidOperationException("Layout to edit should not have cells with no data");

            var dataToAdd = new CellTemplate(GetEditedCellDataIfEdited(editedMicrobeCell.Data.ModifiableCellType),
                editedMicrobeCell.Position, editedMicrobeCell.Orientation, editedMicrobeCell.Data!.IsCavity);

            tempFreshlyUpdatedCells.AddFast(
                new HexWithData<CellTemplate>(dataToAdd, dataToAdd.Position, dataToAdd.Orientation), hexTemporaryMemory,
                hexTemporaryMemory2);
        }

        return tempFreshlyUpdatedCells;
    }

    /// <summary>
    ///   Show options for the cell under the cursor
    /// </summary>
    [RunOnKeyDown("e_secondary")]
    public bool ShowCellOptions()
    {
        // Need to prevent this from running when not visible to not conflict in an editor with multiple tabs
        if (!Visible)
            return false;

        if (layoutPreviewActive)
        {
            GetMouseHex(out int layoutQ, out int layoutR);
            var fullCell = GetFullCellAt(new Hex(layoutQ, layoutR));
            if (fullCell == null)
                return true;

            // Moving full layout cells is always free
            cellPopupMenu.GetActionPrice = _ => 0;
            cellPopupMenu.SelectedCells = [fullCell];

            // Hide the usual options
            cellPopupMenu.ShowDeleteOption = false;
            cellPopupMenu.EnableDeleteOption = false;
            cellPopupMenu.ShowModifyOption = true;
            cellPopupMenu.EnableMoveOption = UsesManualPlayerLayout;
            cellPopupMenu.ShowPopup = true;
            return true;
        }

        // Can't open a popup menu while moving something
        if (MovingPlacedHex != null)
        {
            Editor.OnActionBlockedWhileMoving();
            return true;
        }

        GetMouseHex(out int q, out int r);

        var cells = new List<HexWithData<CellTemplate>>();

        RunWithSymmetry(q, r, (symmetryQ, symmetryR, _, _) =>
        {
            var cell = editedMicrobeCells.AsModifiable()
                .GetElementAt(new Hex(symmetryQ, symmetryR), hexTemporaryMemory);

            if (cell != null)
                cells.Add(cell);
        });

        if (cells.Count < 1)
            return true;

        ShowCellMenu(cells.Select(h => h).Distinct());
        return true;
    }

    public override bool PerformPrimaryAction()
    {
        if (!layoutPreviewActive)
            return base.PerformPrimaryAction();

        if (!UsesManualPlayerLayout)
        {
            // Show a help message to the player as to why they can't change stuff
            GetMouseHex(out int automaticCellQ, out int automaticCellR);
            if (GetFullCellAt(new Hex(automaticCellQ, automaticCellR)) != null)
            {
                ToolTipManager.Instance.ShowPopup(Localization.Translate("CELL_BODY_AUTOMATIC_LAYOUT_CANNOT_MOVE_CELL"),
                    5);
            }

            return true;
        }

        if (MovingPlacedHex != null)
        {
            GetMouseHex(out int q, out int r);
            ApplyManualMove(new Hex(q, r));
            return true;
        }

        GetMouseHex(out int cellQ, out int cellR);
        var cell = GetFullCellAt(new Hex(cellQ, cellR));
        if (cell != null)
            StartHexMove(cell);

        return true;
    }

    public override bool RotateRight()
    {
        if (layoutPreviewActive)
        {
            ToolTipManager.Instance.ShowPopup(Localization.Translate("CELL_BODY_LAYOUT_ROTATION_MAIN_VIEW_ONLY"), 5);
            return true;
        }

        return base.RotateRight();
    }

    public override bool RotateLeft()
    {
        if (layoutPreviewActive)
        {
            ToolTipManager.Instance.ShowPopup(Localization.Translate("CELL_BODY_LAYOUT_ROTATION_MAIN_VIEW_ONLY"), 5);
            return true;
        }

        return base.RotateLeft();
    }

    public Dictionary<Compound, float> GetAdditionalCapacities(IReadOnlyList<HexWithData<CellTemplate>> cells,
        out float nominalCapacity, StorageValueBreakdown? breakdown = null)
    {
        return CellBodyPlanInternalCalculations.GetTotalSpecificCapacity(cells, SizeCostMultiplier,
            out nominalCapacity, breakdown);
    }

    public void OnCurrentPatchUpdated(Patch patch)
    {
        CalculateEnergyAndCompoundBalance(GetCurrentCellsWithLatestTypes());

        UpdateCellTypesSecondaryInfo();

        organismStatisticsPanel.UpdateLightSelectionPanelVisibility(
            Editor.CurrentGame.GameWorld.WorldSettings.DayNightCycleEnabled && Editor.CurrentPatch.HasDayAndNight);

        tolerancesEditor.OnDataTolerancesDependOnChanged();
        OnTolerancesChanged(tolerancesEditor.CurrentTolerances);

        UpdateEndosymbiosisSpeciesData();
    }

    /// <summary>
    ///   Call when tolerance data changes
    /// </summary>
    /// <param name="newTolerances">New tolerance data</param>
    public void OnTolerancesChanged(EnvironmentalTolerances newTolerances)
    {
        // Need to show new tolerances warnings (and refresh a few other things)
        refreshTolerancesWarnings = true;

        Editor.OnTolerancesChanged(newTolerances);
        autoEvoPrediction.MarkDirty();
    }

    public ToleranceResult CalculateRawTolerances(bool excludePositiveBuffs = false)
    {
        return MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(tolerancesEditor.CurrentTolerances,
            GetCurrentCellsWithLatestTypes(), SizeCostMultiplier, Editor.CurrentPatch.Biome, excludePositiveBuffs);
    }

    public override void OnLightLevelChanged(float dayLightFraction)
    {
        UpdateVisualLightLevel(dayLightFraction, Editor.CurrentPatch);

        CalculateEnergyAndCompoundBalance(GetCurrentCellsWithLatestTypes());

        UpdateCellTypesSecondaryInfo();
    }

    protected override Material GetHoverHexMaterial(bool canPlace)
    {
        var material = base.GetHoverHexMaterial(canPlace);
        if (MovingPlacedHex?.Data?.IsCavity == true)
            return canPlace ? cavityMaterial : invalidCavityMaterial;

        return material;
    }

    protected override Material GetInvalidOverlapMaterial(Material originalMaterial)
    {
        var material = base.GetInvalidOverlapMaterial(originalMaterial);
        if (originalMaterial == cavityMaterial || originalMaterial == invalidCavityMaterial)
            return invalidCavityMaterial;

        return material;
    }

    protected override void LoadHexMaterials()
    {
        base.LoadHexMaterials();

        cavityMaterial = GD.Load<Material>("res://src/multicellular_stage/editor/CavityHex.tres");
        invalidCavityMaterial = GD.Load<Material>("res://src/multicellular_stage/editor/InvalidCavityHex.tres");
    }

    protected override void RegisterTooltips()
    {
        base.RegisterTooltips();

        organismStatisticsPanel.RegisterTooltips();
    }

    protected CellType CellTypeFromName(string name)
    {
        return Editor.EditedSpecies.ModifiableCellTypes.First(c => c.CellTypeName == name);
    }

    protected override double CalculateCurrentActionCost()
    {
        if (activeActionName == null || !Editor.ShowHover)
            return 0;

        var cellType = CellTypeFromName(activeActionName);

        if (MouseHoverPositions == null)
            return GetEditedCellDataIfEdited(cellType).MPCost * Symmetry.PositionCount();

        var positions = MouseHoverPositions.ToList();

        var cellTemplates = positions
            .Select(h =>
                new HexWithData<CellTemplate>(new CellTemplate(cellType, h.Hex, h.Orientation), h.Hex, h.Orientation))
            .ToList();

        CombinedEditorAction moveOccupancies;

        if (MovingPlacedHex == null)
        {
            moveOccupancies = GetMultiActionWithOccupancies(positions, cellTemplates, false);
        }
        else
        {
            moveOccupancies = GetMultiActionWithOccupancies(positions.Take(1).ToList(),
                [MovingPlacedHex], true);
        }

        return Editor.WhatWouldActionsCost(moveOccupancies.Data);
    }

    protected override void PerformActiveAction()
    {
        if (AddCell(CellTypeFromName(activeActionName ?? throw new InvalidOperationException("no action active"))))
        {
            // TODO: could send the cell data here
            Editor.TutorialState.SendEvent(TutorialEventType.MulticellularEditorCellPlaced, EventArgs.Empty, this);
        }
    }

    protected override void PerformMove(int q, int r)
    {
        if (layoutPreviewActive)
        {
            ApplyManualMove(new Hex(q, r));
            return;
        }

        if (!MoveCell(MovingPlacedHex!, new Hex(q, r),
                placementRotation))
        {
            Editor.OnInvalidAction();
        }
    }

    protected override bool IsMoveTargetValid(Hex position, int rotation, HexWithData<CellTemplate> cell)
    {
        if (layoutPreviewActive)
            return IsFullLayoutMoveValid(position, cell);

        return editedMicrobeCells.CanPlace(position);
    }

    protected override void OnCurrentActionCanceled()
    {
        if (layoutPreviewActive)
        {
            if (MovingPlacedHex != null)
                manualFullLayout.Add(MovingPlacedHex);

            MovingPlacedHex = null;
            UpdateFullLayoutVisuals();
            base.OnCurrentActionCanceled();
            return;
        }

        editedMicrobeCells.AddFast(MovingPlacedHex!, hexTemporaryMemory, hexTemporaryMemory2);
        MovingPlacedHex = null;
        base.OnCurrentActionCanceled();
    }

    protected override void OnMoveActionStarted()
    {
        if (layoutPreviewActive)
        {
            if (!UsesManualPlayerLayout)
            {
                MovingPlacedHex = null;
                OnActionStatusChanged();
                return;
            }

            manualFullLayout.Remove(MovingPlacedHex!);
            UpdateFullLayoutVisuals();
            return;
        }

        editedMicrobeCells.Remove(MovingPlacedHex!);
    }

    protected override HexWithData<CellTemplate>? GetHexAt(Hex position)
    {
        if (layoutPreviewActive)
            return GetFullCellAt(position);

        return editedMicrobeCells.AsModifiable().GetElementAt(position, hexTemporaryMemory);
    }

    protected override EditorAction? TryCreateRemoveHexAtAction(Hex location, ref int alreadyDeleted)
    {
        var hexHere = editedMicrobeCells.AsModifiable().GetElementAt(location, hexTemporaryMemory);
        if (hexHere == null)
            return null;

        // Dont allow deletion of last cell
        if (editedMicrobeCells.Count - alreadyDeleted < 2)
            return null;

        ++alreadyDeleted;
        return new SingleEditorAction<CellRemoveActionData>(DoCellRemoveAction, UndoCellRemoveAction,
            new CellRemoveActionData(hexHere));
    }

    protected override float CalculateEditorArrowZPosition()
    {
        // The calculation falls back to 0 if there are no hexes found in the middle 3 rows
        var highestPointInMiddleRows = 0.0f;

        if (layoutPreviewActive)
        {
            // The compact editor hexes are hidden in full layout mode. Use the footprint hexes that are displayed
            // instead so the forward arrow stays in front of the full cell visuals.
            foreach (var position in fullLayoutOccupied)
            {
                // Only consider the middle 3 rows
                if (position.Q is < -1 or > 1)
                    continue;

                var cartesian = Hex.AxialToCartesian(position);

                // Get the min z-axis (highest point in the editor)
                highestPointInMiddleRows = MathF.Min(highestPointInMiddleRows, cartesian.Z);
            }
        }
        else
        {
            // Iterate through all compact editor hexes
            foreach (var hex in editedMicrobeCells)
            {
                // Only consider the middle 3 rows
                if (hex.Position.Q is < -1 or > 1)
                    continue;

                var cartesian = Hex.AxialToCartesian(hex.Position);

                // Get the min z-axis (highest point in the editor)
                highestPointInMiddleRows = MathF.Min(highestPointInMiddleRows, cartesian.Z);
            }
        }

        return highestPointInMiddleRows;
    }

    /// <summary>
    ///   Determines how severe of an energy warning to show for a single cell in the body plan
    /// </summary>
    /// <param name="cellBalance">The energy balance of just the single cell</param>
    /// <returns>
    ///   Fast flash if the cell can't even produce enough ATP for osmoregulation, slow flash if the cell has a
    ///   negative ATP balance, otherwise no warning
    /// </returns>
    private static CellBillboard.WarningFlashMode GetEnergyWarningForCell(EnergyBalanceInfoSimple cellBalance)
    {
        if (cellBalance.TotalProduction < cellBalance.Osmoregulation)
            return CellBillboard.WarningFlashMode.Fast;

        if (cellBalance.TotalProduction < cellBalance.TotalConsumption)
            return CellBillboard.WarningFlashMode.Slow;

        return CellBillboard.WarningFlashMode.None;
    }

    private void SetLightLevelOption(int option)
    {
        // Show selected light level
        switch ((LightLevelOption)option)
        {
            case LightLevelOption.Day:
            {
                Editor.DayLightFraction = 1;
                break;
            }

            case LightLevelOption.Night:
            {
                Editor.DayLightFraction = 0;
                break;
            }

            case LightLevelOption.Average:
            {
                Editor.DayLightFraction = Editor.CurrentGame.GameWorld.LightCycle.AverageSunlight;
                break;
            }

            case LightLevelOption.Current:
            {
                Editor.DayLightFraction = Editor.CurrentGame.GameWorld.LightCycle.DayLightFraction;
                break;
            }

            default:
                throw new Exception("Invalid light level option");
        }
    }

    private bool IsNegativeAtpProduction()
    {
        return hasNegativeATPCells;
    }

    private void SetSpeciesInfo(string name, BehaviourDictionary behaviour)
    {
        componentBottomLeftButtons.SetNewName(name);

        // TODO: put this call in some better place (also in CellEditorComponent)
        behaviourEditor.UpdateAllBehaviouralSliders(behaviour);
    }

    private void ShowCellMenu(IEnumerable<HexWithData<CellTemplate>> selectedCells)
    {
        cellPopupMenu.SelectedCells = selectedCells.ToList();
        cellPopupMenu.GetActionPrice = Editor.WhatWouldActionsCost;
        cellPopupMenu.ShowDeleteOption = true;
        cellPopupMenu.EnableDeleteOption = editedMicrobeCells.Count > 1;
        cellPopupMenu.EnableMoveOption = editedMicrobeCells.Count > 1;
        cellPopupMenu.ShowModifyOption = true;
        cellPopupMenu.ShowPopup = true;
    }

    private void RenderHighlightedCell(int q, int r, int rotation, CellType cellToPlace, bool isMainPosition)
    {
        if (MovingPlacedHex == null && activeActionName == null)
            return;

        // For now a single hex represents entire cells
        RenderHoveredHex(q, r, [new Hex(0, 0)], isPlacementProbablyValid,
            out bool hadDuplicate);

        bool showModel = !hadDuplicate;

        if (!hadDuplicate || isMainPosition)
        {
            // We are hovering over an existing hex, show its adjacency effects
            // Or placing a new cell
            float totalBonus = 0;

            // If placing on existing cell, check that type to show existing info, otherwise use the cell to place
            var cellToCheckAgainst = hadDuplicate ?
                editedMicrobeCells.AsModifiable().GetElementAt(new Hex(q, r), hexTemporaryMemory)?.Data!
                    .ModifiableCellType :
                cellToPlace;

            // If we for some reason didn't get the main cell type, use the cell to place as a fallback
            cellToCheckAgainst ??= cellToPlace;

            foreach (var (_, offset) in Hex.HexNeighbourOffset)
            {
                var positionToCheck = new Hex(q + offset.Q, r + offset.R);

                var cellAtPosition =
                    editedMicrobeCells.AsModifiable().GetElementAt(positionToCheck, hexTemporaryMemory);

                if (cellAtPosition == null)
                    continue;

                // Match the adjacency calculation, including the bonus given by cavity cells
                if (!ReferenceEquals(GetEditedCellDataIfEdited(cellAtPosition.Data!.ModifiableCellType),
                        GetEditedCellDataIfEdited(cellToCheckAgainst)))
                {
                    continue;
                }

                var bonus = Constants.CELL_ADJACENCY_SPECIALIZATION_BONUS *
                    (cellAtPosition.Data.IsCavity ? Constants.CAVITY_CELL_ADJACENCY_BONUS_MULTIPLIER : 1);
                totalBonus += bonus;
                var text = "+" + Localization.Translate("PERCENTAGE_VALUE").FormatSafe(Math.Round(100 * bonus));
                DisplayHexAdjacencyEffect(new Hex(q, r), positionToCheck, text, Colors.LightGreen);
            }

            if (totalBonus > 0)
            {
                // TODO: show total bonus number
                var text = "+" + Localization.Translate("PERCENTAGE_VALUE")
                    .FormatSafe(Math.Round(100 * totalBonus));

                // We just draw the text here and not the line
                DisplayHexAdjacencyEffect(new Hex(q, r), new Hex(q, r), text, Colors.White);
            }
        }

        // When force updating, this has to run to make sure the cell holder has been forced to refresh so that when
        // it becomes visible, it doesn't have outdated graphics on it
        if (showModel || forceUpdateCellGraphics)
        {
            var cartesianPosition = Hex.AxialToCartesian(new Hex(q, r));

            var modelHolder = HoverModels[usedHoverModel++];

            ShowCellTypeInModelHolder(modelHolder, GetEditedCellDataIfEdited(cellToPlace), cartesianPosition, rotation);

            if (showModel)
                modelHolder.Visible = true;
        }
    }

    /// <summary>
    ///   Gets the freshest, edited data of a cell type.
    /// </summary>
    /// <param name="cellType">Cell type to check</param>
    /// <returns>Either an edited copy or the original if no edits are done on the type yet</returns>
    private CellType GetEditedCellDataIfEdited(CellType cellType)
    {
        if (CellTypeVisualsOverride == null)
        {
            GD.PrintErr("No cell type visual override set");
            return cellType;
        }

        return CellTypeVisualsOverride.GetCellType(cellType);
    }

    private CellType? GetEditedCellDataIfEditedAndNotNull(CellType? cellType)
    {
        if (cellType == null)
            return null;

        return GetEditedCellDataIfEdited(cellType);
    }

    /// <summary>
    ///   Places a cell of the specified type under the cursor and also applies symmetry to place multiple
    /// </summary>
    /// <returns>True when at least one hex got placed</returns>
    private bool AddCell(CellType cellType)
    {
        GetMouseHex(out int q, out int r);

        var placementActions = new List<EditorAction>();

        // For symmetrically placed cells keep track of where we already placed something
        var usedHexes = new HashSet<Hex>();

        RunWithSymmetry(q, r,
            (attemptQ, attemptR, rotation, _) =>
            {
                var hex = new Hex(attemptQ, attemptR);

                if (usedHexes.Contains(hex))
                {
                    // Duplicate with already placed
                    return;
                }

                var placed = CreatePlaceActionIfPossible(cellType, attemptQ, attemptR, rotation);

                if (placed != null)
                {
                    placementActions.Add(placed);
                    GD.Print($"Trying to place cell \"{cellType.CellTypeName}\" at {hex}");

                    usedHexes.Add(hex);
                }
            });

        if (placementActions.Count < 1)
            return false;

        var multiAction = new CombinedEditorAction(placementActions);

        return EnqueueAction(multiAction);
    }

    /// <summary>
    ///   Helper for AddCell
    /// </summary>
    private EditorAction? CreatePlaceActionIfPossible(CellType cellType, int q, int r, int rotation)
    {
        var cell = new HexWithData<CellTemplate>(new CellTemplate(cellType, new Hex(q, r), rotation), new Hex(q, r),
            rotation);

        if (!IsValidPlacement(cell))
        {
            // Play Sound
            Editor.OnInvalidAction();
            return null;
        }

        return CreateAddCellAction(cell);
    }

    private bool IsValidPlacement(HexWithData<CellTemplate> cell)
    {
        return editedMicrobeCells.CanPlaceAndIsTouching(cell, hexTemporaryMemory, hexTemporaryMemory2);
    }

    private EditorAction CreateAddCellAction(HexWithData<CellTemplate> cell)
    {
        return new SingleEditorAction<CellPlacementActionData>(DoCellPlaceAction, UndoCellPlaceAction,
            new CellPlacementActionData(cell));
    }

    /// <summary>
    ///   See: <see cref="CellEditorComponent.GetOccupancies"/>
    /// </summary>
    private IEnumerable<(Hex Hex, HexWithData<CellTemplate> Cell, int Orientation, bool Occupied)> GetOccupancies(
        List<(Hex Hex, int Orientation)> hexes, List<HexWithData<CellTemplate>> cells)
    {
        var cellPositions = new List<(Hex Hex, HexWithData<CellTemplate> Cell, int Orientation, bool Occupied)>();
        for (var i = 0; i < hexes.Count; ++i)
        {
            var (hex, orientation) = hexes[i];
            var cell = cells[i];
            var oldCell = cellPositions.FirstOrDefault(p => p.Hex == hex);
            bool occupied = oldCell != default;

            cellPositions.Add((hex, cell, orientation, occupied));
        }

        return cellPositions;
    }

    private CombinedEditorAction GetMultiActionWithOccupancies(List<(Hex Hex, int Orientation)> hexes,
        List<HexWithData<CellTemplate>> cells, bool moving)
    {
        var moveActionData = new List<EditorAction>();
        foreach (var (hex, cell, orientation, occupied) in GetOccupancies(hexes, cells))
        {
            EditorAction action;
            if (occupied)
            {
                action = new SingleEditorAction<CellRemoveActionData>(DoCellRemoveAction,
                    UndoCellRemoveAction, new CellRemoveActionData(cell));
            }
            else
            {
                if (moving)
                {
                    var data = new CellMoveActionData(cell, cell.Position, hex, cell.Orientation,
                        orientation);
                    action = new SingleEditorAction<CellMoveActionData>(DoCellMoveAction,
                        UndoCellMoveAction, data);
                }
                else
                {
                    action = new SingleEditorAction<CellPlacementActionData>(DoCellPlaceAction,
                        UndoCellPlaceAction, new CellPlacementActionData(cell, hex, orientation));
                }
            }

            moveActionData.Add(action);
        }

        return new CombinedEditorAction(moveActionData);
    }

    private bool MoveCell(HexWithData<CellTemplate> cell, Hex newLocation,
        int newRotation)
    {
        // TODO: consider allowing rotation inplace (https://github.com/Revolutionary-Games/Thrive/issues/2993)

        // Make sure placement is valid
        if (!IsMoveTargetValid(newLocation, newRotation, cell))
            return false;

        var multiAction = GetMultiActionWithOccupancies([(newLocation, newRotation)],
            [cell], true);

        // Too low mutation points, cancel move
        if (!Editor.CanAffordAction(Editor.WhatWouldActionsCost(multiAction.Data)))
        {
            CancelCurrentAction();
            Editor.OnInsufficientMP(false);
            return false;
        }

        EnqueueAction(multiAction);

        // It's assumed that the above enqueue can't fail, otherwise the reference to MovingPlacedHex may be
        // permanently lost (as the code that calls this assumes it's safe to set MovingPlacedHex to null
        // when we return true)
        return true;
    }

    private void OnMovePressed()
    {
        if (layoutPreviewActive)
        {
            if (UsesManualPlayerLayout)
                StartHexMove(cellPopupMenu.SelectedCells.FirstOrDefault());

            return;
        }

        if (Settings.Instance.MoveOrganellesWithSymmetry.Value)
        {
            // Start moving the cells symmetrical to the clicked cell.
            StartHexMoveWithSymmetry(cellPopupMenu.GetSelectedThatAreStillValid(editedMicrobeCells));
        }
        else
        {
            StartHexMove(cellPopupMenu.GetSelectedThatAreStillValid(editedMicrobeCells).FirstOrDefault());
        }
    }

    private void OnDeletePressed()
    {
        int alreadyDeleted = 0;
        var targets = cellPopupMenu.GetSelectedThatAreStillValid(editedMicrobeCells)
            .Select(o => TryCreateRemoveHexAtAction(o.Position, ref alreadyDeleted)).WhereNotNull().ToList();

        if (targets.Count < 1)
        {
            GD.PrintErr("No targets found to delete");
            return;
        }

        var action = new CombinedEditorAction(targets);

        EnqueueAction(action);
    }

    private void OnModifyPressed()
    {
        // This should be fine to trigger even when the cell is no longer in the layout as the other code should
        // prevent editing invalid cell types
        EmitSignal(SignalName.OnCellTypeToEditSelected,
            cellPopupMenu.SelectedCells.First().Data!.ModifiableCellType.CellTypeName,
            true);
    }

    /// <summary>
    ///   Sets up or updates the list of buttons to select cell types to place
    /// </summary>
    private void UpdateCellTypeSelections()
    {
        var costMultiplier = Editor.CurrentGame.GameWorld.WorldSettings.MPMultiplier *
            Editor.MutationPointCostModifier;

        // Re-use / create more buttons to hold all the cell types
        foreach (var cellType in Editor.EditedSpecies.ModifiableCellTypes.OrderBy(t => t.CellTypeName,
                     StringComparer.Ordinal))
        {
            if (!ShouldCellTypeBeDisplayed(cellType))
                continue;

            if (!cellTypeSelectionButtons.TryGetValue(cellType.CellTypeName, out var control))
            {
                // Need a new button
                control = (CellTypeSelection)cellTypeSelectionButtonScene.Instantiate();
                control.SelectionGroup = cellTypeButtonGroup;

                control.PartName = cellType.CellTypeName;
                control.CellType = GetEditedCellDataIfEdited(cellType);
                control.Name = cellType.CellTypeName;

                cellTypeSelectionList.AddItem(control);
                cellTypeSelectionButtons.Add(cellType.CellTypeName, control);

                control.Connect(MicrobePartSelection.SignalName.OnPartSelected,
                    new Callable(this, nameof(OnCellToPlaceSelected)));

                // Reuse an existing tooltip when possible
                var tooltip = ToolTipManager.Instance.GetToolTipIfExists<CellTypeTooltip>(cellType.CellTypeName,
                    "cellTypes");

                if (tooltip == null)
                {
                    tooltip = cellTypeTooltipButtonScene.Instantiate<CellTypeTooltip>();
                    ToolTipManager.Instance.AddToolTip(tooltip, "cellTypes");
                }

                tooltip.Name = cellType.CellTypeName;
                tooltip.MutationPointCost = Math.Min(GetEditedCellDataIfEdited(cellType).MPCost * costMultiplier,
                    Constants.MAX_SINGLE_EDIT_MP_COST);

                control.RegisterToolTipForControl(tooltip, true);
            }
            else
            {
                var tooltip = ToolTipManager.Instance.GetToolTipIfExists<CellTypeTooltip>(cellType.CellTypeName,
                    "cellTypes");

                tooltip?.MutationPointCost = Math.Min(GetEditedCellDataIfEdited(cellType).MPCost * costMultiplier,
                    Constants.MAX_SINGLE_EDIT_MP_COST);
            }

            control.MPCost = Math.Min(GetEditedCellDataIfEdited(cellType).MPCost * costMultiplier,
                Constants.MAX_SINGLE_EDIT_MP_COST);
        }

        bool clearSelection = false;

        // Delete no longer necessary buttons
        foreach (var key in cellTypeSelectionButtons.Keys.ToList())
        {
            if (Editor.EditedSpecies.ModifiableCellTypes
                .All(t => t.CellTypeName != key || !ShouldCellTypeBeDisplayed(t)))
            {
                var control = cellTypeSelectionButtons[key];
                cellTypeSelectionButtons.Remove(key);

                ToolTipManager.Instance.RemoveToolTip(key, "cellTypes");
                control.DetachAndQueueFree();

                if (activeActionName == key)
                    clearSelection = true;
            }
        }

        if (clearSelection)
            ClearSelectedAction();
    }

    /// <summary>
    ///   Updates cell type buttons and tooltips various secondary info, such as cell stats, ATP balances, etc.
    /// </summary>
    private void UpdateCellTypesSecondaryInfo()
    {
        UpdateCellTypesCounts();

        hasNegativeATPCells = false;

        var tolerances = Editor.CalculateCurrentTolerances(tolerancesEditor.CurrentTolerances);
        var environmentalTolerances = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);

        var cells = GetCurrentCellsWithLatestTypes();
        var sizePenalty = CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(cells, SizeCostMultiplier);

        CalculateCellTypeSupplyLimits(cells, environmentalTolerances, sizePenalty);

        foreach (var button in cellTypeSelectionButtons.Values)
        {
            var cellType = button.CellType;

            var tooltip = ToolTipManager.Instance.GetToolTip<CellTypeTooltip>(cellType.CellTypeName, "cellTypes");

            if (tooltip == null)
            {
                GD.PrintErr($"Tooltip not found for species' cell type: {cellType.CellTypeName}");
                continue;
            }

            cellTypesCount.TryGetValue(cellType, out var count);

            // Spores and gametes are exempt from the size penalty
            UpdateCellTypeTooltipAndWarning(tooltip, button, GetEditedCellDataIfEdited(cellType),
                environmentalTolerances, count, IsReproductiveCellType(cellType) ? 1 : sizePenalty);
        }
    }

    /// <summary>
    ///   Updates the info that the cell type tooltip contains and its button's ATP warning badge.
    /// </summary>
    /// <param name="tooltip">The tooltip to update</param>
    /// <param name="button">The button of the cell type</param>
    /// <param name="cellType">The type to show info for</param>
    /// <param name="environmentalTolerances">The environment the cell is in</param>
    /// <param name="cellCount">How many of this cell are in the body plan</param>
    /// <param name="sizePenalty">The organism size penalty applied to this type</param>
    private void UpdateCellTypeTooltipAndWarning(CellTypeTooltip tooltip, CellTypeSelection button, CellType cellType,
        ResolvedMicrobeTolerances environmentalTolerances, int cellCount, float sizePenalty)
    {
        // Energy and compound balance calculations
        var balances = new Dictionary<Compound, CompoundBalance>();

        energyBalanceInfo = new EnergyBalanceInfoFull();
        energyBalanceInfo.SetupTrackingForRequiredCompounds();

        bool moving = organismStatisticsPanel.CalculateBalancesWhenMoving;

        var maximumMovementDirection =
            MicrobeInternalCalculations.MaximumSpeedDirection(cellType.ModifiableOrganelles);

        // Deliberately uses cell type specialization bonus without adjacency, because this is for editor cell type
        // tooltips. But the size penalty is included as it is the same for all cells and can make a big difference
        // to whether the cell type has enough ATP.
        var totalSpecializationBonus =
            MicrobeInternalCalculations.CalculateSpecializationBonus(cellType.ModifiableOrganelles, tempMemory3) *
            sizePenalty;

        // Compounds shared in the organism are made by all of its cells. Cell types not in the body plan (spores and
        // gametes) live on their own, so they can only use what they make themselves.
        SelfSupplyLimits typeSupplyLimits;
        if (cellTypeSupplyLimitGroups.TryGetValue(cellType, out var supplyGroup))
        {
            typeSupplyLimits =
                cellTypeSupplyLimits.GetForAmountType(organismStatisticsPanel.CompoundAmountType, supplyGroup);
        }
        else
        {
            MicrobeInternalCalculations.CalculateCellSupplyLimits(cellType.ModifiableOrganelles,
                cellType.MembraneType, totalSpecializationBonus, environmentalTolerances, moving, true,
                Editor.CurrentPatch.Biome, Editor.CurrentGame.GameWorld.WorldSettings, unplacedCellTypeSupplyLimits);

            typeSupplyLimits = unplacedCellTypeSupplyLimits.GetForAmountType(
                organismStatisticsPanel.CompoundAmountType, 0);
        }

        ProcessSystem.ComputeEnergyBalanceFull(cellType.ModifiableOrganelles, Editor.CurrentPatch.Biome,
            environmentalTolerances, totalSpecializationBonus, cellType.MembraneType, maximumMovementDirection,
            moving, true, Editor.CurrentGame.GameWorld.WorldSettings,
            organismStatisticsPanel.CompoundAmountType, typeSupplyLimits, null, energyBalanceInfo);

        AddCellTypeCompoundBalance(balances, cellType.ModifiableOrganelles, organismStatisticsPanel.BalanceDisplayType,
            organismStatisticsPanel.CompoundAmountType, Editor.CurrentPatch.Biome, energyBalanceInfo,
            environmentalTolerances, totalSpecializationBonus, typeSupplyLimits);

        tooltip.DisplayName = cellType.CellTypeName;
        tooltip.MutationPointCost = Math.Min(cellType.MPCost * Editor.CurrentGame.GameWorld.WorldSettings.MPMultiplier *
            Editor.MutationPointCostModifier, Constants.MAX_SINGLE_EDIT_MP_COST);

        tempCompoundSources.Clear();
        ProcessSystem.CalculateInputCompoundsNeededForOutputs(cellType.ModifiableOrganelles, Editor.CurrentPatch.Biome,
            environmentalTolerances, totalSpecializationBonus,
            organismStatisticsPanel.CompoundAmountType, true, typeSupplyLimits, tempCompoundSources);

        Editor.CurrentPatch.Biome.GetProducedCompoundsThatDependOnVarying(tempCompoundSources,
            compoundsThatDependOnDay);

        tooltip.DisplayCellTypeBalances(balances, compoundsThatDependOnDay);

        tooltip.UpdateATPBalance(energyBalanceInfo.TotalProduction, energyBalanceInfo.TotalConsumption);

        tooltip.UpdateHealthIndicator(MicrobeInternalCalculations.CalculateHealth(environmentalTolerances,
            cellType.MembraneType, cellType.MembraneRigidity));

        tooltip.UpdateStorageIndicator(MicrobeInternalCalculations.GetTotalNominalCapacity(
            cellType.ModifiableOrganelles, totalSpecializationBonus));

        tooltip.UpdateSpeedIndicator(MicrobeInternalCalculations.CalculateSpeed(cellType.ModifiableOrganelles,
            cellType.MembraneType, cellType.MembraneRigidity, cellType.IsBacteria, totalSpecializationBonus,
            false));

        tooltip.UpdateRotationSpeedIndicator(MicrobeInternalCalculations.CalculateRotationSpeed(
            cellType.ModifiableOrganelles, totalSpecializationBonus));

        tooltip.UpdateSizeIndicator(cellType.Organelles.Sum(o => o.Definition.HexCount));
        tooltip.UpdateDigestionSpeedIndicator(MicrobeInternalCalculations.CalculateTotalDigestionSpeed(
            cellType.ModifiableOrganelles, totalSpecializationBonus));

        button.ShowInsufficientATPWarning = energyBalanceInfo.TotalProduction < energyBalanceInfo.TotalConsumption;

        if (energyBalanceInfo.TotalConsumption > energyBalanceInfo.TotalProduction
            && cellCount > 0)
        {
            // This cell is present in the colony and has a negative energy balance
            hasNegativeATPCells = true;
        }
    }

    private void OnCellToPlaceSelected(string cellTypeName)
    {
        if (!cellTypeSelectionButtons.TryGetValue(cellTypeName, out _))
        {
            GD.PrintErr("Attempted to select an unknown cell type");
            return;
        }

        activeActionName = cellTypeName;

        OnCurrentActionChanged();
    }

    private void OnCurrentActionChanged()
    {
        var isActionNull = string.IsNullOrEmpty(activeActionName);

        // These buttons should only be enabled if a cell type is selected
        modifyTypeButton.Disabled = isActionNull;
        deleteTypeButton.Disabled = isActionNull;
        duplicateTypeButton.Disabled = isActionNull;

        CellTypeSelection? cellTypeButton = null;

        if (!isActionNull &&
            !cellTypeSelectionButtons.TryGetValue(activeActionName!, out cellTypeButton))
        {
            GD.PrintErr("Invalid active action for highlight update");
            return;
        }

        // Update the icon highlightings
        foreach (var element in cellTypeSelectionButtons.Values)
        {
            element.Selected = element == cellTypeButton;
        }
    }

    private void ClearSelectedAction()
    {
        activeActionName = null;
        OnCurrentActionChanged();

        // After clearing the selected cell, emit a signal to let the editor know
        EmitSignal(SignalName.OnCellTypeToEditSelected, default(Variant), false);
    }

    private void OnEnergyBalanceOptionsChanged()
    {
        CalculateEnergyAndCompoundBalance(GetCurrentCellsWithLatestTypes());

        UpdateCellTypesSecondaryInfo();

        UpdateFinishButtonWarningVisibility();
    }

    private void OnResourceLimitingModeChanged()
    {
        CalculateEnergyAndCompoundBalance(GetCurrentCellsWithLatestTypes());

        UpdateCellTypesSecondaryInfo();

        UpdateFinishButtonWarningVisibility();
    }

    private void OnCellsChanged()
    {
        if (UsesManualPlayerLayout)
            SynchronizeManualLayoutWithEditorCells();

        // Do before layout so that it can use cavity status
        RecalculateWrongGrowthOrderCells();

        if (layoutPreviewActive)
        {
            if (UsesManualPlayerLayout)
            {
                UpdateFullLayoutVisuals();
            }
            else
            {
                StartLayoutCalculation();
            }
        }
        else
        {
            UpdateAlreadyPlacedVisuals();
        }

        UpdateStats();

        UpdateArrow();

        UpdateFinishButtonWarningVisibility();

        UpdateGrowthOrderUI();

        OnTolerancesChanged(tolerancesEditor.CurrentTolerances);
        tolerancesEditor.OnDataTolerancesDependOnChanged();

        UpdateSpecializationDisplay();

        UpdateMassBuddingCellCountSlider();

        autoEvoPrediction.MarkDirty();
    }

    private void UpdateStats()
    {
        var latestTypes = GetCurrentCellsWithLatestTypes();

        if (storageValueBreakdown == null)
        {
            storageValueBreakdown = new StorageValueBreakdown();
        }
        else
        {
            storageValueBreakdown.Clear();
        }

        GetAdditionalCapacities(latestTypes, out _, storageValueBreakdown);
        organismStatisticsPanel.UpdateStorage(storageValueBreakdown);
        organismStatisticsPanel.UpdateSpeed(
            CellBodyPlanInternalCalculations.CalculateSpeed(latestTypes, SizeCostMultiplier));
        organismStatisticsPanel.UpdateRotationSpeed(
            CellBodyPlanInternalCalculations.CalculateRotationSpeed(latestTypes, SizeCostMultiplier));
        var (ammoniaCost, phosphatesCost) =
            CellBodyPlanInternalCalculations.CalculateOrganellesCost(latestTypes);
        organismStatisticsPanel.UpdateOrganellesCost(ammoniaCost, phosphatesCost);

        CalculateEnergyAndCompoundBalance(latestTypes);

        UpdateCellTypesSecondaryInfo();
    }

    /// <summary>
    ///   Calculates the energy balance and compound balance for a colony
    /// </summary>
    private void CalculateEnergyAndCompoundBalance(IReadOnlyList<HexWithData<CellTemplate>> cells,
        BiomeConditions? biome = null)
    {
        biome ??= Editor.CurrentPatch.Biome;

        bool moving = organismStatisticsPanel.CalculateBalancesWhenMoving;

        IBiomeConditions conditionsData = biome;

        if (organismStatisticsPanel.ResourceLimitingMode != ResourceLimitingMode.AllResources)
        {
            conditionsData = new BiomeResourceLimiterAdapter(organismStatisticsPanel.ResourceLimitingMode,
                conditionsData);
        }

        energyBalanceInfo = new EnergyBalanceInfoFull();
        energyBalanceInfo.SetupTrackingForRequiredCompounds();

        // Cells can't individually move in the body plan, so this probably makes sense
        var maximumMovementDirection =
            MicrobeInternalCalculations.MaximumSpeedDirection(
                GetEditedCellDataIfEdited(cells[0].Data!.ModifiableCellType).ModifiableOrganelles);

        var environmentalTolerances =
            MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(Editor.CalculateRawTolerances());

        tempCompoundSources.Clear();

        var sizePenalty = CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(cells, SizeCostMultiplier);

        // Compounds that the environment doesn't have are limited by how much the whole organism makes of them (as
        // cells share compounds)
        CellBodyPlanInternalCalculations.CalculateBodyPlanSupplyLimits(cells, environmentalTolerances, sizePenalty,
            moving, true, conditionsData, Editor.CurrentGame.GameWorld.WorldSettings, supplyLimits, supplyLimitGroups);

        var amountType = organismStatisticsPanel.CompoundAmountType;

        // At night the processes using stored compounds are not limited by how much is made, so the ATP equilibrium
        // needs its own energy balance with the night limits (max speed display doesn't use the energy balance)
        EnergyBalanceInfoFull? nightEnergyBalance = null;
        if (organismStatisticsPanel.BalanceDisplayType == BalanceDisplayType.EnergyEquilibrium)
            nightEnergyBalance = new EnergyBalanceInfoFull();

        cellEnergyWarnings.Clear();

        foreach (var hex in cells)
        {
            var specialization =
                MicrobeInternalCalculations.CalculateSpecializationBonus(hex.Data!.ModifiableOrganelles, tempMemory3);

            // This is the same total specialization the cell gets in gameplay when spawned as part of the organism
            // (cell type bonus, adjacency bonus and the organism size penalty)
            var totalSpecialization =
                CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(hex.Data, specialization, cells,
                    sizePenalty);

            var cellSupplyLimits = GetCellSupplyLimits(hex.Data.ModifiableCellType, amountType);

            ProcessSystem.ComputeEnergyBalanceFull(hex.Data.ModifiableOrganelles, conditionsData,
                environmentalTolerances, totalSpecialization, hex.Data.MembraneType,
                maximumMovementDirection, moving, true, Editor.CurrentGame.GameWorld.WorldSettings,
                amountType, cellSupplyLimits, null, energyBalanceInfo);

            if (nightEnergyBalance != null)
            {
                ProcessSystem.ComputeEnergyBalanceFull(hex.Data.ModifiableOrganelles, conditionsData,
                    environmentalTolerances, totalSpecialization, hex.Data.MembraneType,
                    maximumMovementDirection, moving, true, Editor.CurrentGame.GameWorld.WorldSettings,
                    CompoundAmountType.Minimum, GetCellSupplyLimits(hex.Data.ModifiableCellType,
                        CompoundAmountType.Minimum), null, nightEnergyBalance);
            }

            // The above adds to the whole organism's balance, so the balance of just this cell needs to be calculated
            // separately to be able to warn about individual cells.
            // The organism-wide movement direction above is in the first cell's local space, so it can miss the
            // movement organelles of differently rotated or built cells. Each cell's own direction is used here
            // instead to not hide the movement cost (this matches the cell type ATP warning).
            singleCellEnergyBalance.Clear();
            ProcessSystem.ComputeEnergyBalanceSimple(hex.Data.ModifiableOrganelles, conditionsData,
                environmentalTolerances, totalSpecialization, hex.Data.MembraneType,
                MicrobeInternalCalculations.MaximumSpeedDirection(hex.Data.ModifiableOrganelles), moving, true,
                Editor.CurrentGame.GameWorld.WorldSettings,
                amountType, cellSupplyLimits, null, singleCellEnergyBalance);

            cellEnergyWarnings[hex.Position] = GetEnergyWarningForCell(singleCellEnergyBalance);

            ProcessSystem.CalculateInputCompoundsNeededForOutputs(hex.Data.ModifiableOrganelles, conditionsData,
                environmentalTolerances, specialization,
                amountType, true, cellSupplyLimits, tempCompoundSources);
        }

        // Passing those variables by refs to the following functions to reuse them
        float nominalStorage = 0;
        Dictionary<Compound, float>? specificStorages = null;

        // This takes balanceType into account as well, https://github.com/Revolutionary-Games/Thrive/issues/2068
        var compoundBalanceData =
            CalculateCompoundBalanceWithMethod(organismStatisticsPanel.BalanceDisplayType,
                organismStatisticsPanel.CompoundAmountType,
                cells, conditionsData, energyBalanceInfo,
                ref specificStorages, ref nominalStorage, environmentalTolerances);

        conditionsData.GetProducedCompoundsThatDependOnVarying(tempCompoundSources, compoundsThatDependOnDay);

        UpdateCompoundBalances(compoundBalanceData, compoundsThatDependOnDay);

        // TODO: should this skip on being affected by the resource limited?
        // The night limits assume compounds made during the day are stored, so this shows how fast those are used
        var nightBalanceData = CalculateCompoundBalanceWithMethod(organismStatisticsPanel.BalanceDisplayType,
            CompoundAmountType.Minimum, cells, conditionsData, nightEnergyBalance ?? energyBalanceInfo,
            ref specificStorages, ref nominalStorage, environmentalTolerances);

        UpdateCompoundLastingTimes(compoundBalanceData, nightBalanceData, nominalStorage,
            specificStorages ?? throw new Exception("Special storages should have been calculated"),
            compoundsThatDependOnDay);

        // TODO: find out why this method used to take the cells parameter but now causes a warning so it is removed
        // HandleProcessList( cells, energyBalance, conditionsData);
        HandleProcessList(energyBalanceInfo, conditionsData, sizePenalty);

        UpdateCellEnergyWarningVisuals();
    }

    /// <summary>
    ///   Applies the latest <see cref="cellEnergyWarnings"/> to the displayed placed cells
    /// </summary>
    private void UpdateCellEnergyWarningVisuals()
    {
        // The full layout preview reuses the same models, but those don't match the placed cells, so the warnings are
        // only shown in the normal body plan view
        bool showWarnings = !layoutPreviewActive;
        int placedCellCount = editedMicrobeCells.Count;

        for (int i = 0; i < PlacedModels.Count; ++i)
        {
            if (PlacedModels[i].InstancedNode is not CellBillboard billboard)
                continue;

            var warning = CellBillboard.WarningFlashMode.None;

            // Placed models are in the same order as the placed cells (see UpdateAlreadyPlacedVisuals)
            if (showWarnings && i < placedCellCount)
                cellEnergyWarnings.TryGetValue(editedMicrobeCells[i].Position, out warning);

            billboard.WarningFlash = warning;
        }
    }

    private Dictionary<Compound, CompoundBalance> CalculateCompoundBalanceWithMethod(BalanceDisplayType calculationType,
        CompoundAmountType amountType,
        IReadOnlyList<HexWithData<CellTemplate>> cells, IBiomeConditions biome, EnergyBalanceInfoFull energyBalance,
        ref Dictionary<Compound, float>? specificStorages, ref float nominalStorage,
        in ResolvedMicrobeTolerances tolerances)
    {
        Dictionary<Compound, CompoundBalance> compoundBalanceData = new();

        var sizePenalty = CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(cells, SizeCostMultiplier);

        foreach (var cell in cells)
        {
            var organelles = GetEditedCellDataIfEdited(cell.Data!.ModifiableCellType).ModifiableOrganelles;
            var specialization =
                MicrobeInternalCalculations.CalculateSpecializationBonus(organelles, tempMemory3);

            var totalSpecialization =
                CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell.Data, specialization, cells,
                    sizePenalty);

            AddCellTypeCompoundBalance(compoundBalanceData, organelles, calculationType,
                amountType, biome, energyBalance, tolerances, totalSpecialization,
                GetCellSupplyLimits(cell.Data.ModifiableCellType, amountType));
        }

        specificStorages ??=
            CellBodyPlanInternalCalculations.GetTotalSpecificCapacity(cells, SizeCostMultiplier, out nominalStorage);

        return ProcessSystem.ComputeCompoundFillTimes(compoundBalanceData, nominalStorage, specificStorages);
    }

    private void AddCellTypeCompoundBalance(Dictionary<Compound, CompoundBalance> compoundBalanceData,
        IEnumerable<OrganelleTemplate> organelles, BalanceDisplayType calculationType, CompoundAmountType amountType,
        IBiomeConditions biome, EnergyBalanceInfoFull energyBalance, ResolvedMicrobeTolerances tolerances,
        float specializationFactor, SelfSupplyLimits cellSupplyLimits)
    {
        switch (calculationType)
        {
            case BalanceDisplayType.MaxSpeed:
                ProcessSystem.ComputeCompoundBalance(organelles, biome, tolerances, specializationFactor,
                    amountType, true, cellSupplyLimits, compoundBalanceData);
                break;
            case BalanceDisplayType.EnergyEquilibrium:
                ProcessSystem.ComputeCompoundBalanceAtEquilibrium(organelles, biome,
                    tolerances, specializationFactor, amountType, cellSupplyLimits, energyBalance,
                    compoundBalanceData);
                break;
            default:
                GD.PrintErr("Unknown compound balance type: ", organismStatisticsPanel.BalanceDisplayType);
                goto case BalanceDisplayType.EnergyEquilibrium;
        }
    }

    /// <summary>
    ///   Gets the self-supply limits of a cell (type) in the latest calculation of <see cref="supplyLimits"/>
    /// </summary>
    private SelfSupplyLimits GetCellSupplyLimits(CellType cellType, CompoundAmountType amountType)
    {
        if (supplyLimitGroups.TryGetValue(cellType, out var group))
            return supplyLimits.GetForAmountType(amountType, group);

        // Shouldn't happen, but if it does, at least the compounds shared by the organism are correct
        return supplyLimits.GetForAmountType(amountType);
    }

    /// <summary>
    ///   Calculates <see cref="cellTypeSupplyLimits"/> for the cell types placed in the body plan
    /// </summary>
    private void CalculateCellTypeSupplyLimits(IReadOnlyList<HexWithData<CellTemplate>> cells,
        in ResolvedMicrobeTolerances environmentalTolerances, float sizePenalty)
    {
        CellBodyPlanInternalCalculations.CalculateBodyPlanSupplyLimits(cells, environmentalTolerances, sizePenalty,
            organismStatisticsPanel.CalculateBalancesWhenMoving, true, Editor.CurrentPatch.Biome,
            Editor.CurrentGame.GameWorld.WorldSettings, cellTypeSupplyLimits, cellTypeSupplyLimitGroups);
    }

    private void UpdateCellTypesCounts()
    {
        cellTypesCount.Clear();

        foreach (var cell in editedMicrobeCells)
        {
            var type = GetEditedCellDataIfEdited(cell.Data!.ModifiableCellType);

            cellTypesCount.TryGetValue(type, out var count);
            cellTypesCount[type] = count + 1;
        }
    }

    /// <summary>
    ///   Recalculates cells that end up being disconnected because of their growth order.
    ///   Saves the results in <see cref="wrongGrowthOrderCells"/>
    /// </summary>
    private void RecalculateWrongGrowthOrderCells()
    {
        wrongGrowthOrderCells.Clear();

        if (layoutPreviewActive)
        {
            RecalculateFullLayoutGrowthOrderErrors();
            return;
        }

        // Reuse this work memory
        islandsWorkMemory1.Clear();

        foreach (var cell in growthOrderGUI.ApplyOrderingToItems(editedMicrobeCells.AsModifiable(), i => i.Data!))
        {
            islandsWorkMemory1.Add(cell.Position);

            if (islandsWorkMemory1.Count == 1)
                continue;

            bool hasNeighboor = false;

            foreach (var offset in Hex.HexNeighbourOffset.Values)
            {
                if (islandsWorkMemory1.Contains(cell.Position + offset))
                {
                    hasNeighboor = true;
                    break;
                }
            }

            if (!hasNeighboor)
            {
                wrongGrowthOrderCells.Add(cell.Position);
            }
        }
    }

    private bool FirstCellIsCavity()
    {
        return growthOrderGUI.ApplyOrderingToItems(editedMicrobeCells.AsModifiable(), c => c.Data!)
            .FirstOrDefault()?.Data?.IsCavity == true;
    }

    private void OnGrowthOrderChanged()
    {
        RefreshFullLayoutGrowthOrderIndices();
        RecalculateWrongGrowthOrderCells();

        if (layoutPreviewActive)
        {
            UpdateFullLayoutVisuals();
        }
        else
        {
            UpdateAlreadyPlacedVisuals();
        }

        UpdateGrowthOrderUI();

        UpdateFinishButtonWarningVisibility();

        autoEvoPrediction.MarkDirty();
    }

    /// <summary>
    ///   Centres target cell types, applies source growth order, and moves both target position representations to
    ///   the first cell's origin. Inputs must be non-empty, with valid templates referring to the target species'
    ///   types. Only target data is changed; prediction callers must supply independent copies.
    /// </summary>
    private void PrepareBodyPlanLayout(MulticellularSpecies targetSpecies,
        IndividualHexLayout<CellTemplate> targetLayout,
        IEnumerable<(HexWithData<CellTemplate> Source, HexWithData<CellTemplate> Target)> cells)
    {
        // Gameplay layout calculations require centred cell types. Editing deliberately defers this to preserve
        // action history, so predictions must perform the same preparation on their independent copies.
        targetSpecies.RepositionCellTypesToOrigin();

        // The picker recognises source template identities, not cloned targets. Materialise before clearing because
        // completion reads from and writes to the same layout, retaining its collection callbacks and cell objects.
        var orderedTargets = growthOrderGUI.ApplyOrderingToItems(cells, pair => pair.Source.Data!)
            .Select(pair => pair.Target).ToArray();
        targetLayout.Clear();

        foreach (var cell in orderedTargets)
        {
            targetLayout.AddFast(cell, hexTemporaryMemory, hexTemporaryMemory2);
        }

        var leaderPosition = targetLayout[0].Position;

        foreach (var cell in targetLayout.AsModifiable())
        {
            cell.Position -= leaderPosition;
            cell.Data!.Position -= leaderPosition;
        }
    }

    /// <summary>
    ///   This destroys and creates again entities to represent all the currently placed cells. Call this whenever
    ///   editedMicrobeCells-variable is changed.
    /// </summary>
    private void UpdateAlreadyPlacedVisuals()
    {
        editedMicrobeCells.GetIslandHexes(islandResults, islandsWorkMemory1, islandsWorkMemory2, islandsWorkMemory3);

        // Build the entities to show the current microbe
        IReadOnlyList<Hex> positionZeroList = [new(0, 0)];
        var firstCell = growthOrderGUI.ApplyOrderingToItems(editedMicrobeCells.AsModifiable(), c => c.Data!)
            .FirstOrDefault();
        int nextCell = 0;
        UpdateAlreadyPlacedHexes(editedMicrobeCells.AsModifiable().Select(o => (o.Position, positionZeroList,
                Editor.HexPlacedThisSession<HexWithData<CellTemplate>, MulticellularSpecies>(o))), islandResults,
            customiseMaterial: (position, material) =>
            {
                // Each cell is represented by a single hex, in the same order as editedMicrobeCells
                var cell = editedMicrobeCells[nextCell++];
                if (!cell.Data!.IsCavity)
                    return material;

                // Apply cavity material state as an override
                return material == islandMaterial || wrongGrowthOrderCells.Contains(position) ||
                    ReferenceEquals(cell, firstCell) ||
                    !CellBodyPlanInternalCalculations.HasEnoughCavityNeighbours(position, editedMicrobeCells) ?
                        invalidCavityMaterial :
                        cavityMaterial;
            });

        int nextFreeCell = 0;

        foreach (var hexWithData in editedMicrobeCells)
        {
            var pos = Hex.AxialToCartesian(hexWithData.Position) + microbeModelOffset;

            if (nextFreeCell >= PlacedModels.Count)
            {
                PlacedModels.Add(CreatePreviewModelHolder());
            }

            var modelHolder = PlacedModels[nextFreeCell++];

            ShowCellTypeInModelHolder(modelHolder, GetEditedCellDataIfEdited(hexWithData.Data!.ModifiableCellType), pos,
                hexWithData.Data!.Orientation);

            modelHolder.Visible = true;
        }

        while (nextFreeCell < PlacedModels.Count)
        {
            PlacedModels[PlacedModels.Count - 1].DetachAndQueueFree();
            PlacedModels.RemoveAt(PlacedModels.Count - 1);
        }

        UpdateCellEnergyWarningVisuals();
    }

    private void ShowCellTypeInModelHolder(SceneDisplayer modelHolder, CellType cell, Vector3 position, int orientation)
    {
        modelHolder.Transform = new Transform3D(Basis.Identity, position);

        var rotation = MathUtils.CreateRotationForOrganelle(1 * orientation);

        CellBillboard billboard;
        bool wasExisting = false;

        // Create a new billboard if one not already there for the displayer
        if (modelHolder.InstancedNode is CellBillboard existing)
        {
            billboard = existing;
            wasExisting = true;
        }
        else
        {
            billboard = (CellBillboard)billboardScene.Instantiate();
        }

        // Set look direction
        billboard.Transform = new Transform3D(new Basis(rotation), new Vector3(0, 0, 0));

        billboard.DisplayedCell = cell;

        if (forceUpdateCellGraphics && wasExisting)
        {
            billboard.NotifyCellTypeMayHaveChanged();
        }

        modelHolder.LoadFromAlreadyLoadedNode(billboard);

        // TODO: render priority setting for the cells? (similarly to how organelles are handled in the cell editor)
        // Alternatively maybe 0.01 of randomness in y-position would be fine?
    }

    private void OnSpeciesNameChanged(string newText)
    {
        newName = newText;
    }

    private void OnTypeDuplicateStartPressed()
    {
        if (string.IsNullOrEmpty(activeActionName))
            return;

        GUICommon.Instance.PlayButtonPressSound();

        var type = CellTypeFromName(activeActionName!);

        duplicateCellTypeName.Text = type.CellTypeName;

        // Make sure it's shown in red initially as it is a duplicate name
        OnNewCellTypeNameChanged(type.CellTypeName);

        duplicateCellTypeDialog.PopupCenteredShrink();

        // This isn't absolutely necessary but makes the dialog open a bit nicer in that the same thing stays focused
        // the entire time and doesn't change due to the focus grabber a tiny bit later
        duplicateCellTypeName.GrabFocusInOpeningPopup();
        duplicateCellTypeName.SelectAll();
        duplicateCellTypeName.CaretColumn = type.CellTypeName.Length;
    }

    private void OnNewCellTypeNameChanged(string newText)
    {
        var errorMessage = Editor.GetNewCellTypeNameValidationError(newText);
        duplicateCellTypeName.TooltipText = errorMessage ?? Localization.Translate("PLAYER_NAME_REQUIREMENTS");

        if (errorMessage != null)
        {
            GUICommon.MarkInputAsInvalid(duplicateCellTypeName);
        }
        else
        {
            GUICommon.MarkInputAsValid(duplicateCellTypeName);
        }
    }

    private void OnNewCellTextAccepted(string text)
    {
        // Prevent Enter from triggering another confirmation after the text submission.
        GetViewport().SetInputAsHandled();

        // Just to make sure the latest text is already available to us
        if (duplicateCellTypeName.Text != text)
            GD.PrintErr("Text not updated");

        OnNewCellTypeConfirmed();
    }

    private void OnNewCellTypeConfirmed()
    {
        var newTypeName = duplicateCellTypeName.Text;

        var errorMessage = Editor.GetNewCellTypeNameValidationError(newTypeName);
        if (errorMessage != null)
        {
            duplicateCellTypeName.TooltipText = errorMessage;
            GD.Print("Bad name for new cell type");
            ToolTipManager.Instance.ShowPopup(errorMessage, 2.5f);
            Editor.OnInvalidAction();
            return;
        }

        var type = CellTypeFromName(activeActionName!);

        // The player probably wants their latest edits to be in the duplicated cell type
        // TODO: store name of the original cell type this is cloned from to make MP comparisons easier?
        var newType = (CellType)GetEditedCellDataIfEdited(type).Clone();
        newType.CellTypeName = newTypeName;

        // Remember what this split from for better MP result calculations (as otherwise matching intermediate cell
        // types with minimum MP usage is very challenging)
        newType.SplitFromTypeName = type.CellTypeName;

        var data = new DuplicateDeleteCellTypeData(newType, false);
        var action = new SingleEditorAction<DuplicateDeleteCellTypeData>(DuplicateCellType, DeleteCellType, data);

        if (EnqueueAction(new CombinedEditorAction(action)))
        {
            if (Editor.TutorialState.Enabled)
            {
                Editor.TutorialState.SendEvent(TutorialEventType.MulticellularCellDuplicated,
                    new StringEventArgs(newTypeName), this);
            }
        }

        duplicateCellTypeDialog.Hide();
    }

    private void OnDeleteCellTypePressed()
    {
        if (string.IsNullOrEmpty(activeActionName))
            return;

        GUICommon.Instance.PlayButtonPressSound();

        // Apparently this works without needing to call GetEditedCellDataIfEdited here. But keep an eye out
        // for allowing deleting a used type problem.
        var type = CellTypeFromName(activeActionName!);

        // Disallow deleting a type in use currently
        if (editedMicrobeCells.AsModifiable().Any(c => ReferenceEquals(c.Data!.ModifiableCellType, type)))
        {
            GD.Print("Can't delete in use cell type");
            cannotDeleteInUseTypeDialog.PopupCenteredShrink();
            return;
        }

        var data = new DuplicateDeleteCellTypeData(type, true);
        var action = new SingleEditorAction<DuplicateDeleteCellTypeData>(DeleteCellType, DuplicateCellType, data);
        EnqueueAction(new CombinedEditorAction(action));
    }

    private void OnModifyCurrentCellTypePressed()
    {
        if (string.IsNullOrEmpty(activeActionName))
            return;

        GUICommon.Instance.PlayButtonPressSound();

        EmitSignal(SignalName.OnCellTypeToEditSelected, activeActionName, true);
    }

    private void RegenerateCellTypeIcon(CellType type)
    {
        var newType = GetEditedCellDataIfEdited(type);

        foreach (var entry in cellTypeSelectionButtons)
        {
            if (ReferenceEquals(entry.Value.CellType, newType) ||
                (ReferenceEquals(entry.Value.CellType, type) && ReferenceEquals(newType, type)))
            {
                // Updating existing
                entry.Value.ReportTypeChanged();
            }
            else if (ReferenceEquals(entry.Value.CellType, type))
            {
                // Button is seeing its first edit (and needs to transform to be for the edit type)
                GD.Print($"First edit of cell type {type.CellTypeName}");
                var control = entry.Value;
                control.CellType = newType;
                control.MPCost = Math.Min(newType.MPCost * Editor.CurrentGame.GameWorld.WorldSettings.MPMultiplier *
                    Editor.MutationPointCostModifier, Constants.MAX_SINGLE_EDIT_MP_COST);

                // Name shouldn't be able to change here

                // Also fix the tooltip
                var tooltip = ToolTipManager.Instance.GetToolTipIfExists<CellTypeTooltip>(newType.CellTypeName,
                    "cellTypes");

                tooltip?.MutationPointCost =
                    Math.Min(newType.MPCost * Editor.CurrentGame.GameWorld.WorldSettings.MPMultiplier *
                        Editor.MutationPointCostModifier, Constants.MAX_SINGLE_EDIT_MP_COST);

                control.ReportTypeChanged();
            }
        }
    }

    private void SetSelectionMenuTab(string tab)
    {
        var selection = (SelectionMenuTab)Enum.Parse(typeof(SelectionMenuTab), tab);

        if (selection == selectedSelectionMenuTab)
            return;

        GUICommon.Instance.PlayButtonPressSound();

        if (!BlockTabSwitchIfInProgressAction(CanCancelAction))
        {
            // Only Layout shows the full organism. The other tabs share the compact structure view.
            if ((selection == SelectionMenuTab.Layout) != (selectedSelectionMenuTab == SelectionMenuTab.Layout))
            {
                (CameraHeight, inactiveViewCameraHeight) = (inactiveViewCameraHeight, CameraHeight);
                UpdateCamera();
            }

            selectedSelectionMenuTab = selection;
            Editor.TutorialState.SendEvent(TutorialEventType.MulticellularBodyPlanEditorTabChanged,
                new StringEventArgs(tab), this);
        }

        ApplySelectionMenuTab();
    }

    private void ApplySelectionMenuTab()
    {
        bool shouldShowFullLayout = selectedSelectionMenuTab == SelectionMenuTab.Layout;
        if (shouldShowFullLayout && !layoutPreviewActive)
        {
            EnterFullLayoutPreview();
        }
        else if (!shouldShowFullLayout && layoutPreviewActive)
        {
            ExitFullLayoutPreview();
        }

        // Hide all
        structureTab.Hide();
        reproductionTab.Hide();
        behaviourEditor.Hide();
        growthOrderTab.Hide();
        toleranceTab.Hide();
        layoutTab.Hide();

        ShowGrowthOrder = selectedSelectionMenuTab is SelectionMenuTab.GrowthOrder or SelectionMenuTab.Layout;

        // Show selected
        switch (selectedSelectionMenuTab)
        {
            case SelectionMenuTab.Structure:
            {
                structureTab.Show();
                structureTabButton.ButtonPressed = true;
                break;
            }

            case SelectionMenuTab.Reproduction:
            {
                reproductionTab.Show();
                reproductionTabButton.ButtonPressed = true;
                break;
            }

            case SelectionMenuTab.Behaviour:
            {
                behaviourEditor.Show();
                behaviourTabButton.ButtonPressed = true;
                break;
            }

            case SelectionMenuTab.GrowthOrder:
            {
                growthOrderTab.Show();
                growthOrderTabButton.ButtonPressed = true;

                UpdateGrowthOrderUI();
                break;
            }

            case SelectionMenuTab.Tolerance:
            {
                toleranceTab.Show();
                tolerancesTabButton.ButtonPressed = true;
                break;
            }

            case SelectionMenuTab.Layout:
            {
                layoutTab.Show();
                layoutTabButton.ButtonPressed = true;
                break;
            }

            default:
                throw new Exception("Invalid selection menu tab");
        }
    }

    private bool ShouldCellTypeBeDisplayed(CellType cellType)
    {
        // Specialized cell types shouldn't be displayed outside the cell type pickers
        if (cellType.CellTypeName == SporeCellType?.CellTypeName)
            return false;

        if (cellType.CellTypeName == GameteACellType?.CellTypeName)
            return false;

        if (cellType.CellTypeName == GameteBCellType?.CellTypeName)
            return false;

        return true;
    }

    private CellType? GetSpecialCellType(SpecialCellArchetype archetype)
    {
        switch (archetype)
        {
            case SpecialCellArchetype.Spore:
                return SporeCellType;
            case SpecialCellArchetype.GameteA:
                return GameteACellType;
            case SpecialCellArchetype.GameteB:
                return GameteBCellType;
            default:
                throw new NotImplementedException($"Unimplemented special cell type: {archetype}");
        }
    }

    private void SetSpecialCellType(SpecialCellArchetype archetype, CellType? cellType)
    {
        switch (archetype)
        {
            case SpecialCellArchetype.Spore:
                SporeCellType = cellType;
                break;
            case SpecialCellArchetype.GameteA:
                GameteACellType = cellType;
                break;
            case SpecialCellArchetype.GameteB:
                GameteBCellType = cellType;
                break;
            default:
                throw new NotImplementedException($"Unimplemented special cell type: {archetype}");
        }
    }
}
