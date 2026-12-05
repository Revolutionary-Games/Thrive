using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

/// <content>
///   Implements the manual layout editing part of the editor. This is a separate file as this is a bit of a long new
///   functionality, so it is cleared to have it in a separate file.
/// </content>
public partial class CellBodyPlanEditorComponent
{
    /// <summary>
    ///   All positions in the full layout as last generated.
    /// </summary>
    private readonly HashSet<Hex> fullLayoutOccupied = [];

    /// <summary>
    ///   Positions in the full layout that have multiple things trying to be in them and are thus invalid.
    /// </summary>
    private readonly HashSet<Hex> fullLayoutInvalid = [];

    private readonly List<Hex> layoutCellHexesWorkMemory = [];
    private readonly List<Hex> layoutLocalCellHexesWorkMemory = [];

    /// <summary>
    ///   Identity mapping for the full layout to keep it consistent
    /// </summary>
    private readonly Dictionary<HexWithData<CellTemplate>, HexWithData<CellTemplate>> fullLayoutGrowthOrderSources =
        new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<HexWithData<CellTemplate>, int> fullLayoutGrowthOrderIndices =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    ///   The manual layout contains clones of the compact layout cells. Keep their source references separately from
    ///   the growth order bookkeeping, as the latter is also rebuilt for the automatic preview.
    /// </summary>
    private readonly Dictionary<HexWithData<CellTemplate>, HexWithData<CellTemplate>> manualLayoutSources =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    ///   Used as a fallback to map manual layouts with position and type data (when the above dictionary doesn't
    ///   give a match)
    /// </summary>
    private readonly Dictionary<HexWithData<CellTemplate>, (Hex Position, CellType Type)> manualLayoutSourceData =
        new(ReferenceEqualityComparer.Instance);

    private readonly HashSet<HexWithData<CellTemplate>> manualLayoutCellsWithBrokenExpectedAdjacencies =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    ///   Cache of missing adjacency pairs in the manual layout. This is used to display problem arrows.
    /// </summary>
    private readonly List<(HexWithData<CellTemplate> First, HexWithData<CellTemplate> Second)>
        manualLayoutMissingAdjacencyPairs = [];

    /// <summary>
    ///   Different cell types can have non-overlapping footprints around the same wrapper position, so the automatic
    ///   preview stores wrappers in a list and checks overlaps using the actual cell footprints.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This can be caused, for example, when a lot of edits have been done and layout shifts are extreme. So two
    ///     cells can have an overlap, but when applying the shift then they don't overlap any more.
    ///     This is why we need to store this as a list as otherwise we would get an error on inserting to this data
    ///     structure.
    ///   </para>
    /// </remarks>
    private List<HexWithData<CellTemplate>> fullLayoutPreview = [];

    /// <summary>
    ///   This is a list because manual editing must preserve invalid intermediate
    ///   states such as overlapping cells so that they can be displayed and fixed by the player.
    /// </summary>
    private List<HexWithData<CellTemplate>> manualFullLayout = [];

    /// <summary>
    ///   Persisted descriptors for the compact cells corresponding to <see cref="manualFullLayout"/>. These are
    ///   needed because the manual list can be reordered by moving cells, while the compact layout keeps its own
    ///   order.
    /// </summary>
    private List<CellTemplate>? savedManualLayoutSources;

    private Task<LayoutCalculationResult>? pendingLayoutCalculation;
    private bool layoutCalculationRequested;
    private bool layoutPreviewActive;
    private bool fullLayoutNeedsRefresh;
    private bool manualLayoutHasErrors;
    private bool fullLayoutHasOverlaps;
    private bool fullLayoutHasDisconnectedCells;
    private bool fullLayoutHasAdjacencyDisconnects;

    private IReadOnlyList<HexWithData<CellTemplate>> CurrentFullLayout =>
        UsesManualPlayerLayout ? manualFullLayout : fullLayoutPreview;

    private static LayoutCalculationResult CalculateFullLayout(IndividualHexLayout<CellTemplate> sourceLayout,
        IReadOnlyList<HexWithData<CellTemplate>> compactSources)
    {
        var result = new LayoutCalculationResult();
        var work1 = new List<Hex>();
        var work2 = new List<Hex>();
        var work3 = new HashSet<Hex>();
        var growthOrderSources = sourceLayout.AsModifiable().Select(cell => cell.Data!).ToList();

        var gameplay = new CellLayout<CellTemplate>();
        var editor = new IndividualHexLayout<CellTemplate>();
        MulticellularLayoutHelpers.UpdateGameplayLayout(gameplay, editor, sourceLayout, AlgorithmQuality.High,
            work1, work2, work3);

        // Not needed on the main thread, so this isn't copied at the moment
        // result.Gameplay = gameplay;

        result.GrowthOrderSources = growthOrderSources;
        result.CompactSources = compactSources;

        // Create the wrappers on the background thread
        var wrapped = result.Wrapped = new List<HexWithData<CellTemplate>>(gameplay.Count);
        foreach (var cell in gameplay)
        {
            var wrappedHex = new HexWithData<CellTemplate>(cell, cell.Position, cell.Orientation);
            wrapped.Add(wrappedHex);
        }

        // This is not actually required for now
        // result.Editor = editor;

        return result;
    }

    private void CopyLayout(IReadOnlyList<HexWithData<CellTemplate>> source,
        List<HexWithData<CellTemplate>> target)
    {
        var sourceCells = source.ToList();
        var sourceGrowthOrderSources = sourceCells
            .Select(cell => fullLayoutGrowthOrderSources.GetValueOrDefault(cell))
            .ToList();

        // A preview can outlive its compact sources while a replacement calculation is pending.
        if (sourceGrowthOrderSources.Any(cell => cell == null || !editedMicrobeCells.Contains(cell)))
            return;

        target.Clear();
        manualLayoutSources.Clear();
        manualLayoutSourceData.Clear();

        fullLayoutGrowthOrderSources.Clear();
        fullLayoutGrowthOrderIndices.Clear();

        for (int i = 0; i < sourceCells.Count; ++i)
        {
            var cell = sourceCells[i];
            var clone = (CellTemplate)cell.Data!.Clone();
            var copied = new HexWithData<CellTemplate>(clone, clone.Position, clone.Orientation);
            target.Add(copied);

            SetManualLayoutSource(copied, sourceGrowthOrderSources[i]!);
        }

        RebuildManualLayoutGrowthOrderSources();
    }

    private void RebuildFullLayoutGrowthOrderSources(IReadOnlyList<HexWithData<CellTemplate>> layout,
        LayoutCalculationResult calculation)
    {
        fullLayoutGrowthOrderSources.Clear();
        fullLayoutGrowthOrderIndices.Clear();

        var growthOrderIndices = new Dictionary<CellTemplate, int>(ReferenceEqualityComparer.Instance);
        var growthOrderTypeIndices = new Dictionary<CellType, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < calculation.GrowthOrderSources.Count; ++i)
        {
            var snapshot = calculation.GrowthOrderSources[i];
            growthOrderIndices[snapshot] = i;
            growthOrderTypeIndices[snapshot.ModifiableCellType] = i;
        }

        foreach (var cell in layout)
        {
            if (cell.Data != null &&
                (growthOrderIndices.TryGetValue(cell.Data, out var index) ||
                    growthOrderTypeIndices.TryGetValue(cell.Data.ModifiableCellType, out index)))
            {
                fullLayoutGrowthOrderSources[cell] = calculation.CompactSources[index];
            }
        }

        RefreshFullLayoutGrowthOrderIndices();
    }

    private bool LayoutCalculationSourcesAreValid(LayoutCalculationResult calculation)
    {
        return calculation.CompactSources.Count == editedMicrobeCells.Count &&
            calculation.CompactSources.All(cell => editedMicrobeCells.Contains(cell));
    }

    private void RefreshFullLayoutGrowthOrderIndices()
    {
        fullLayoutGrowthOrderIndices.Clear();
        var order = growthOrderGUI.GetCurrentOrder();
        foreach (var pair in fullLayoutGrowthOrderSources)
        {
            var index = -1;
            for (int i = 0; i < order.Count; ++i)
            {
                if (ReferenceEquals(order[i], pair.Value.Data))
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
                fullLayoutGrowthOrderIndices[pair.Key] = index;
        }
    }

    private void SetManualLayoutSource(HexWithData<CellTemplate> manualCell, HexWithData<CellTemplate> source)
    {
        manualLayoutSources[manualCell] = source;
        manualLayoutSourceData[manualCell] = (source.Position, source.Data!.ModifiableCellType);
    }

    private void RestoreManualLayoutMappings()
    {
        manualLayoutSources.Clear();
        manualLayoutSourceData.Clear();

        var sources = editedMicrobeCells.AsModifiable().ToList();
        var manualCells = manualFullLayout.ToList();

        if (savedManualLayoutSources is { Count: var sourceCount } && sourceCount == manualCells.Count)
        {
            var usedSources = new HashSet<HexWithData<CellTemplate>>(ReferenceEqualityComparer.Instance);
            bool restoredAllMappings = true;

            for (int i = 0; i < manualCells.Count; ++i)
            {
                var savedSource = savedManualLayoutSources[i];
                var source = sources.FirstOrDefault(candidate => !usedSources.Contains(candidate) &&
                    candidate.Position == savedSource.Position &&
                    ReferenceEquals(candidate.Data!.ModifiableCellType, savedSource.ModifiableCellType));

                if (source == null)
                {
                    restoredAllMappings = false;
                    break;
                }

                usedSources.Add(source);
                SetManualLayoutSource(manualCells[i], source);
            }

            if (restoredAllMappings)
            {
                RebuildManualLayoutGrowthOrderSources();
                savedManualLayoutSources = null;
                return;
            }

            manualLayoutSources.Clear();
            manualLayoutSourceData.Clear();
        }

        // Saves from before the explicit source mapping was added have no stable identity to restore. Their manual
        // layout was kept in growth order, so index matching remains the best compatibility fallback.
        for (int i = 0; i < manualCells.Count && i < sources.Count; ++i)
            SetManualLayoutSource(manualCells[i], sources[i]);

        RebuildManualLayoutGrowthOrderSources();
        savedManualLayoutSources = null;
    }

    private void RebuildManualLayoutGrowthOrderSources()
    {
        fullLayoutGrowthOrderSources.Clear();
        fullLayoutGrowthOrderIndices.Clear();

        var growthOrder = growthOrderGUI
            .ApplyOrderingToItems(editedMicrobeCells.AsModifiable(), i => i.Data!).Select(i => i.Data!).ToList();

        foreach (var pair in manualLayoutSources)
        {
            var index = growthOrder.IndexOf(pair.Value.Data!);
            if (index < 0)
                continue;

            fullLayoutGrowthOrderSources[pair.Key] = pair.Value;
            fullLayoutGrowthOrderIndices[pair.Key] = index;
        }
    }

    private bool ManualLayoutHasValidFirstCell()
    {
        RebuildManualLayoutGrowthOrderSources();
        if (manualFullLayout.Count != editedMicrobeCells.Count ||
            fullLayoutGrowthOrderIndices.Count != manualFullLayout.Count ||
            fullLayoutGrowthOrderIndices.Values.Distinct().Count() != manualFullLayout.Count)
        {
            return false;
        }

        var first = manualFullLayout.OrderBy(cell => fullLayoutGrowthOrderIndices[cell]).FirstOrDefault();
        return first?.Data != null && !first.Data.IsCavity;
    }

    /// <summary>
    ///   Rejects outdated snapshots immediately, before deferred cell updates or switching to manual layout can use
    ///   them.
    /// </summary>
    private void InvalidateCalculatedLayout()
    {
        fullLayoutPreview.Clear();
        if (pendingLayoutCalculation != null)
            layoutCalculationRequested = true;
    }

    /// <summary>
    ///   Starts a background task to calculate the full layout of the edited microbe cells. This is done in the
    ///   background as the calculation can take tens of seconds.
    /// </summary>
    private void StartLayoutCalculation()
    {
        if (pendingLayoutCalculation != null)
        {
            // The existing task uses an immutable snapshot. Remember that a newer layout is needed once it finishes.
            layoutCalculationRequested = true;
            return;
        }

        layoutCalculationRequested = false;

        // Clone the data on the main thread to prepare it for background processing
        var source = new IndividualHexLayout<CellTemplate>();
        var compactSources = growthOrderGUI.ApplyOrderingToItems(editedMicrobeCells.AsModifiable(), i => i.Data!)
            .ToList();
        foreach (var cell in compactSources)
        {
            var type = GetEditedCellDataIfEdited(cell.Data!.ModifiableCellType);

            // Unfortunately, we have to take a full clone here for safety
            var snapshot = new CellTemplate(type.Clone(true), cell.Position, cell.Orientation, cell.Data!.IsCavity);
            source.AddFast(new HexWithData<CellTemplate>(snapshot, snapshot.Position, snapshot.Orientation),
                hexTemporaryMemory, hexTemporaryMemory2);
        }

        layoutCalculationSpinner.Show();
        pendingLayoutCalculation = new Task<LayoutCalculationResult>(() => CalculateFullLayout(source, compactSources));
        TaskExecutor.Instance.AddTask(pendingLayoutCalculation);
    }

    private void SetFullLayoutPreview(List<HexWithData<CellTemplate>> wrappers)
    {
        fullLayoutPreview.Clear();

        // CellLayout stores the final cell templates directly. Keep the editor's wrappers without validating their
        // positions against each other, as cells can share a wrapper position without their footprints overlapping
        // (due to organelle shifts).
        fullLayoutPreview.AddRange(wrappers);
    }

    private void UpdateFullLayoutVisuals()
    {
        if (CurrentFullLayout.Count == 0)
        {
            manualLayoutHasErrors = false;
            fullLayoutHasOverlaps = false;
            fullLayoutHasDisconnectedCells = false;
            fullLayoutHasAdjacencyDisconnects = false;
            manualLayoutCellsWithBrokenExpectedAdjacencies.Clear();
            UpdateLayoutErrorDisplay();

            // When there is nothing to show (for example when the last cell was picked up to be moved), the
            // previously displayed graphics need to be cleared as well
            if (layoutPreviewActive)
                ClearFullLayoutGraphics();

            return;
        }

        fullLayoutOccupied.Clear();
        fullLayoutInvalid.Clear();
        fullLayoutHasOverlaps = false;
        fullLayoutHasDisconnectedCells = false;
        fullLayoutHasAdjacencyDisconnects = false;
        manualLayoutCellsWithBrokenExpectedAdjacencies.Clear();

        // Maps each position to a cell that exists there
        var cellHexes = new Dictionary<Hex, HexWithData<CellTemplate>>();

        // Positions inside each cell
        var cellPositions = new Dictionary<HexWithData<CellTemplate>, List<Hex>>();

        foreach (var cell in CurrentFullLayout)
        {
            var positions = GetFullCellPositionsGlobal(cell, UsesManualPlayerLayout).ToList();

            // Detect overlaps globally here
            foreach (var globalPosition in positions)
            {
                if (!cellHexes.TryAdd(globalPosition, cell))
                {
                    fullLayoutInvalid.Add(globalPosition);
                    fullLayoutHasOverlaps = true;
                }

                fullLayoutOccupied.Add(globalPosition);
            }

            // For the below loop, it assumes global positions per cell, so we updated them after the shift to have
            // global positions
            cellPositions[cell] = positions;
        }

        // A cell is invalid as a whole when it overlaps or has no neighbouring cell.
        foreach (var pair in cellPositions)
        {
            bool touchesAnotherCell = pair.Value.Any(position =>
                Hex.HexNeighbourOffset.Values.Any(offset =>
                    cellHexes.TryGetValue(position + offset, out var other) && !ReferenceEquals(other, pair.Key)));

            if (!touchesAnotherCell && CurrentFullLayout.Count > 1)
            {
                // Mark all hexes invalid of this cell
                fullLayoutInvalid.UnionWith(pair.Value);
                fullLayoutHasDisconnectedCells = true;
            }
        }

        // Next, check that cells still approximately follow the adjacencies as set in the main layout.
        if (UsesManualPlayerLayout)
        {
            foreach (var pair in cellPositions)
            {
                if (!HasEnoughExpectedAdjacencies(pair.Key, pair.Value))
                {
                    fullLayoutInvalid.UnionWith(pair.Value);
                    fullLayoutHasAdjacencyDisconnects = true;
                    manualLayoutCellsWithBrokenExpectedAdjacencies.Add(pair.Key);
                }
            }

            CacheMissingManualLayoutAdjacencyPairs(cellPositions);
        }

        manualLayoutHasErrors = fullLayoutInvalid.Count > 0;
        UpdateLayoutErrorDisplay();

        if (!layoutPreviewActive)
        {
            UpdateFinishButtonWarningVisibility();
            return;
        }

        RecalculateFullLayoutGrowthOrderErrors();

        // Update the display hexes.
        // Order doesn't really matter here, so just make it a list.
        var displayed = fullLayoutOccupied /*.OrderBy(h => h.Q).ThenBy(h => h.R) */.ToList();

        var cavityPositions = new HashSet<Hex>();
        var invalidCavityPositions = new HashSet<Hex>();
        foreach (var pair in cellPositions)
        {
            if (!pair.Key.Data!.IsCavity)
                continue;

            cavityPositions.UnionWith(pair.Value);
            if (fullLayoutGrowthOrderIndices.GetValueOrDefault(pair.Key, -1) == 0 ||
                wrongGrowthOrderCells.Contains(pair.Key.Position) || IsUnsupportedFullLayoutCavity(pair.Key))
            {
                invalidCavityPositions.UnionWith(pair.Value);
            }
        }

        // The layout can refresh in the cell-type editor, but the placed objects live in the shared editor world
        bool showLayout = Visible;

        // We use the invalid hexes as islands to mark them as invalid
        UpdateAlreadyPlacedHexes(displayed.Select(position => (position, (IReadOnlyList<Hex>)[new Hex(0, 0)], false)),
            fullLayoutInvalid.ToList(), !showLayout, (position, material) =>
            {
                if (!cavityPositions.Contains(position))
                    return material;

                return material == islandMaterial || invalidCavityPositions.Contains(position) ?
                    invalidCavityMaterial :
                    cavityMaterial;
            });

        // TODO: display all organelle models?
        int nextModel = 0;
        foreach (var cell in CurrentFullLayout)
        {
            if (nextModel >= PlacedModels.Count)
                PlacedModels.Add(CreatePreviewModelHolder());

            var model = PlacedModels[nextModel++];
            ShowCellTypeInModelHolder(model, GetEditedCellDataIfEdited(cell.Data!.ModifiableCellType),
                Hex.AxialToCartesian(cell.Position) + microbeModelOffset, cell.Orientation);
            model.Visible = showLayout;
        }

        while (nextModel < PlacedModels.Count)
        {
            PlacedModels[^1].DetachAndQueueFree();
            PlacedModels.RemoveAt(PlacedModels.Count - 1);
        }

        // Clear any energy warnings left on the models from the normal body plan view
        UpdateCellEnergyWarningVisuals();

        cellLayoutBorderDisplay.DisplayCellLayoutBorders(cellPositions.Keys.ToList(), UsesManualPlayerLayout,
            GetEditedCellDataIfEdited);
        hoveringCellBorderDisplay.HideBorders();
        hoveringCellBorderDisplay.ClearCellTypeCache();

        UpdateGrowthOrderNumbers();
        UpdateFinishButtonWarningVisibility();

        if (showLayout)
            UpdateArrow();
    }

    private void ClearFullLayoutGraphics()
    {
        fullLayoutOccupied.Clear();
        fullLayoutInvalid.Clear();

        UpdateAlreadyPlacedHexes([], []);

        while (PlacedModels.Count > 0)
        {
            PlacedModels[^1].DetachAndQueueFree();
            PlacedModels.RemoveAt(PlacedModels.Count - 1);
        }

        cellLayoutBorderDisplay.HideBorders();
        UpdateGrowthOrderNumbers();
    }

    private void UpdateLayoutErrorDisplay()
    {
        bool growthOrderHasErrors = UsesManualPlayerLayout && wrongGrowthOrderCells.Count > 0;
        layoutErrorLabel.Visible = manualLayoutHasErrors || growthOrderHasErrors;
        if (!manualLayoutHasErrors && !growthOrderHasErrors)
            return;

        string error;
        if (!manualLayoutHasErrors)
        {
            error = Localization.Translate("CELL_BODY_MANUAL_LAYOUT_ERROR_GROWTH_ORDER");
        }
        else
        {
            error = (fullLayoutHasOverlaps, fullLayoutHasDisconnectedCells, fullLayoutHasAdjacencyDisconnects) switch
            {
                (true, _, true) => Localization.Translate(
                    "CELL_BODY_MANUAL_LAYOUT_ERROR_OVERLAP_AND_ADJACENCY_DISCONNECT"),
                (_, _, true) => Localization.Translate("CELL_BODY_MANUAL_LAYOUT_ERROR_ADJACENCY_DISCONNECT"),
                (true, true, false) => Localization.Translate("CELL_BODY_MANUAL_LAYOUT_ERROR_OVERLAP_AND_DISCONNECT"),
                (true, false, false) => Localization.Translate("CELL_BODY_MANUAL_LAYOUT_ERROR_OVERLAP"),
                (false, true, false) => Localization.Translate("CELL_BODY_MANUAL_LAYOUT_ERROR_DISCONNECT"),
                _ => throw new InvalidOperationException("Manual layout has errors without a known error type"),
            };
        }

        layoutErrorLabel.Text = error;
    }

    private void RecalculateFullLayoutGrowthOrderErrors()
    {
        if (!UsesManualPlayerLayout)
        {
            // The automatic layout algorithm may place cells in an order that differs from the player's compact
            // growth order. Do not report that algorithm-internal difference as a player error.
            wrongGrowthOrderCells.Clear();
            UpdateLayoutErrorDisplay();
            return;
        }

        wrongGrowthOrderCells.Clear();

        // Just a single cell is always in the right order
        if (CurrentFullLayout.Count < 2)
        {
            UpdateLayoutErrorDisplay();
            return;
        }

        // Order by growth order index
        var orderedCells = CurrentFullLayout
            .OrderBy(cell => fullLayoutGrowthOrderIndices.GetValueOrDefault(cell, int.MaxValue))
            .ToList();

        // Then detect where cells are grown in the wrong order (i.e. no grown position before it)
        var grownPositions = new HashSet<Hex>();
        foreach (var cell in orderedCells)
        {
            var positions = GetFullCellPositionsGlobal(cell, UsesManualPlayerLayout);
            bool touchesEarlierCell = positions.Any(position => Hex.HexNeighbourOffset.Values.Any(offset =>
                grownPositions.Contains(position + offset)));

            if (grownPositions.Count > 0 && !touchesEarlierCell)
                wrongGrowthOrderCells.Add(cell.Position);

            grownPositions.UnionWith(positions);
        }

        UpdateLayoutErrorDisplay();
    }

    /// <summary>
    ///   Calculates global occupied hexes of the cell. And optionally shifts them. Note this returns a reference to
    ///   a temporary list.
    /// </summary>
    /// <param name="cell">Cell type</param>
    /// <param name="performOriginShift">True to perform origin shifting like happens upon exiting the editor</param>
    /// <returns>List of positions the cell occupies. This is only valid until the next call of this method!</returns>
    private List<Hex> GetFullCellPositionsGlobal(HexWithData<CellTemplate> cell, bool performOriginShift)
    {
        layoutCellHexesWorkMemory.Clear();
        var positions = layoutCellHexesWorkMemory;

        // We do a manual fetch of the organelle positions here so that we have the latest data if the type is
        // edited
        var type = GetEditedCellDataIfEdited(cell.Data!.ModifiableCellType);

        // The automatic layout is generated from the cell types' current, unshifted organelle positions. Applying
        // the origin shift there would therefore validate a different layout than the one generated. Manual layouts
        // need the shift because it is applied when the species leaves the editor.
        // So we only conditionally apply the origin shift.
        Hex originShift = performOriginShift ?
            MulticellularLayoutHelpers.CalculateExpectedLayoutShift(type.ModifiableOrganelles) :
            new Hex(0, 0);

        positions.Clear();

        // Then apply the origin shift
        foreach (var organelle in type.ModifiableOrganelles)
        {
            foreach (var organelleHex in organelle.Definition.GetRotatedHexes(organelle.Orientation))
            {
                // Here we calculate the global final positions
                var globalPosition = cell.Position +
                    Hex.RotateAxialNTimes(organelleHex + organelle.Position - originShift, cell.Orientation);

                positions.Add(globalPosition);
            }
        }

        return positions;
    }

    private List<Hex> GetFullCellPositionsLocal(CellType type)
    {
        layoutLocalCellHexesWorkMemory.Clear();
        var positions = layoutLocalCellHexesWorkMemory;

        foreach (var organelle in type.ModifiableOrganelles)
        {
            foreach (var organelleHex in organelle.Definition.GetRotatedHexes(organelle.Orientation))
            {
                var position = organelleHex + organelle.Position;
                positions.Add(position);
            }
        }

        // We have to run reposition to origin equivalent logic here! as otherwise the layout might not be valid
        // after applying edits
        Hex originShift = MulticellularLayoutHelpers.CalculateExpectedLayoutShift(type.ModifiableOrganelles);

        // Then apply the origin shift
        for (int i = 0; i < positions.Count; ++i)
        {
            positions[i] -= originShift;
        }

        return positions;
    }

    /// <summary>
    ///   Updates <see cref="manualFullLayout"/> so that it is ordered according to growth order
    ///   and fixes the root position to be at the origin (as this is assumed by colony logic in gameplay).
    /// </summary>
    private void ReorderManualLayoutToGrowthOrderAndFixRootPosition()
    {
        // Growth order doesn't matter with a single cell
        if (manualFullLayout.Count < 2)
            return;

        var ordered = manualFullLayout
            .OrderBy(cell => fullLayoutGrowthOrderIndices.GetValueOrDefault(cell, int.MaxValue))
            .ToList();
        var leaderPosition = ordered[0].Position;
        if (leaderPosition != new Hex(0, 0))
        {
            foreach (var cell in ordered)
            {
                cell.Position -= leaderPosition;
                cell.Data!.Position -= leaderPosition;
            }
        }

        manualFullLayout.Clear();
        manualFullLayout.AddRange(ordered);
    }

    private IEnumerable<(Vector3 Position, string Text, Color TextColor)> FullLayoutGrowthOrderFloatingNumbers()
    {
        var ordered = CurrentFullLayout
            .OrderBy(cell => fullLayoutGrowthOrderIndices.GetValueOrDefault(cell, int.MaxValue))
            .ToList();
        for (int i = 0; i < ordered.Count; ++i)
        {
            var cell = ordered[i];

            // Automatic layout's placement order is excluded from connectivity error detection.
            var textColor = GrowthOrderNumberColour(cell.Data!.IsCavity,
                (UsesManualPlayerLayout && wrongGrowthOrderCells.Contains(cell.Position)) ||
                (i == 0 && cell.Data.IsCavity) || IsUnsupportedFullLayoutCavity(cell));

            yield return (Hex.AxialToCartesian(cell.Position), (i + 1).ToString(), textColor);
        }
    }

    /// <summary>
    ///   Checks cavity support at the compact source position, as full layout cells have different positions and
    ///   footprints. The source mapping covers both automatic previews and manual layouts.
    /// </summary>
    private bool IsUnsupportedFullLayoutCavity(HexWithData<CellTemplate> cell)
    {
        return cell.Data!.IsCavity && fullLayoutGrowthOrderSources.TryGetValue(cell, out var source) &&
            !CellBodyPlanInternalCalculations.HasEnoughCavityNeighbours(source.Position, editedMicrobeCells);
    }

    private HexWithData<CellTemplate>? GetFullCellAt(Hex position)
    {
        // Later entries are newly added cells. When an invalid overlap exists, select the last one so the player can
        // move the cell that was just added instead of accidentally moving the root cell underneath it.
        for (int i = CurrentFullLayout.Count - 1; i >= 0; --i)
        {
            var cell = CurrentFullLayout[i];

            // It would be more efficient if this data was cached, but luckily, this is rarely called
            if (GetFullCellPositionsGlobal(cell, UsesManualPlayerLayout).Contains(position))
                return cell;
        }

        return null;
    }

    /// <summary>
    ///   Checks that a full layout move does not introduce an overlap for the moved cell and that it remains connected
    ///   to the rest of the layout. Other existing layout errors are allowed, so they can be fixed one at a time.
    /// </summary>
    /// <returns>True if the move is valid</returns>
    private bool IsFullLayoutMoveValid(Hex position, HexWithData<CellTemplate> moving)
    {
        var occupiedByOtherCells = new HashSet<Hex>();
        var otherCells = CurrentFullLayout.Where(cell => !ReferenceEquals(cell, moving)).ToList();

        // Create a temporary "layout" to test the move
        var oldPosition = moving.Position;
        moving.Position = position;
        moving.Data!.Position = position;
        List<Hex> movingPositions;

        try
        {
            foreach (var cell in otherCells)
            {
                foreach (var finalPosition in GetFullCellPositionsGlobal(cell, true))
                    occupiedByOtherCells.Add(finalPosition);
            }

            movingPositions = GetFullCellPositionsGlobal(moving, true);
        }
        finally
        {
            // Restore the move data we modified during the check
            moving.Position = oldPosition;
            moving.Data.Position = oldPosition;
        }

        // Existing overlaps are intentionally ignored. Only reject a destination if this move would make the moved
        // cell overlap another cell.
        if (movingPositions.Any(occupiedByOtherCells.Contains))
            return false;

        // A single-cell layout has no other cell it can touch.
        if (otherCells.Count == 0)
            return true;

        if (!movingPositions.Any(cellPosition => Hex.HexNeighbourOffset.Values.Any(offset =>
                occupiedByOtherCells.Contains(cellPosition + offset))))
        {
            // Not touching any neighbours
            return false;
        }

        // It's a bit too cumbersome to enforce adjacencies when trying to move, so this check is disabled.

        // return HasEnoughExpectedAdjacencies(moving, movingPositions);

        return true;
    }

    /// <summary>
    ///   Checks whether a cell retains enough of its statically expected compact-layout neighbours.
    /// </summary>
    private bool HasEnoughExpectedAdjacencies(HexWithData<CellTemplate> cell, IReadOnlyList<Hex> cellPositions)
    {
        int expectedAdjacencies = 0;
        int retainedAdjacencies = 0;

        foreach (var otherCell in CurrentFullLayout)
        {
            if (ReferenceEquals(cell, otherCell) || !AreExpectedManualLayoutNeighbours(cell, otherCell))
                continue;

            ++expectedAdjacencies;
            if (CellPositionsAreAdjacent(cellPositions, GetFullCellPositionsGlobal(otherCell, true)))
            {
                ++retainedAdjacencies;
            }
        }

        if (expectedAdjacencies == 0)
            return true;

        int requiredAdjacencies = Math.Max(Constants.MANUAL_LAYOUT_MINIMUM_RETAINED_CELL_ADJACENCIES,
            expectedAdjacencies - Constants.MANUAL_LAYOUT_MAX_IGNORED_CELL_ADJACENCIES);

        return retainedAdjacencies >= requiredAdjacencies;
    }

    private bool AreExpectedManualLayoutNeighbours(HexWithData<CellTemplate> first, HexWithData<CellTemplate> second)
    {
        if (!TryGetManualLayoutSourcePosition(first, out var firstSourcePosition) ||
            !TryGetManualLayoutSourcePosition(second, out var secondSourcePosition))
        {
            return false;
        }

        return firstSourcePosition.DistanceTo(secondSourcePosition) <= 1;
    }

    private bool TryGetManualLayoutSourcePosition(HexWithData<CellTemplate> cell, out Hex sourcePosition)
    {
        if (manualLayoutSources.TryGetValue(cell, out var source))
        {
            sourcePosition = source.Position;
            return true;
        }

        if (manualLayoutSourceData.TryGetValue(cell, out var sourceData))
        {
            sourcePosition = sourceData.Position;
            return true;
        }

        sourcePosition = default;
        return false;
    }

    private bool CellPositionsAreAdjacent(IReadOnlyList<Hex> firstCellPositions, IReadOnlyList<Hex> secondCellPositions)
    {
        int maximumDistance = Constants.MANUAL_LAYOUT_MAXIMUM_CELL_ADJACENCY_GAP + 1;

        return firstCellPositions.Any(firstPosition => secondCellPositions.Any(secondPosition =>
            firstPosition.DistanceTo(secondPosition) <= maximumDistance));
    }

    private void CacheMissingManualLayoutAdjacencyPairs(
        IReadOnlyDictionary<HexWithData<CellTemplate>, List<Hex>> cellPositions)
    {
        manualLayoutMissingAdjacencyPairs.Clear();

        var cells = manualFullLayout;
        for (int i = 0; i < cells.Count; ++i)
        {
            var cell = cells[i];
            for (int j = i + 1; j < cells.Count; ++j)
            {
                var otherCell = cells[j];
                if (AreExpectedManualLayoutNeighbours(cell, otherCell) &&
                    !CellPositionsAreAdjacent(cellPositions[cell], cellPositions[otherCell]) &&
                    (manualLayoutCellsWithBrokenExpectedAdjacencies.Contains(cell) ||
                        manualLayoutCellsWithBrokenExpectedAdjacencies.Contains(otherCell)))
                {
                    manualLayoutMissingAdjacencyPairs.Add((cell, otherCell));
                }
            }
        }
    }

    /// <summary>
    ///   Draws red links for expected contacts the current manual layout fails to preserve.
    /// </summary>
    private void DisplayManualLayoutAdjacencyErrors()
    {
        foreach (var pair in manualLayoutMissingAdjacencyPairs)
        {
            DisplayHexAdjacencyEffect(pair.First.Position, pair.Second.Position, string.Empty, Colors.Red);
        }
    }

    private void RenderFullLayoutMoveHover()
    {
        if (MovingPlacedHex == null)
            throw new InvalidOperationException("MovingPlacedHex is null");

        GetMouseHex(out int q, out int r);
        var moving = MovingPlacedHex;
        var type = GetEditedCellDataIfEdited(moving.Data!.ModifiableCellType);

        isPlacementProbablyValid = IsFullLayoutMoveValid(new Hex(q, r), moving);

        // These are rendered in local coordinates
        var positionsLocal = GetFullCellPositionsLocal(type)
            .Select(position => Hex.RotateAxialNTimes(position, moving.Orientation));
        RenderHoveredHex(q, r, positionsLocal, isPlacementProbablyValid, out _);

        var model = HoverModels[usedHoverModel++];
        ShowCellTypeInModelHolder(model, type, Hex.AxialToCartesian(new Hex(q, r)) + microbeModelOffset,
            moving.Orientation);
        model.Visible = true;

        hoveringCellBorderDisplay.DisplayHoveringCellBorder(MovingPlacedHex, new Hex(q, r), UsesManualPlayerLayout,
            GetEditedCellDataIfEdited);
    }

    private void ApplyManualMove(Hex position)
    {
        if (MovingPlacedHex == null || !IsFullLayoutMoveValid(position, MovingPlacedHex))
        {
            Editor.OnInvalidAction();
            return;
        }

        MovingPlacedHex.Position = position;
        MovingPlacedHex.Data!.Position = position;
        manualFullLayout.Add(MovingPlacedHex);
        MovingPlacedHex = null;
        UpdateFullLayoutVisuals();
        OnActionStatusChanged();
    }

    private void EnterFullLayoutPreview()
    {
        layoutPreviewActive = true;
        bool refreshRequested = fullLayoutNeedsRefresh;
        fullLayoutNeedsRefresh = false;
        fullLayoutOccupied.Clear();

        // Make the normal view invisible
        MouseHoverPositions = null;
        foreach (var hex in PlacedHexes)
        {
            hex.Visible = false;
        }

        foreach (var model in PlacedModels)
        {
            model.Visible = false;
        }

        if (UsesManualPlayerLayout && manualFullLayout.Count > 0)
        {
            if (refreshRequested)
                RefreshManualFullLayoutCellTypes();

            UpdateFullLayoutVisuals();
        }
        else
        {
            StartLayoutCalculation();
        }

        UpdateArrow();
    }

    private void RefreshManualFullLayoutCellTypes()
    {
        foreach (var cell in manualFullLayout)
        {
            var sourceTemplate = manualLayoutSources.TryGetValue(cell, out var source) ? source.Data! : cell.Data!;
            var type = GetEditedCellDataIfEdited(sourceTemplate.ModifiableCellType);
            cell.Data = new CellTemplate(type, cell.Position, cell.Orientation, sourceTemplate.IsCavity);
        }
    }

    private void ExitFullLayoutPreview()
    {
        layoutPreviewActive = false;
        MouseHoverPositions = null;
        manualLayoutHasErrors = false;
        UpdateAlreadyPlacedVisuals();
        RecalculateWrongGrowthOrderCells();
        UpdateGrowthOrderNumbers();
        UpdateArrow();

        cellLayoutBorderDisplay.HideBorders();
        cellLayoutBorderDisplay.ClearCellTypeCache();

        hoveringCellBorderDisplay.HideBorders();
        hoveringCellBorderDisplay.ClearCellTypeCache();
    }

    private void OnReapplyAutomaticLayoutPressed()
    {
        // Can't allow this when an action is in-progress as that breaks the GUI
        if (CanCancelAction)
        {
            OnActionBlockedWhileAnotherIsInProgress();

            GD.Print("Disallowing layout reset due to in-progress action");
            return;
        }

        manualFullLayout.Clear();
        manualLayoutMissingAdjacencyPairs.Clear();
        manualLayoutSources.Clear();
        manualLayoutSourceData.Clear();
        manualLayoutHasErrors = false;
        fullLayoutHasAdjacencyDisconnects = false;
        UpdateLayoutErrorDisplay();
        StartLayoutCalculation();
    }

    /// <summary>
    ///   Keeps the manual preview in sync with the compact editor layout. Newly added cells are deliberately placed at
    ///   the origin so that an overlap is visible and the player can resolve it manually.
    /// </summary>
    private void SynchronizeManualLayoutWithEditorCells()
    {
        var currentCells = new HashSet<HexWithData<CellTemplate>>(editedMicrobeCells.AsModifiable(),
            ReferenceEqualityComparer.Instance);

        var mappedSources = new HashSet<HexWithData<CellTemplate>>(ReferenceEqualityComparer.Instance);

        // A main-view rotation can replace the compact wrapper while keeping the cell at the same position. Restore
        // the old manual entry by its compact position and type before treating it as a newly added cell.
        foreach (var manualCell in manualFullLayout)
        {
            if (manualLayoutSources.TryGetValue(manualCell, out var source) && currentCells.Contains(source))
            {
                mappedSources.Add(source);
                manualCell.Orientation = source.Orientation;
                manualCell.Data!.Orientation = source.Orientation;
                manualCell.Data.IsCavity = source.Data!.IsCavity;
                continue;
            }

            if (!manualLayoutSourceData.TryGetValue(manualCell, out var oldSourceData))
                continue;

            var replacement = editedMicrobeCells.AsModifiable().FirstOrDefault(candidate =>
                !mappedSources.Contains(candidate) && candidate.Position == oldSourceData.Position &&
                ReferenceEquals(candidate.Data!.ModifiableCellType, oldSourceData.Type));

            if (replacement != null)
            {
                SetManualLayoutSource(manualCell, replacement);
                mappedSources.Add(replacement);
                manualCell.Orientation = replacement.Orientation;
                manualCell.Data!.Orientation = replacement.Orientation;
                manualCell.Data.IsCavity = replacement.Data!.IsCavity;
            }
        }

        foreach (var manualCell in manualFullLayout.ToList())
        {
            if (!manualLayoutSources.TryGetValue(manualCell, out var source) || !mappedSources.Contains(source))
            {
                // A compact cell is temporarily absent while a move action is in progress. Keep its manual entry and
                // source metadata so the replacement wrapper can be matched when the move finishes.
                if (MovingPlacedHex != null)
                    continue;

                manualFullLayout.Remove(manualCell);
                manualLayoutSources.Remove(manualCell);
                manualLayoutSourceData.Remove(manualCell);
            }
        }

        foreach (var source in editedMicrobeCells.AsModifiable())
        {
            if (mappedSources.Contains(source))
                continue;

            // Adding new cells to the layout at 0, 0 so that they need to be fixed manually
            var type = GetEditedCellDataIfEdited(source.Data!.ModifiableCellType);
            var clone = new CellTemplate(type, new Hex(0, 0), source.Orientation, source.Data!.IsCavity);
            var manualCell = new HexWithData<CellTemplate>(clone, clone.Position, clone.Orientation);
            manualFullLayout.Add(manualCell);
            SetManualLayoutSource(manualCell, source);
        }

        // Cell additions can happen while the manual layout preview is hidden. Rebuild the order mapping so newly
        // added cells have their own growth-order indices but keep the existing mappings while a cell is being moved
        // because its compact source is temporarily absent from editedMicrobeCells.
        if (MovingPlacedHex == null)
            RebuildManualLayoutGrowthOrderSources();
    }

    private sealed class LayoutCalculationResult
    {
        // public IndividualHexLayout<CellTemplate> Editor { get; set; } = null!;

        // public CellLayout<CellTemplate> Gameplay { get; set; } = null!;

        public IReadOnlyList<HexWithData<CellTemplate>> CompactSources { get; set; } = null!;
        public IReadOnlyList<CellTemplate> GrowthOrderSources { get; set; } = null!;
        public List<HexWithData<CellTemplate>> Wrapped { get; set; } = null!;
    }
}
