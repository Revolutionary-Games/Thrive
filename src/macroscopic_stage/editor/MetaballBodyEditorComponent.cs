using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SharedBase.Archive;

/// <summary>
///   Body plan editor component for making body plans from metaballs
/// </summary>
public partial class MetaballBodyEditorComponent :
    MetaballEditorComponentBase<MacroscopicEditor, CombinedEditorAction, EditorAction, MacroscopicMetaball>
{
    public const ushort SERIALIZATION_VERSION = 3;

    private readonly Dictionary<string, CellTypeSelection> cellTypeSelectionButtons = new();

#pragma warning disable CA2213

    // Selection menu tab selector buttons
    [Export]
    private Button structureTabButton = null!;

    [Export]
    private Button reproductionTabButton = null!;

    [Export]
    private Button behaviourTabButton = null!;

    [Export]
    private Button appearanceTabButton = null!;

    [Export]
    private Button tolerancesTabButton = null!;

    [Export]
    private PanelContainer structureTab = null!;

    [Export]
    private PanelContainer reproductionTab = null!;

    [Export]
    private PanelContainer appearanceTab = null!;

    [Export]
    private BehaviourEditorSubComponent behaviourEditor = null!;

    [Export]
    private TolerancesEditorSubComponent tolerancesEditor = null!;

    [Export]
    private PanelContainer toleranceTab = null!;

    [Export]
    private ToleranceWarningsPanel toleranceWarningsPanel = null!;

    [Export]
    private CollapsibleList cellTypeSelectionList = null!;

    [Export]
    private Button modifyTypeButton = null!;

    [Export]
    private Button deleteTypeButton = null!;

    [Export]
    private Button duplicateTypeButton = null!;

    [Export]
    private CustomWindow cannotDeleteInUseTypeDialog = null!;

    [Export]
    private UnusedCellTypePopup unusedCellTypePopup = null!;

    [Export]
    private CustomWindow duplicateCellTypeDialog = null!;

    [Export]
    private LineEdit duplicateCellTypeName = null!;

    private PackedScene cellTypeSelectionButtonScene = null!;

    private ButtonGroup cellTypeButtonGroup = new();

    [Export]
    private MetaballPopupMenu metaballPopupMenu = null!;

    [Export]
    private CustomConfirmationDialog cannotReduceBrainPowerPopup = null!;

    [Export]
    private MetaballEditorMoveTool moveTool = null!;

    [Export]
    private BaseButton moveToolButton = null!;

    [Export]
    private OptionButton creatureSkinTypeChoiceButton = null!;

    private PackedScene visualMetaballDisplayerScene = null!;

    private PackedScene structuralMetaballDisplayerScene = null!;
#pragma warning restore CA2213

    private string newName = "unset";

    /// <summary>
    ///   True, when visuals of already placed things need to be updated
    /// </summary>
    private bool metaballDisplayDataDirty = true;

    private bool refreshTolerancesWarnings = true;

    private SelectionMenuTab selectedSelectionMenuTab = SelectionMenuTab.Structure;
    private TransformTool selectedTransformTool = TransformTool.None;

    private MacroscopicMetaball? metaballSelectedForMoving;
    private List<MacroscopicMetaball> movingToolPreviewMetaballs = new();

    private CreatureSkinType skinType;

    [Signal]
    public delegate void OnCellTypeToEditSelectedEventHandler(string name, bool switchTab);

    public enum SelectionMenuTab
    {
        Structure,
        Reproduction,
        Behaviour,
        Appearance,
        Tolerance,
    }

    public enum TransformTool
    {
        None,
        Movement,
    }

    public CreatureSkinType SkinType
    {
        get => skinType;
        set
        {
            skinType = value;

            UpdateSkinTypeButton();

            UpdateAlreadyPlacedVisuals();
        }
    }

    public override bool HasIslands => editedMetaballs.GetMetaballsNotTouchingParents().Any();

    /// <summary>
    ///   When not null, this is used to retrieve updated visuals during editing a species rather than reading the
    ///   outdated data from the species object. This is the same approach as for
    ///   <see cref="CellBodyPlanEditorComponent"/>.
    /// </summary>
    public CellTypeEditsHolder? CellTypeVisualsOverride { get; set; }

    public TransformTool SelectedTransformTool
    {
        get => selectedTransformTool;
        set
        {
            if (selectedTransformTool == value)
                return;

            selectedTransformTool = value;

            moveToolButton.ButtonPressed = selectedTransformTool == TransformTool.Movement;

            if (selectedTransformTool == TransformTool.None)
            {
                HideTransformTools();
            }
            else
            {
                ClearSelectedAction();

                if (MovingPlacedMetaball != null)
                {
                    OnCurrentActionCanceled();
                }
            }
        }
    }

    protected override bool ForceHideHover => false;

    protected override bool VisualMetaballsLoading
    {
        get
        {
            if (visualMetaballDisplayer is MacroscopicConvolutionDisplayer macroscopicConvolutionDisplayer)
            {
                return macroscopicConvolutionDisplayer.Generating;
            }

            return false;
        }
    }

    public override void _Ready()
    {
        base._Ready();

        cellTypeSelectionButtonScene =
            GD.Load<PackedScene>("res://src/multicellular_stage/editor/CellTypeSelection.tscn");

        ApplySelectionMenuTab();

        RegisterTooltips();
    }

    public override void Init(MacroscopicEditor owningEditor, bool fresh)
    {
        base.Init(owningEditor, fresh);
        behaviourEditor.Init(owningEditor, fresh);
        tolerancesEditor.Init(owningEditor, fresh);

        if (!fresh)
        {
            UpdateGUIAfterLoadingSpecies();

            tolerancesEditor.OnEditorSpeciesSetup(Editor.EditedBaseSpecies);
        }

        UpdateCancelButtonVisibility();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (!Visible)
            return;

        var debugOverlays = DebugOverlays.Instance;

        if (debugOverlays.PerformanceMetricsVisible)
        {
            var roughCount = Editor.RootOfDynamicallySpawned.GetChildCount();
            debugOverlays.ReportEntities(roughCount);
        }

        if (metaballSelectedForMoving != null && moveTool.IsDragging)
        {
            var change = moveTool.GetDraggingPosition() - metaballSelectedForMoving.Position;

            foreach (var metaball in movingToolPreviewMetaballs)
            {
                RenderHighlightedMetaball(metaball.Position + change, null, metaball.ModifiableCellType, metaball.Size);
            }
        }

        if (metaballDisplayDataDirty)
        {
            OnMetaballsChanged();
            metaballDisplayDataDirty = false;
        }

        if (refreshTolerancesWarnings)
        {
            refreshTolerancesWarnings = false;

            // TODO: refresh ATP balance etc. if added to this editor

            CalculateAndDisplayToleranceWarnings();
        }

        // Show the ball that is about to be placed
        if ((activeActionName != null || MovingPlacedMetaball != null) && Editor.ShowHover && !PreviewMode)
        {
            GetMouseMetaball(out var position, out var parentMetaball);

            var effectiveSymmetry = Symmetry;

            CellType cellType;
            Vector3 size;

            if (MovingPlacedMetaball == null)
            {
                // Can place stuff at all?
                isPlacementProbablyValid = IsValidPlacement(position, parentMetaball);

                cellType = CellTypeFromName(activeActionName!);
                size = metaballSize;
            }
            else
            {
                isPlacementProbablyValid = IsMoveTargetValid(position, parentMetaball, MovingPlacedMetaball);

                cellType = MovingPlacedMetaball.ModifiableCellType;
                size = MovingPlacedMetaball.Size;

                if (!Settings.Instance.MoveOrganellesWithSymmetry)
                    effectiveSymmetry = HexEditorSymmetry.None;
            }

            RunWithSymmetry(size, position, parentMetaball,
                (finalPosition, finalParent) => RenderHighlightedMetaball(finalPosition, finalParent, cellType, size),
                effectiveSymmetry);
        }
    }

    public override void WritePropertiesToArchive(ISArchiveWriter writer)
    {
        writer.Write(SERIALIZATION_VERSION_META);
        base.WritePropertiesToArchive(writer);

        // TODO: this is untested as this part of the game disallows saving currently

        writer.WriteObjectProperties(behaviourEditor);
        writer.Write(newName);
        writer.Write((int)selectedSelectionMenuTab);

        writer.WriteObjectProperties(tolerancesEditor);

        writer.Write((int)skinType);
    }

    public override void ReadPropertiesFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION);

        base.ReadPropertiesFromArchive(reader, reader.ReadUInt16());

        reader.ReadObjectProperties(behaviourEditor);
        newName = reader.ReadString() ?? throw new NullArchiveObjectException();
        selectedSelectionMenuTab = (SelectionMenuTab)reader.ReadInt32();

        if (version >= 2)
        {
            reader.ReadObjectProperties(tolerancesEditor);
        }

        if (version >= 3)
        {
            skinType = (CreatureSkinType)reader.ReadInt32();
        }
    }

    public override void OnEditorSpeciesSetup(Species species)
    {
        UpdateCellTypeSelections();

        behaviourEditor.OnEditorSpeciesSetup(species);
        tolerancesEditor.OnEditorSpeciesSetup(species);

        var metaballMapping = new Dictionary<Metaball, MacroscopicMetaball>();

        foreach (var metaball in (MetaballLayout<MacroscopicMetaball>)Editor.EditedSpecies.ModifiableBodyLayout)
        {
            // Immediately start edits so that metaball colour changes can apply immediately
            // TODO: determine if it is a better idea to dynamically detect edits and then swap out all the old
            // references
            editedMetaballs.Add(metaball.Clone(metaballMapping,
                GetEditedCellDataIfEdited(metaball.ModifiableCellType, true)));
        }

        newName = species.FormattedName;

        UpdateGUIAfterLoadingSpecies();

        UpdateArrow(false);

        // Make sure initial tolerance warnings are shown
        OnTolerancesChanged(tolerancesEditor.CurrentTolerances);
    }

    public override void OnFinishEditing()
    {
        var editedSpecies = Editor.EditedSpecies;

        // Similarly to cell body plan editor, we are the primary component responsible for applying cell edits
        if (CellTypeVisualsOverride == null)
        {
            GD.PrintErr("Metaball body plan doesn't have visuals holder, so something went wrong and tissue type " +
                "edits won't be applied");
        }

        editedSpecies.ModifiableBodyLayout.Clear();

        var metaballMapping = new Dictionary<Metaball, MacroscopicMetaball>();

        // Make sure we process things with parents first
        // TODO: if the tree depth calculation is too expensive here, we'll need to cache the values in the metaball
        // objects
        foreach (var metaball in editedMetaballs.OrderBy(m => m.CalculateTreeDepth()))
        {
            editedSpecies.ModifiableBodyLayout.Add(metaball.Clone(metaballMapping,
                CellTypeVisualsOverride?.GetOriginalType(metaball.ModifiableCellType)));
        }

        // Apply type edits *after* the metaball layout so that the old mapping was still valid and reversed, the apply
        // call clears the mapping
        if (CellTypeVisualsOverride != null)
        {
            // Apply all queued cell type edits
            GD.Print("Applying tissue type edits to real cell data");
            CellTypeVisualsOverride.ApplyChanges();
        }

        editedSpecies.RepositionCellTypesToOrigin();

        Editor.EditedSpecies.SkinType = SkinType;

        var previousStage = editedSpecies.MacroscopicType;

        editedSpecies.OnEdited();

        // Make awakening an explicit step instead of automatic
        if (previousStage != editedSpecies.MacroscopicType &&
            editedSpecies.MacroscopicType == MacroscopicSpeciesType.Awakened)
        {
            GD.Print("Player is now eligible for awakening, preventing automatic move there");
            editedSpecies.KeepPlayerInAwareStage();
        }

        editedSpecies.UpdateNameIfValid(newName);

        behaviourEditor.OnFinishEditing();
        tolerancesEditor.OnFinishEditing();
    }

    public override bool CanFinishEditing(IEnumerable<EditorUserOverride> userOverrides)
    {
        var editorUserOverrides = userOverrides.ToList();
        if (!base.CanFinishEditing(editorUserOverrides))
            return false;

        foreach (var cellType in Editor.EditedSpecies.ModifiableCellTypes)
        {
            var editedCellType = GetEditedCellDataIfEdited(cellType);
            bool isUsed = false;

            foreach (var metaball in editedMetaballs)
            {
                if (ReferenceEquals(metaball.ModifiableCellType, editedCellType))
                {
                    isUsed = true;
                    break;
                }
            }

            if (isUsed)
                continue;

            // TODO: check reproduction types (will they exist for macroscopic?)

            unusedCellTypePopup.DisplayForCellType(editedCellType.CellTypeName);
            return false;
        }

        // TODO: hook this up once we have editing the creature scale in the editor
        var creatureScale = 1.0f;
        var newTypeWouldBe =
            MacroscopicSpecies.CalculateMacroscopicTypeFromLayout(editedMetaballs, creatureScale);

        // Disallow going backwards in stages
        if (newTypeWouldBe < Editor.EditedSpecies.MacroscopicType)
        {
            GD.Print("Reducing brain power would go back a stage, not allowing");
            cannotReduceBrainPowerPopup.PopupCenteredShrink();
            return false;
        }

        if (editorUserOverrides.Contains(EditorUserOverride.NotProducingEnoughATP))
            return true;

        // TODO: warning about not producing enough ATP if entire body plan would be negative

        return true;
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
    }

    public ToleranceResult CalculateRawTolerances(bool excludePositiveBuffs = false)
    {
        return MacroscopicEnvironmentalToleranceCalculations.CalculateTolerances(tolerancesEditor.CurrentTolerances,
            editedMetaballs, Editor.CurrentPatch.Biome, excludePositiveBuffs);
    }

    public void OnTissueTypeEdited(CellType changedType)
    {
        // TODO: check that undo/redo while in a different tab doesn't cause this to make unintended things visible
        UpdateAlreadyPlacedVisuals();

        UpdateCellTypeSelections();

        RegenerateCellTypeIcon(changedType);

        tolerancesEditor.OnDataTolerancesDependOnChanged();

        // TODO: do we want specialization in macroscopic?
    }

    [RunOnKeyDown("e_secondary")]
    public bool ShowMetaballOptions()
    {
        // Need to prevent this from running when not visible to not conflict in an editor with multiple tabs
        if (!Visible)
            return false;

        if (PreviewMode)
            return false;

        // Can't open the popup menu while moving something
        if (MovingPlacedMetaball != null)
        {
            Editor.OnActionBlockedWhileMoving();
            return true;
        }

        GetMouseMetaball(out _, out var metaball);

        var metaballs = new List<MacroscopicMetaball>();

        if (metaball != null)
            metaballs.Add(metaball);

        /*
        RunWithSymmetry(q, r, (symmetryQ, symmetryR, _) =>
        {
            var cell = editedMetaballs.GetElementAt(new Hex(symmetryQ, symmetryR));

            if (cell != null)
                metaballs.Add(cell);
        });*/

        if (metaballs.Count < 1)
            return true;

        ShowCellMenu(metaballs.Select(h => h).Distinct());
        return true;
    }

    [RunOnKeyDown("e_primary", Priority = 2)]
    public bool TryUseMetaballTransformTools()
    {
        if (selectedTransformTool == TransformTool.None)
        {
            return false;
        }

        if (!Visible)
            return true;

        if (PreviewMode)
            return false;

        metaballPopupMenu.Close();

        if (MovingPlacedMetaball != null || !string.IsNullOrEmpty(activeActionName))
        {
            throw new Exception("Tried to use a metaball transform tool while placing a metaball");
        }

        if (metaballSelectedForMoving != null)
        {
            if (moveTool.TryStartDragging(metaballSelectedForMoving.Parent!.Position,
                    metaballSelectedForMoving.Position, metaballSelectedForMoving.Radius
                    + metaballSelectedForMoving.Parent.Radius))
            {
                // Return false to prevent the input from being consumed
                return false;
            }

            // The player clicked away from the movement tool, so it should be hidden
            HideTransformTools();
        }

        GetMouseMetaball(out _, out var metaball);

        // The metaball needs to have a parent, otherwise there's nothing to move it around
        if (metaball?.Parent == null)
            return false;

        moveTool.InitializeDisplay(metaball.Parent.Position, metaball.Position);

        metaballSelectedForMoving = metaball;

        movingToolPreviewMetaballs.Clear();
        AddDescendantMetaballs(metaballSelectedForMoving, movingToolPreviewMetaballs);

        UpdateAlreadyPlacedVisuals();

        return true;
    }

    [RunOnKeyUp("e_primary", Priority = 3, RunWhilePaused = true)]
    public bool TryStopUsingTransformTools()
    {
        if (selectedTransformTool == TransformTool.None)
        {
            return false;
        }

        if (metaballSelectedForMoving == null)
        {
            return false;
        }

        if (!moveTool.IsDragging)
        {
            return false;
        }

        moveTool.StopDragging();

        if (PauseManager.Instance.Paused)
        {
            moveTool.InitializeDisplay(metaballSelectedForMoving.ModifiableParent!.Position,
                metaballSelectedForMoving.Position);
            return false;
        }

        var newPos = moveTool.GetDraggingPosition();

        if (metaballSelectedForMoving.Position.DistanceSquaredTo(newPos) < MathUtils.EPSILON)
        {
            return true;
        }

        var multiAction = GetMultiActionWithOccupancies([
            (newPos, (MacroscopicMetaball?)metaballSelectedForMoving.ModifiableParent),
        ], [metaballSelectedForMoving], true);

        if (Editor.MutationPoints < Editor.WhatWouldActionsCost(multiAction.Data))
        {
            CancelCurrentAction();
            Editor.OnInsufficientMP(true);

            // Revert the display to the actual state of the selected metaball
            moveTool.InitializeDisplay(metaballSelectedForMoving.ModifiableParent!.Position,
                metaballSelectedForMoving.Position);

            return true;
        }

        EnqueueAction(multiAction);

        return true;
    }

    public override void SetEditorWorldTabSpecificObjectVisibility(bool shown)
    {
        base.SetEditorWorldTabSpecificObjectVisibility(shown);

        if (!shown)
        {
            HideTransformTools();
        }
    }

    protected CellType CellTypeFromName(string name)
    {
        return Editor.EditedSpecies.ModifiableCellTypes.First(c => c.CellTypeName == name);
    }

    /*
    protected override void OnTranslationsChanged()
    {
        base.OnTranslationsChanged();

        // TODO: do we want specialization in macroscopic?
    }
    */

    protected override double CalculateCurrentActionCost()
    {
        if (activeActionName == null || !Editor.ShowHover)
            return 0;

        var cellType = CellTypeFromName(activeActionName);

        // TODO: seems like nothing implements setting this?
        if (MouseHoverPositions == null)
        {
            var costMultiplier = Editor.CurrentGame.GameWorld.WorldSettings.MPMultiplier;

            return Math.Min(Constants.METABALL_ADD_COST * costMultiplier, Constants.MAX_SINGLE_EDIT_MP_COST) *
                Symmetry.PositionCount();
        }

        var positions = MouseHoverPositions.ToList();

        // To match what the placed metaballs do, this also gets the edited type
        var cellTemplates = positions.Select(p => new MacroscopicMetaball(GetEditedCellDataIfEdited(cellType))
        {
            Position = p.Position,
            ModifiableParent = p.Parent,
        }).ToList();

        // TODO: it's extremely unlikely that metaballs would overlap exactly so we can probably remove the occupancy
        // check here
        CombinedEditorAction moveOccupancies;

        if (MovingPlacedMetaball == null)
        {
            moveOccupancies = GetMultiActionWithOccupancies(positions, cellTemplates, false);
        }
        else
        {
            moveOccupancies = GetMultiActionWithOccupancies(positions.Take(1).ToList(),
                [MovingPlacedMetaball], true);
        }

        return Editor.WhatWouldActionsCost(moveOccupancies.Data);
    }

    protected override void LoadScenes()
    {
        base.LoadScenes();

        visualMetaballDisplayerScene =
            GD.Load<PackedScene>("res://src/macroscopic_stage/MacroscopicConvolutionDisplayer.tscn");
        structuralMetaballDisplayerScene =
            GD.Load<PackedScene>("res://src/macroscopic_stage/MacroscopicMetaballDisplayer.tscn");
    }

    protected override MetaballLayout<MacroscopicMetaball> CreateLayout()
    {
        return new MetaballLayout<MacroscopicMetaball>(OnMetaballAdded, OnMetaballRemoved);
    }

    protected override IMetaballDisplayer<MacroscopicMetaball> CreateVisualMetaballDisplayer()
    {
        var displayer = visualMetaballDisplayerScene.Instantiate<MacroscopicConvolutionDisplayer>();
        Editor.RootOfDynamicallySpawned.AddChild(displayer);
        return displayer;
    }

    protected override IMetaballDisplayer<MacroscopicMetaball> CreateStructuralMetaballDisplayer()
    {
        var displayer = structuralMetaballDisplayerScene.Instantiate<MacroscopicMetaballDisplayer>();
        Editor.RootOfDynamicallySpawned.AddChild(displayer);
        return displayer;
    }

    protected override void PerformActiveAction()
    {
        var metaball = new MacroscopicMetaball(CellTypeFromName(
            activeActionName ?? throw new InvalidOperationException("no action active")));

        metaball.Size = metaballSize;

        bool added = AddMetaball(metaball);

        if (added)
        {
            // TODO: maybe a tutorial for this editor?
        }
    }

    protected override void PerformMove(Vector3 position, MacroscopicMetaball parent)
    {
        if (!MoveMetaball(MovingPlacedMetaball!, position, parent))
        {
            Editor.OnInvalidAction();
        }
    }

    protected override bool IsMoveTargetValid(Vector3 position, MacroscopicMetaball? parent,
        MacroscopicMetaball metaball)
    {
        return editedMetaballs.CanAdd(metaball);
    }

    protected override void OnCurrentActionCanceled()
    {
        editedMetaballs.Add(MovingPlacedMetaball!);
        MovingPlacedMetaball = null;
        base.OnCurrentActionCanceled();
    }

    protected override void OnMoveActionStarted()
    {
        editedMetaballs.Remove(MovingPlacedMetaball!);

        SelectedTransformTool = TransformTool.None;
    }

    protected override EditorAction? TryCreateMetaballRemoveAction(MacroscopicMetaball metaball,
        ref int alreadyDeleted)
    {
        // Dont allow deletion of last metaball
        if (editedMetaballs.Count - alreadyDeleted < 2)
            return null;

        // Don't allow root deletion (for now at least)
        if (metaball.Parent == null)
        {
            GD.Print("Preventing root metaball deletion");
            return null;
        }

        ++alreadyDeleted;
        return new SingleEditorAction<MetaballRemoveActionData<MacroscopicMetaball>>(DoMetaballRemoveAction,
            UndoMetaballRemoveAction,
            new MetaballRemoveActionData<MacroscopicMetaball>(metaball,
                MetaballRemoveActionData<MacroscopicMetaball>.CreateMovementActionForChildren(metaball,
                    editedMetaballs)));
    }

    protected override float CalculateEditorArrowZPosition()
    {
        // The calculation falls back to 0 if there are no metaballs found in the middle "column"
        var highestPointInMiddleRows = 0.0f;

        foreach (var metaball in editedMetaballs)
        {
            // Only consider the middle 3 rows
            if (metaball.Position.X is < -3 or > 3)
                continue;

            // Get the min z-axis (highest point in the editor)
            highestPointInMiddleRows = MathF.Min(highestPointInMiddleRows, metaball.Position.Z);
        }

        return highestPointInMiddleRows;
    }

    protected override void UpdateAlreadyPlacedVisuals()
    {
        if (!PreviewMode && structuralMetaballDisplayer is MacroscopicMetaballDisplayer macroscopicMetaballDisplayer)
        {
            macroscopicMetaballDisplayer.SetMetaballsToHighlight(movingToolPreviewMetaballs);
        }

        base.UpdateAlreadyPlacedVisuals();

        if (PreviewMode && visualMetaballDisplayer is MacroscopicConvolutionDisplayer displayer)
        {
            displayer.Texturize(editedMetaballs, skinType);
        }
    }

    private void UpdateGUIAfterLoadingSpecies()
    {
        GD.Print("Starting macroscopic editor with: ", editedMetaballs.Count, " metaballs in the species");

        SetSpeciesInfo(newName,
            behaviourEditor.Behaviour ?? throw new Exception("Editor doesn't have Behaviour setup"));

        SkinType = Editor.EditedSpecies.SkinType;
    }

    private void SetSpeciesInfo(string name, BehaviourDictionary behaviour)
    {
        componentBottomLeftButtons.SetNewName(name);

        // TODO: put this call in some better place (also in CellEditorComponent)
        behaviourEditor.UpdateAllBehaviouralSliders(behaviour);
    }

    private void ShowCellMenu(IEnumerable<MacroscopicMetaball> selectedMetaballs)
    {
        HideTransformTools();

        metaballPopupMenu.SelectedMetaballs = selectedMetaballs.ToList();
        metaballPopupMenu.GetActionPrice = Editor.WhatWouldActionsCost;

        // Root metaball cannot be moved or deleted for now as it will cause major problems
        if (metaballPopupMenu.SelectedMetaballs.Any(m => m.Parent == null))
        {
            // Disable totally as even *calculating* with the action to remove the root metaball causes invalid action
            // exceptions to be thrown
            metaballPopupMenu.ShowDeleteOption = false;
            metaballPopupMenu.EnableDeleteOption = false;
            metaballPopupMenu.EnableMoveOption = false;
        }
        else
        {
            metaballPopupMenu.EnableDeleteOption = editedMetaballs.Count > 1;
            metaballPopupMenu.ShowDeleteOption = true;
            metaballPopupMenu.EnableMoveOption = editedMetaballs.Count > 1;
        }

        metaballPopupMenu.ShowPopup = true;
    }

    /// <summary>
    ///   Gets the freshest, edited data of a cell type.
    /// </summary>
    /// <param name="cellType">Cell type to check</param>
    /// <param name="alwaysStart">
    ///   If true, then ensures an edit is started for the type so that the return value won't change if in the future
    ///   an edit starts
    /// </param>
    /// <returns>Either an edited copy or the original if no edits are done on the type yet</returns>
    private CellType GetEditedCellDataIfEdited(CellType cellType, bool alwaysStart = false)
    {
        if (CellTypeVisualsOverride == null)
        {
            GD.PrintErr("No cell type visual override set");
            return cellType;
        }

        if (alwaysStart)
            return CellTypeVisualsOverride.BeginOrContinueEdit(cellType);

        return CellTypeVisualsOverride.GetCellType(cellType);
    }

    private Vector3 FinalMetaballPosition(Vector3 position, MacroscopicMetaball parent, Vector3? size = null)
    {
        size ??= metaballSize;
        var direction = (position - parent.Position).Normalized();

        return parent.Position + direction * (parent.Radius + size.Value * 0.5f);
    }

    private void RenderHighlightedMetaball(Vector3 position, MacroscopicMetaball? parent, CellType cellToPlace,
        Vector3 size)
    {
        var metaball = new MacroscopicMetaball(GetEditedCellDataIfEdited(cellToPlace))
        {
            ModifiableParent = parent,
            Position = parent != null ? FinalMetaballPosition(position, parent, size) : position,
            Size = size,
        };

        if (hoverMetaballData.Count <= usedHoverMetaballIndex)
        {
            hoverMetaballData.Add(metaball);
            hoverMetaballsChanged = true;
        }
        else
        {
            var existing = hoverMetaballData[usedHoverMetaballIndex];

            if (!existing.Equals(metaball))
            {
                // TODO: should we reuse object instances when possible?
                hoverMetaballData[usedHoverMetaballIndex] = metaball;
                hoverMetaballsChanged = true;
            }
        }

        ++usedHoverMetaballIndex;
    }

    /// <summary>
    ///   Places a cell of the specified type under the cursor and also applies symmetry to place multiple
    /// </summary>
    /// <returns>True when at least one metaball got placed</returns>
    private bool AddMetaball(MacroscopicMetaball metaball)
    {
        GetMouseMetaball(out var position, out var parentMetaball);

        var placementActions = new List<EditorAction>();

        // For symmetrically placed cells keep track of where we already placed something
        var usedPositions = new HashSet<Vector3>();

        RunWithSymmetry(metaball.Size, position, parentMetaball,
            (symmetryPosition, symmetryParent) =>
            {
                if (symmetryParent == null)
                    return;

                if (usedPositions.Contains(symmetryPosition))
                {
                    // Duplicate with already placed
                    return;
                }

                var placed = CreatePlaceActionIfPossible(metaball.ModifiableCellType,
                    symmetryPosition, metaball.Size, symmetryParent);

                if (placed != null)
                {
                    placementActions.Add(placed);

                    usedPositions.Add(symmetryPosition);
                }
            });

        if (placementActions.Count < 1)
            return false;

        var multiAction = new CombinedEditorAction(placementActions);

        return EnqueueAction(multiAction);
    }

    /// <summary>
    ///   Helper for AddMetaball
    /// </summary>
    private EditorAction? CreatePlaceActionIfPossible(CellType cellType, Vector3 position, Vector3 size,
        MacroscopicMetaball parent)
    {
        // TODO: should this always get the edited data? That ensures further colour updates work but is a bit
        // inefficient (maybe)
        var metaball = new MacroscopicMetaball(GetEditedCellDataIfEdited(cellType, true))
        {
            Position = FinalMetaballPosition(position, parent, size),
            ModifiableParent = parent,
            Size = size,
        };

        if (!IsValidPlacement(metaball))
        {
            // Play Sound
            Editor.OnInvalidAction();
            return null;
        }

        return CreateAddCellAction(metaball, parent);
    }

    private bool IsValidPlacement(MacroscopicMetaball metaball)
    {
        return IsValidPlacement(metaball.Position, metaball.ModifiableParent);
    }

    private bool IsValidPlacement(Vector3 position, Metaball? parent)
    {
        // TODO: in the future we might want to prevent metaballs from overlapping too much, for now just check it has
        // a parent
        _ = position;

        return parent != null;
    }

    private EditorAction CreateAddCellAction(MacroscopicMetaball metaball, MacroscopicMetaball parent)
    {
        return new SingleEditorAction<MetaballPlacementActionData<MacroscopicMetaball>>(DoMetaballPlaceAction,
            UndoMetaballPlaceAction,
            new MetaballPlacementActionData<MacroscopicMetaball>(metaball)
            {
                Parent = parent,
            });
    }

    /// <summary>
    ///   See: <see cref="CellEditorComponent.GetOccupancies"/>
    /// </summary>
    private IEnumerable<
            (Vector3 Position, MacroscopicMetaball Metaball, MacroscopicMetaball? Parent, bool Occupied)>
        GetOccupancies(List<(Vector3 Position, MacroscopicMetaball? Parent)> metaballPositions,
            List<MacroscopicMetaball> metaballs)
    {
        var cellPositions =
            new List<
                (Vector3 Position, MacroscopicMetaball Metaball, MacroscopicMetaball? Parent, bool Occupied)>();

        for (var i = 0; i < metaballPositions.Count; ++i)
        {
            var (hex, orientation) = metaballPositions[i];
            var cell = metaballs[i];

            // TODO: find metaball that overlaps with the position too much
            // var oldCell = cellPositions.FirstOrDefault(p => p.Hex == hex);
            // bool occupied = oldCell != default;
            bool occupied = false;

            cellPositions.Add((hex, cell, orientation, occupied));
        }

        return cellPositions;
    }

    private CombinedEditorAction GetMultiActionWithOccupancies(
        List<(Vector3 Position, MacroscopicMetaball? Parent)> metaballPositions,
        List<MacroscopicMetaball> metaballs, bool moving)
    {
        var moveActionData = new List<EditorAction>();
        foreach (var (position, metaball, parent, occupied) in GetOccupancies(metaballPositions, metaballs))
        {
            EditorAction action;
            if (occupied)
            {
                // TODO: should this remove the existing ones?
                continue;
            }

            if (moving)
            {
                // If the metaball is moved to its descendant, then the move is much more complicated.
                // And currently not supported.
                if (parent != null && editedMetaballs.IsDescendantsOf(parent, metaball))
                {
                    GD.PrintErr("Logic for moving metaball to its descendant tree not implemented");
                    continue;
                }

                var childMoves =
                    MetaballMoveActionData<MacroscopicMetaball>.CreateMovementActionForChildren(metaball,
                        metaball.Position, position, editedMetaballs);

                var data = new MetaballMoveActionData<MacroscopicMetaball>(metaball, metaball.Position, position,
                    metaball.ModifiableParent, parent, childMoves);
                action = new SingleEditorAction<MetaballMoveActionData<MacroscopicMetaball>>(DoMetaballMoveAction,
                    UndoMetaballMoveAction, data);
            }
            else
            {
                action = new SingleEditorAction<MetaballPlacementActionData<MacroscopicMetaball>>(DoMetaballPlaceAction,
                    UndoMetaballPlaceAction,
                    new MetaballPlacementActionData<MacroscopicMetaball>(metaball, position, metaballSize, parent));
            }

            moveActionData.Add(action);
        }

        return new CombinedEditorAction(moveActionData);
    }

    private bool MoveMetaball(MacroscopicMetaball metaball, Vector3 newLocation, MacroscopicMetaball? newParent)
    {
        if (newParent != null)
            newLocation = FinalMetaballPosition(newLocation, newParent, metaball.Size);

        // Make sure placement is valid
        if (!IsMoveTargetValid(newLocation, newParent, metaball))
            return false;

        // For now moving to the descendant tree is not implement as it would be pretty tricky to get working correctly
        // This in effect prevents moving the root metaball (which is also prevented in the context popup)
        if (newParent != null && editedMetaballs.IsDescendantsOf(newParent, metaball))
        {
            ToolTipManager.Instance.ShowPopup(Localization.Translate("CANNOT_MOVE_METABALL_TO_DESCENDANT_TREE"),
                3.0f);
            return false;
        }

        var multiAction = GetMultiActionWithOccupancies([(newLocation, newParent)],
            [metaball], true);

        // Too low mutation points, cancel move
        if (Editor.MutationPoints < Editor.WhatWouldActionsCost(multiAction.Data))
        {
            CancelCurrentAction();
            Editor.OnInsufficientMP(false);
            return false;
        }

        EnqueueAction(multiAction);

        // It's assumed that the above enqueue can't fail, otherwise the reference to MovingPlacedMetaball may be
        // permanently lost (as the code that calls this assumes it's safe to set MovingPlacedMetaball to null
        // when we return true)
        return true;
    }

    private void OnMovePressed()
    {
        if (Settings.Instance.MoveOrganellesWithSymmetry.Value)
        {
            // Start moving the metaballs symmetrical to the clicked metaball.
            StartMetaballMoveWithSymmetry(metaballPopupMenu.GetSelectedThatAreStillValid(editedMetaballs));
        }
        else
        {
            StartMetaballMove(metaballPopupMenu.GetSelectedThatAreStillValid(editedMetaballs).FirstOrDefault());
        }
    }

    private void OnDeletePressed()
    {
        int alreadyDeleted = 0;
        var targets = metaballPopupMenu.GetSelectedThatAreStillValid(editedMetaballs)
            .Select(m => TryCreateMetaballRemoveAction(m, ref alreadyDeleted)).WhereNotNull().ToList();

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
        // Should be safe for us to try to signal to edit any kind of cell so this doesn't check if the cell is removed
        EmitSignal(SignalName.OnCellTypeToEditSelected,
            metaballPopupMenu.SelectedMetaballs.First().ModifiableCellType.CellTypeName, true);
    }

    /// <summary>
    ///   Sets up or updates the list of buttons to select cell types to place
    /// </summary>
    private void UpdateCellTypeSelections()
    {
        var costMultiplier = Editor.CurrentGame.GameWorld.WorldSettings.MPMultiplier;

        // Re-use / create more buttons to hold all the cell types
        foreach (var cellType in Editor.EditedSpecies.ModifiableCellTypes.OrderBy(t => t.CellTypeName,
                     StringComparer.Ordinal))
        {
            if (!cellTypeSelectionButtons.TryGetValue(cellType.CellTypeName, out var control))
            {
                // Need a new button
                control = cellTypeSelectionButtonScene.Instantiate<CellTypeSelection>();
                control.SelectionGroup = cellTypeButtonGroup;

                control.PartName = cellType.CellTypeName;
                control.CellType = GetEditedCellDataIfEdited(cellType);
                control.Name = cellType.CellTypeName;

                cellTypeSelectionList.AddItem(control);
                cellTypeSelectionButtons.Add(cellType.CellTypeName, control);

                control.Connect(MicrobePartSelection.SignalName.OnPartSelected,
                    new Callable(this, nameof(OnCellToPlaceSelected)));
            }

            control.MPCost = Math.Min(Constants.METABALL_ADD_COST * costMultiplier, Constants.MAX_SINGLE_EDIT_MP_COST);

            // TODO: remove this line after ATP balance calculations are implemented for this editor
            control.ShowInsufficientATPWarning = false;

            // TODO: tooltips for these (and remember to take MP multiplier into account)
        }

        bool clearSelection = false;

        // Delete no longer necessary buttons
        foreach (var key in cellTypeSelectionButtons.Keys.ToList())
        {
            if (Editor.EditedSpecies.ModifiableCellTypes.All(t => t.CellTypeName != key))
            {
                var control = cellTypeSelectionButtons[key];
                cellTypeSelectionButtons.Remove(key);

                control.DetachAndQueueFree();

                if (activeActionName == key)
                    clearSelection = true;
            }
        }

        if (clearSelection)
            ClearSelectedAction();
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
        // Enable the duplicate, delete, edit buttons for the cell type
        if (!string.IsNullOrEmpty(activeActionName))
        {
            modifyTypeButton.Disabled = false;
            deleteTypeButton.Disabled = false;
            duplicateTypeButton.Disabled = false;

            SelectedTransformTool = TransformTool.None;

            if (!cellTypeSelectionButtons.TryGetValue(activeActionName!, out var cellTypeButton))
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
        else
        {
            // Clear all highlights
            foreach (var element in cellTypeSelectionButtons.Values)
            {
                element.Selected = false;
            }
        }
    }

    private void ClearSelectedAction()
    {
        activeActionName = null;
        OnCurrentActionChanged();

        // Clear the edited cell type
        EmitSignal(SignalName.OnCellTypeToEditSelected, default(Variant), false);
    }

    /// <summary>
    ///   Hides transform tools, such as the movement rings. For now, that's the only transform tools there is.
    /// </summary>
    private void HideTransformTools()
    {
        metaballSelectedForMoving = null;
        moveTool.EndDisplay();
        movingToolPreviewMetaballs.Clear();
        UpdateAlreadyPlacedVisuals();
    }

    private void OnMetaballsChanged()
    {
        UpdateAlreadyPlacedVisuals();

        UpdateArrow();

        OnTolerancesChanged(tolerancesEditor.CurrentTolerances);
        tolerancesEditor.OnDataTolerancesDependOnChanged();

        // TODO: do we want specialization in macroscopic?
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
        newType.SplitFromTypeName = type.CellTypeName;

        var data = new DuplicateDeleteCellTypeData(newType, false);
        var action = new SingleEditorAction<DuplicateDeleteCellTypeData>(DuplicateCellType, DeleteCellType, data);
        EnqueueAction(new CombinedEditorAction(action));

        duplicateCellTypeDialog.Hide();
    }

    private void OnDeleteCellTypePressed()
    {
        if (string.IsNullOrEmpty(activeActionName))
            return;

        GUICommon.Instance.PlayButtonPressSound();

        var type = CellTypeFromName(activeActionName!);

        // Get the actual type we store to match with the created metaballs
        var placementType = GetEditedCellDataIfEdited(type);

        // Disallow deleting a type that is in use currently
        if (editedMetaballs.Any(c => ReferenceEquals(c.ModifiableCellType, placementType)))
        {
            GD.Print("Can't delete in use cell type");
            cannotDeleteInUseTypeDialog.PopupCenteredShrink();
            return;
        }

        var data = new DuplicateDeleteCellTypeData(type, true);
        var action = new SingleEditorAction<DuplicateDeleteCellTypeData>(DeleteCellType, DuplicateCellType, data);
        EnqueueAction(new CombinedEditorAction(action));
        UpdateCellTypeSelections();

        Editor.DirtyMutationPointsCache();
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

                // Need to update the tooltip if it has a type-specific cost in the future

                control.ReportTypeChanged();
            }
        }
    }

    private void AddDescendantMetaballs(MacroscopicMetaball from, List<MacroscopicMetaball> list)
    {
        // TODO: optimize this
        foreach (var metaball in editedMetaballs)
        {
            if (IsDescendantOf(metaball, from))
            {
                list.Add(metaball);
            }
        }
    }

    private bool IsDescendantOf(Metaball? metaball, Metaball of)
    {
        while (metaball != null)
        {
            if (ReferenceEquals(metaball, of))
                return true;

            metaball = metaball.ModifiableParent;
        }

        return false;
    }

    private void SetSelectionMenuTab(string tab)
    {
        var selection = (SelectionMenuTab)Enum.Parse(typeof(SelectionMenuTab), tab);

        if (selection == selectedSelectionMenuTab)
            return;

        GUICommon.Instance.PlayButtonPressSound();

        if (!BlockTabSwitchIfInProgressAction(CanCancelAction))
        {
            selectedSelectionMenuTab = selection;
        }

        ApplySelectionMenuTab();
    }

    private void ApplySelectionMenuTab()
    {
        // Hide all
        structureTab.Hide();
        reproductionTab.Hide();
        behaviourEditor.Hide();
        appearanceTab.Hide();
        toleranceTab.Hide();

        // Show selected
        switch (selectedSelectionMenuTab)
        {
            case SelectionMenuTab.Structure:
                {
                    structureTab.Show();
                    structureTabButton.ButtonPressed = true;
                    PreviewMode = false;
                    break;
                }

            case SelectionMenuTab.Reproduction:
                {
                    reproductionTab.Show();
                    reproductionTabButton.ButtonPressed = true;
                    PreviewMode = false;
                    break;
                }

            case SelectionMenuTab.Behaviour:
                {
                    behaviourEditor.Show();
                    behaviourTabButton.ButtonPressed = true;
                    PreviewMode = false;
                    break;
                }

            case SelectionMenuTab.Appearance:
                {
                    appearanceTab.Show();
                    appearanceTabButton.ButtonPressed = true;
                    PreviewMode = true;
                    break;
                }

            case SelectionMenuTab.Tolerance:
                {
                    toleranceTab.Show();
                    tolerancesTabButton.ButtonPressed = true;
                    PreviewMode = false;
                    break;
                }

            default:
                throw new Exception("Invalid selection menu tab");
        }

        if (PreviewMode)
        {
            HideTransformTools();
        }
    }
}
