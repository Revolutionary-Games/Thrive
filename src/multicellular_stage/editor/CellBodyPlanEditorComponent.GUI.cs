using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Systems;

/// <content>
///   The partial class containing GUI updating actions
/// </content>
public partial class CellBodyPlanEditorComponent
{
    private static Hex[] autoGrowthOrderCalculationNeighborOrder =
    [
        new(0, -1),
        new(-1, 0),
        new(1, -1),
        new(0, 1),
        new(1, 0),
        new(-1, 1),
    ];

    private readonly List<Label> activeToleranceWarnings = new();

    private readonly List<(bool FulFilled, string Description)> macroscopicConditionResults = new();

    private readonly StringBuilder macroscopicConditionResultsBuilder = new();

    private bool changingPlayerGameteTypeAutomatically;

    /// <summary>
    ///   When true, mass budding is automatically changing and no change actions are triggered.
    /// </summary>
    private bool loadingMassBuddingState;

    public void OnReproductionMethodSelected(int selectedOption)
    {
        var selectedMethod = ReproductionMethodIndexToValue(selectedOption);

        if (ReproductionMethod == selectedMethod)
            return;

        var action = new SingleEditorAction<MulticellularReproductionActionData>(DoReproductionMethodChangeAction,
            UndoReproductionMethodChangeAction,
            new MulticellularReproductionActionData(ReproductionMethod, selectedMethod));

        Editor.EnqueueAction(action);

        UpdateReproductionMethodChoice();
    }

    public void OnMassBuddingCellCountChanged(float count)
    {
        // The slider is refreshed whenever the body plan changes, including when a cell is placed or removed.
        // We want to suppress action history creation while another reproduction method is active.
        if (ReproductionMethod != MulticellularReproductionMethod.MassBudding)
            return;

        var newCellCount = (int)count;

        if (newCellCount == DesiredMassBuddingCellCount)
            return;

        var maxValue = massBuddingCellCountSlider.MaxValue;

        // Allow the desired value to be higher than max (to handle the case of cell removal)
        if (newCellCount == maxValue && DesiredMassBuddingCellCount > maxValue)
            return;

        if (loadingMassBuddingState)
        {
            var targetCount = Math.Clamp((int)count, Constants.MASS_BUDDING_MINIMUM_BUD_SIZE,
                editedMicrobeCells.Count);
            GD.Print("Mass budding count changing during loading to: " + targetCount);
            DesiredMassBuddingCellCount = targetCount;
            return;
        }

        var action = new SingleEditorAction<MassBuddingCellCountActionData>(DoMassBuddingCellCountChangeAction,
            UndoMassBuddingCellCountChangeAction,
            new MassBuddingCellCountActionData(DesiredMassBuddingCellCount, newCellCount, editedMicrobeCells.Count));

        Editor.EnqueueAction(action);

        UpdateMassBuddingCellCountSlider();
    }

    public void SendObjectsToTutorials(TutorialState tutorial, MulticellularEditorTutorialGUI gui)
    {
        _ = tutorial;

        gui.RightPanelScrollContainer = rightPanelScrollContainer;
        gui.MacroscopicRequirementsButton = macroscopicConditionsViewButton;
    }

    public override void NotifyFreebuild(bool freeBuilding)
    {
        base.NotifyFreebuild(freeBuilding);
        macroscopicConditionsViewButton.Visible = !freeBuilding;
    }

    protected override void OnTranslationsChanged()
    {
        base.OnTranslationsChanged();

        organismStatisticsPanel.OnTranslationsChanged();
        autoEvoPredictionPanel.OnTranslationsChanged();

        UpdateSpecializationDisplay();

        UpdateAnisogamyStateAndCost();
    }

    private static Color GrowthOrderNumberColour(bool isCavity, bool invalid)
    {
        if (isCavity)
        {
            // These are same colours as configured for the hex materials (at the time of writing)
            if (invalid)
                return new Color(0.651f, 0.149f, 0.502f);

            return new Color(0.651f, 0.302f, 0.851f);
        }

        if (invalid)
            return Colors.Red;

        return Colors.White;
    }

    private void ConfirmFinishEditingWithNegativeATPPressed()
    {
        if (OnFinish == null)
        {
            GD.PrintErr("Confirmed editing for cell body plan editor when finish callback is not set");
            return;
        }

        GUICommon.Instance.PlayButtonPressSound();

        ignoredEditorWarnings.Add(EditorUserOverride.NotProducingEnoughATP);
        OnFinish.Invoke(ignoredEditorWarnings);
    }

    /// <summary>
    ///   Updates the process list. TODO: make this only show a single cell type's processes and make the type
    ///   selectable.
    ///   https://github.com/Revolutionary-Games/Thrive/issues/5863
    /// </summary>
    private void HandleProcessList(EnergyBalanceInfoFull energyBalance, IBiomeConditions biome, float sizePenalty)
    {
        // TODO: this used to have an unused "cells" parameter so figure out why it was added and if it should have
        // done something

        // Empty list to later fill
        var processStatistics = new List<ProcessSpeedInformation>();

        var processes = new List<TweakedProcess>();

        UpdateCellTypesCounts();
        var newProcesses = new List<TweakedProcess>();
        foreach (var cellType in cellTypesCount)
        {
            newProcesses.Clear();

            ProcessSystem.ComputeActiveProcessList(cellType.Key.ModifiableOrganelles, ref newProcesses);

            var specialization =
                MicrobeInternalCalculations.CalculateSpecializationBonus(cellType.Key.ModifiableOrganelles,
                    tempMemory3) * sizePenalty;

            for (int i = 0; i < newProcesses.Count; ++i)
            {
                // Apply specialization here to approximate it in this editor
                newProcesses[i] = new TweakedProcess(newProcesses[i].Process,
                    newProcesses[i].Rate * cellType.Value * specialization)
                {
                    SpeedMultiplier = newProcesses[i].SpeedMultiplier,
                };
            }

            ProcessSystem.MergeProcessLists(processes, newProcesses);
        }

        float consumptionProductionRatio = energyBalance.TotalConsumption / energyBalance.TotalProduction;

        var environmentalTolerances =
            MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(Editor.CalculateRawTolerances());

        // The processes of all cells are combined, so the organism level limits are used
        var currentSupplyLimits = supplyLimits.GetForAmountType(CompoundAmountType.Current);

        foreach (var process in processes)
        {
            // This requires the inputs to be in the biome (or made by the organism itself) to give a realistic
            // prediction of how fast the processes *might* run once swimming around in the stage.
            // This uses just environmental factors as we put the specialization into the above loop.
            var singleProcess = ProcessSystem.CalculateProcessMaximumSpeed(process,
                environmentalTolerances.ProcessSpeedModifier, biome, CompoundAmountType.Current, currentSupplyLimits);

            // If produces more ATP than consumes, lower down production for inputs and for outputs,
            // otherwise use maximum production values (this matches the equilibrium display mode and what happens
            // in the game once exiting the editor)
            if (consumptionProductionRatio < 1.0f)
            {
                singleProcess.ScaleSpeed(consumptionProductionRatio, processSpeedWorkMemory);
            }

            processStatistics.Add(singleProcess);
        }

        organismStatisticsPanel.UpdateProcessList(processStatistics);
    }

    private void UpdateCompoundBalances(Dictionary<Compound, CompoundBalance> balances,
        HashSet<Compound> dayNightVaryingCompoundProductions)
    {
        var warningTime = Editor.CurrentGame.GameWorld.LightCycle.DayLengthRealtimeSeconds *
            Editor.CurrentGame.GameWorld.WorldSettings.DaytimeFraction;

        // Don't show warning when day/night is not enabled
        if (!Editor.CurrentGame.GameWorld.WorldSettings.DayNightCycleEnabled)
            warningTime = 10000000;

        organismStatisticsPanel.UpdateCompoundBalances(balances, dayNightVaryingCompoundProductions, warningTime);
    }

    private void UpdateCompoundLastingTimes(Dictionary<Compound, CompoundBalance> normalBalance,
        Dictionary<Compound, CompoundBalance> nightBalance, float nominalStorage,
        Dictionary<Compound, float> specificStorages, HashSet<Compound> compoundsThatWarnFillTime)
    {
        // TODO: Check if it's possible to move those calculations elsewhere to avoid duplication with
        // CellEditorComponent.UpdateCompoundLastingTimes
        float lightFraction = Editor.CurrentGame.GameWorld.WorldSettings.DaytimeFraction;

        var warningTime = Editor.CurrentGame.GameWorld.LightCycle.DayLengthRealtimeSeconds * (1 - lightFraction);

        var fillingUpTime = Editor.CurrentGame.GameWorld.LightCycle.DayLengthRealtimeSeconds * lightFraction;

        // Don't show warning when day/night is not enabled
        if (!Editor.CurrentGame.GameWorld.WorldSettings.DayNightCycleEnabled)
        {
            warningTime = 10000000;
            fillingUpTime = warningTime;
        }

        organismStatisticsPanel.UpdateCompoundLastingTimes(normalBalance, nightBalance, nominalStorage,
            specificStorages, warningTime, fillingUpTime, compoundsThatWarnFillTime);
    }

    private void UpdateGUIAfterLoadingSpecies(Species species)
    {
        GD.Print("Starting multicellular editor with: ", editedMicrobeCells.Count,
            " cells in the microbe");

        SetSpeciesInfo(newName,
            behaviourEditor.Behaviour ?? throw new Exception("Editor doesn't have Behaviour setup"));

        organismStatisticsPanel.UpdateGeneration(species.Generation);

        if (storageValueBreakdown == null)
        {
            storageValueBreakdown = new StorageValueBreakdown();
        }
        else
        {
            storageValueBreakdown.Clear();
        }

        GetAdditionalCapacities(editedMicrobeCells, out _, storageValueBreakdown);
        organismStatisticsPanel.UpdateStorage(storageValueBreakdown);

        organismStatisticsPanel.ApplyLightLevelSelection();

        UpdateReproductionMethodChoice();

        UpdateSpecialCellTypeDisplays();

        loadingMassBuddingState = true;
        try
        {
            UpdateMassBuddingCellCountSlider();
        }
        finally
        {
            loadingMassBuddingState = false;
        }

        UpdateCancelButtonVisibility();

        UpdateLayoutTabContent();
    }

    private void UpdateGrowthOrderUI()
    {
        if (selectedSelectionMenuTab == SelectionMenuTab.GrowthOrder)
        {
            growthOrderGUI.UpdateItems(
                growthOrderGUI.ApplyOrderingToItems(editedMicrobeCells.AsModifiable().Select(o => o.Data!)));
        }

        UpdateGrowthOrderNumbers();
    }

    private void OnResetGrowthOrderPressed()
    {
        growthOrderGUI.UpdateItems(editedMicrobeCells.AsModifiable().Select(o => o.Data!));

        UpdateGrowthOrderNumbers();
    }

    private void OnAutoCalculateGrowthOrderPressed()
    {
        var toAssign = new Queue<CellTemplate>();
        var unassigned = new Dictionary<Hex, CellTemplate>();

        foreach (var cell in growthOrderGUI.ApplyOrderingToItems(
                     editedMicrobeCells.AsModifiable().Select(a => a.Data!)))
        {
            if (toAssign.Count == 0)
            {
                // This sets the root of the growth order
                toAssign.Enqueue(cell);
                continue;
            }

            unassigned.Add(cell.Position, cell);
        }

        var finalOrder = new List<CellTemplate>();

        while (toAssign.Count > 0)
        {
            var current = toAssign.Dequeue();

            foreach (var neighbor in autoGrowthOrderCalculationNeighborOrder)
            {
                if (unassigned.ContainsKey(current.Position + neighbor))
                {
                    toAssign.Enqueue(unassigned[current.Position + neighbor]);
                    unassigned.Remove(current.Position + neighbor);
                }
            }

            finalOrder.Add(current);
        }

        // Cells that remain unassigned are disconnected from the rest of the body plan. Which means that there is no
        // valid growth order.
        foreach (var pair in unassigned)
        {
            finalOrder.Add(pair.Value);
        }

        growthOrderGUI.UpdateItems(finalOrder);

        UpdateGrowthOrderNumbers();
    }

    private void UpdateGrowthOrderNumbers()
    {
        if (!ShowGrowthOrder)
            return;

        UpdateFloatingLabelConfiguration(GrowthOrderFloatingNumbers());
    }

    private IEnumerable<(Vector3 Position, string Text, Color TextColor)> GrowthOrderFloatingNumbers()
    {
        if (layoutPreviewActive)
        {
            foreach (var label in FullLayoutGrowthOrderFloatingNumbers())
                yield return label;

            yield break;
        }

        var orderList = growthOrderGUI.GetCurrentOrder();
        var orderListCount = orderList.Count;

        var cells = editedMicrobeCells;
        var cellCount = cells.Count;

        for (int i = 0; i < cellCount; ++i)
        {
            var cell = cells[i];

            // TODO: fallback numbers if item not found?
            var order = -1;

            for (int j = 0; j < orderListCount; ++j)
            {
                if (ReferenceEquals(orderList[j], cell.Data!))
                {
                    // +1 to be user-readable numbers
                    order = j + 1;
                    break;
                }
            }

            var invalidCavity = cell.Data!.IsCavity && (order == 1 ||
                !CellBodyPlanInternalCalculations.HasEnoughCavityNeighbours(cell.Position, editedMicrobeCells));

            yield return (Hex.AxialToCartesian(cell.Position), order.ToString(),
                GrowthOrderNumberColour(cell.Data!.IsCavity,
                    wrongGrowthOrderCells.Contains(cell.Position) || invalidCavity));
        }
    }

    private void OnGrowthOrderCoordinatesToggled(bool show)
    {
        growthOrderGUI.ShowCoordinates = show;
    }

    private void CalculateAndDisplayToleranceWarnings()
    {
        // We exclude bonuses here so that the warnings display doesn't have a partial line about a debuff and then
        // inexplicably also a bonus percentage as that would be very confusing to see.
        var tolerances = CalculateRawTolerances(true);

        toleranceWarningsPanel.GenerateToleranceProblemList(tolerances,
            MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances),
            out bool areToleranceWarnings);

        toleranceWarningsPanel.Visible = areToleranceWarnings;

        if (areToleranceWarnings)
        {
            // Need to make sure the player is not locked out of the tab to address these
            tolerancesTabButton.Visible = true;
        }
    }

    private void OnTolerancesEditorChangedData()
    {
        OnTolerancesChanged(tolerancesEditor.CurrentTolerances);
    }

    private void UpdateSpecializationDisplay()
    {
        double totalSpecialization = 0;
        float maxSpecialization = -1;
        string mostSpecializedCellName = Localization.Translate("NONE");

        // Uses the same cells (with pending cell type edits applied) as the stats calculations so that the shown
        // values match each other
        var cells = GetCurrentCellsWithLatestTypes();

        var count = cells.Count;

        // The layout can be empty, for example while the last cell is picked up to be moved, so this avoids dividing
        // by zero below
        if (count == 0)
        {
            organismStatisticsPanel.UpdateCellBodyPlanSpecialization(1, 0, 1, mostSpecializedCellName);
            return;
        }

        for (int i = 0; i < count; ++i)
        {
            var cell = cells[i].Data!;
            var type = cell.ModifiableCellType;

            var specialization =
                MicrobeInternalCalculations.CalculateSpecializationBonus(type.ModifiableOrganelles, tempMemory3);
            var adjacencySpecialization =
                CellBodyPlanInternalCalculations.GetAdjacencySpecializationBonusFromBodyPlan(cell, cells);

            // The size penalty is intentionally not included here as it is shown separately (and the same way
            // as MulticellularSpecies.CalculateAverageSpecialization and the macroscopic conditions)
            totalSpecialization += specialization * adjacencySpecialization;

            if (specialization > maxSpecialization)
            {
                maxSpecialization = specialization;
                mostSpecializedCellName = type.CellTypeName;
            }
        }

        organismStatisticsPanel.UpdateCellBodyPlanSpecialization((float)(totalSpecialization / count), count,
            maxSpecialization, mostSpecializedCellName);

        var totalHexCount = CellBodyPlanInternalCalculations.CalculateTotalHexCount(cells);
        organismStatisticsPanel.UpdateSizePenalty(
            CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(totalHexCount, SizeCostMultiplier),
            totalHexCount);
    }

    private void UpdateReproductionMethodChoice()
    {
        reproductionMethodDropdown.Select(ReproductionMethodToIndex(ReproductionMethod));

        buddingReproductionSection.Visible = false;
        sporeReproductionSection.Visible = false;
        massBuddingReproductionSection.Visible = false;
        sexualReproductionSection.Visible = false;

        switch (ReproductionMethod)
        {
            case MulticellularReproductionMethod.Budding:
                buddingReproductionSection.Visible = true;
                break;
            case MulticellularReproductionMethod.Sporulation:
                sporeReproductionSection.Visible = true;
                break;
            case MulticellularReproductionMethod.MassBudding:
                massBuddingReproductionSection.Visible = true;
                break;
            case MulticellularReproductionMethod.SexualIsogamy:
            case MulticellularReproductionMethod.SexualAnisogamy:
                sexualReproductionSection.Visible = true;
                break;
        }
    }

    private void OnSpecialCellTypeEditClicked(int specialCellArchetype)
    {
        var cellArchetype = (SpecialCellArchetype)specialCellArchetype;

        var specialCell = GetSpecialCellType(cellArchetype);

        if (specialCell == null)
        {
            cellTypePickerPopup.UpdateCellTypeList(Editor.EditedSpecies.ModifiableCellTypes, GetEditedCellDataIfEdited,
                ShouldCellTypeBeDisplayed, OnBaseCellTypeForSpecialCellTypeSelected, cellArchetype);
            cellTypePickerPopup.PopupCenteredShrink();
        }
        else
        {
            EmitSignal(SignalName.OnCellTypeToEditSelected, specialCell.CellTypeName, true);
        }
    }

    private void OnBaseCellTypeForSpecialCellTypeSelected(string baseCellTypeName, int specialCellArchetype)
    {
        var cellArchetype = (SpecialCellArchetype)specialCellArchetype;

        var splitFrom = CellTypeFromName(baseCellTypeName);

        var cellType = (CellType)GetEditedCellDataIfEdited(splitFrom).Clone();

        switch (cellArchetype)
        {
            case SpecialCellArchetype.Spore:
                cellType.CellTypeName = Localization.Translate("DEFAULT_SPORE_CELL_TYPE_NAME");
                break;
            case SpecialCellArchetype.GameteA:
                cellType.CellTypeName = Localization.Translate("DEFAULT_GAMETE_CELL_TYPE_NAME");
                break;
            case SpecialCellArchetype.GameteB:
                cellType.CellTypeName = Localization.Translate("DEFAULT_GAMETE_B_CELL_TYPE_NAME");
                break;
            default:
                throw new NotImplementedException($"Unimplemented special cell type: {cellArchetype}");
        }

        cellType.SplitFromTypeName = splitFrom.CellTypeName;

        var specialCell = GetSpecialCellType(cellArchetype);

        var action = new SingleEditorAction<SpecialCellTypeChangeActionData>(DoSpecialCellChangeAction,
            UndoSpecialCellChangeAction, new SpecialCellTypeChangeActionData(specialCell, cellType, cellArchetype));

        Editor.EnqueueAction(action);

        specialCell = GetSpecialCellType(cellArchetype);

        if (specialCell != null)
        {
            EmitSignal(SignalName.OnCellTypeToEditSelected, specialCell.CellTypeName, true);
        }
    }

    private void OnSpecialCellTypeResetClicked(int specialCellArchetype)
    {
        var cellArchetype = (SpecialCellArchetype)specialCellArchetype;

        var specialCell = GetSpecialCellType(cellArchetype);

        if (specialCell == null)
            return;

        var action = new SingleEditorAction<SpecialCellTypeChangeActionData>(DoSpecialCellChangeAction,
            UndoSpecialCellChangeAction, new SpecialCellTypeChangeActionData(specialCell, null, cellArchetype));

        Editor.EnqueueAction(action);
    }

    private void UpdateSpecialCellTypeDisplays()
    {
        sporeCellTypeMakerButton.UpdateDisplayedCellType(GetEditedCellDataIfEditedAndNotNull(SporeCellType));

        gameteACellTypeMakerButton.UpdateDisplayedCellType(GetEditedCellDataIfEditedAndNotNull(GameteACellType));
        gameteBCellTypeMakerButton.UpdateDisplayedCellType(GetEditedCellDataIfEditedAndNotNull(GameteBCellType));
    }

    private void UpdateAnisogamyStateAndCost()
    {
        if (ReproductionMethod == MulticellularReproductionMethod.SexualAnisogamy)
        {
            sexualAnisogamyUpgradeButton.Visible = false;
            anisogamySettingsContainer.Visible = true;
            gameteSelectionALabel.Text = Localization.Translate("GAMETE_CELL_TYPE_A");
        }
        else
        {
            sexualAnisogamyUpgradeButton.Visible = true;
            sexualAnisogamyUpgradeButton.Text =
                Localization.Translate("SEXUAL_REPRODUCTION_UPGRADE_ANISOGAMY")
                    .FormatSafe(Math.Min(Constants.MAX_SINGLE_EDIT_MP_COST, Math.Round(
                        Constants.MULTICELLULAR_ANISOGAMY_UPGRADE_COST *
                        Editor.CurrentGame.GameWorld.WorldSettings.MPMultiplier * Editor.MutationPointCostModifier,
                        1)));

            anisogamySettingsContainer.Visible = false;
            gameteSelectionALabel.Text = Localization.Translate("GAMETE_CELL_TYPE");
        }

        // Update also the selected gamete type for the player
        UpdateSelectedPlayerGameteType();
    }

    private void UpdateSelectedPlayerGameteType()
    {
        changingPlayerGameteTypeAutomatically = true;
        try
        {
            // If not using sexual reproduction, select the default option
            if (ReproductionMethod is not MulticellularReproductionMethod.SexualIsogamy
                and not MulticellularReproductionMethod.SexualAnisogamy)
            {
                playerGameteSelectionA.ButtonPressed = true;
                return;
            }

            if (SelectedGameteTypeForPlayer is GameteType.A or GameteType.All)
            {
                playerGameteSelectionA.ButtonPressed = true;
                playerGameteSelectionB.ButtonPressed = false;
            }
            else
            {
                playerGameteSelectionB.ButtonPressed = true;
                playerGameteSelectionA.ButtonPressed = false;
            }
        }
        finally
        {
            changingPlayerGameteTypeAutomatically = false;
        }
    }

    private void UpdateToAnisogamy()
    {
        if (ReproductionMethod == MulticellularReproductionMethod.SexualAnisogamy)
            return;

        if (ReproductionMethod != MulticellularReproductionMethod.SexualIsogamy)
        {
            GD.PrintErr("Invalid reproduction method to upgrade to anisogamy to");
            return;
        }

        GUICommon.Instance.PlayButtonPressSound();

        var action = new SingleEditorAction<MulticellularReproductionActionData>(DoReproductionMethodChangeAction,
            UndoReproductionMethodChangeAction,
            new MulticellularReproductionActionData(ReproductionMethod,
                MulticellularReproductionMethod.SexualAnisogamy));

        Editor.EnqueueAction(action);

        UpdateAnisogamyStateAndCost();
    }

    private void OnPlayerSetGameteA(bool pressed)
    {
        if (!pressed)
            return;

        if (SelectedGameteTypeForPlayer == GameteType.A)
            return;

        GUICommon.Instance.PlayButtonPressSound();
        SelectedGameteTypeForPlayer = GameteType.A;
        autoEvoPrediction.MarkDirty();
    }

    private void OnPlayerSetGameteB(bool pressed)
    {
        if (!pressed)
            return;

        if (SelectedGameteTypeForPlayer == GameteType.B)
            return;

        GUICommon.Instance.PlayButtonPressSound();
        SelectedGameteTypeForPlayer = GameteType.B;
        autoEvoPrediction.MarkDirty();
    }

    private void UpdateMassBuddingCellCountSlider()
    {
        var maxBudSize = CellBodyPlanInternalCalculations.MaxBudSize(editedMicrobeCells.Count);
        var minBudSize = Math.Min(Constants.MASS_BUDDING_MINIMUM_BUD_SIZE, maxBudSize);

        var clampedBudSize = Math.Max(minBudSize, Math.Min(DesiredMassBuddingCellCount, maxBudSize));

        massBuddingCellCountSlider.MinValue = minBudSize;
        massBuddingCellCountSlider.MaxValue = maxBudSize;
        massBuddingCellCountSlider.SetValueNoSignal(clampedBudSize);

        massBuddingCellCountLabel.Text = clampedBudSize.ToString();
    }

    private int ReproductionMethodToIndex(MulticellularReproductionMethod reproductionMethod)
    {
        switch (reproductionMethod)
        {
            case MulticellularReproductionMethod.Budding:
                return 0;
            case MulticellularReproductionMethod.Sporulation:
                return 2;
            case MulticellularReproductionMethod.MassBudding:
                return 1;
            case MulticellularReproductionMethod.SexualIsogamy or MulticellularReproductionMethod.SexualAnisogamy:
                return 3;
            default:
                throw new Exception($"Invalid reproduction mode: {reproductionMethod}");
        }
    }

    private MulticellularReproductionMethod ReproductionMethodIndexToValue(int index)
    {
        switch (index)
        {
            case 0:
                return MulticellularReproductionMethod.Budding;
            case 1:
                return MulticellularReproductionMethod.MassBudding;
            case 2:
                return MulticellularReproductionMethod.Sporulation;
            case 3:
                return MulticellularReproductionMethod.SexualIsogamy;
            default:
                throw new Exception($"Invalid reproduction mode index: {index}");
        }
    }

    private void OnCellCavityToggled(bool isCavity)
    {
        var targets = cellPopupMenu.SelectedCells.Select(cell =>
        {
            if (editedMicrobeCells.Contains(cell))
                return cell;

            if (manualLayoutSources.TryGetValue(cell, out var source))
                return editedMicrobeCells.Contains(source) ? source : null;

            if (fullLayoutGrowthOrderSources.TryGetValue(cell, out source))
                return editedMicrobeCells.Contains(source) ? source : null;

            return null;
        }).Where(c => c != null && c.Data!.IsCavity != isCavity).Distinct().ToList();

        if (targets.Count == 0)
            return;

        var actions = targets.Select(cell => (EditorAction)new SingleEditorAction<CellCavityActionData>(
            DoCellCavityAction, UndoCellCavityAction,
            new CellCavityActionData(cell!, cell!.Data!.IsCavity, isCavity))).ToList();
        EnqueueAction(new CombinedEditorAction(actions));
    }

    // These next 4 methods related to endosymbiosis are copied from the CellEditor as there's no easy way to share
    // this code
    private void UpdateEndosymbiosisSpeciesData()
    {
        // Multicellular is never prokaryotic so we don't read the flag here whether it is bacteria or not
        endosymbiosisPopup.UpdateData(Editor.EditedBaseSpecies.Endosymbiosis,
            false, Editor.CurrentPatch.SpeciesInPatch.Keys);
    }

    private void OnEndosymbiosisSelected(int targetSpecies, string targetOrganelle, int cost)
    {
        if (Editor.EditedBaseSpecies.Endosymbiosis.StartedEndosymbiosis != null)
        {
            GD.PrintErr("Already has endosymbiosis in-progress");
            PlayInvalidActionSound();
            endosymbiosisPopup.Hide();
            return;
        }

        var organelle = SimulationParameters.Instance.GetOrganelleType(targetOrganelle);

        if (!Editor.EditedBaseSpecies.Endosymbiosis.StartEndosymbiosis(targetSpecies, organelle, cost))
        {
            GD.PrintErr("Endosymbiosis failed to be started");
            PlayInvalidActionSound();
        }
    }

    private void OnAbandonEndosymbiosisOperation(int targetSpeciesId)
    {
        if (!Editor.EditedBaseSpecies.Endosymbiosis.CancelEndosymbiosisTarget(targetSpeciesId))
        {
            GD.PrintErr("Couldn't cancel endosymbiosis operation on target species: ", targetSpeciesId);
            PlayInvalidActionSound();
        }
    }

    private void OnEndosymbiosisButtonPressed()
    {
        // Disallow if currently has an inprogress action as that would complicate logic and allow rare bugs
        if (CanCancelAction)
        {
            GD.Print("Not allowing opening endosymbiosis menu with a pending action");
            return;
        }

        GUICommon.Instance.PlayButtonPressSound();

        endosymbiosisPopup.Lawk = Editor.CurrentGame.GameWorld.WorldSettings.LAWK;

        UpdateEndosymbiosisSpeciesData();

        endosymbiosisPopup.OpenCentered(false);
    }

    private void ConfirmFinishEditingWithEndosymbiosis()
    {
        if (OnFinish == null)
        {
            GD.PrintErr("Confirmed editing for multicellular when finish callback is not set");
            return;
        }

        GUICommon.Instance.PlayButtonPressSound();

        ignoredEditorWarnings.Add(EditorUserOverride.EndosymbiosisPending);
        OnFinish.Invoke(ignoredEditorWarnings);
    }

    private void UpdateLayoutTabContent()
    {
        automaticLayoutButton.ButtonPressed = !UsesManualPlayerLayout;
        reapplyAutomaticLayoutButton.Visible = UsesManualPlayerLayout;
        layoutExplanationLabel.Visible = UsesManualPlayerLayout;
        layoutShiftNoteLabel.Visible = !UsesManualPlayerLayout;
        UpdateLayoutErrorDisplay();
    }

    private void OnAutomaticLayoutModeUpdated(bool usesAutomatic)
    {
        if (CanCancelAction)
        {
            OnActionBlockedWhileAnotherIsInProgress();

            // Force button state back for the rejected action
            GD.Print("Switching layout mode rejected due to active action in the editor");
            UpdateLayoutTabContent();
            return;
        }

        bool targetValue = !usesAutomatic;

        if (UsesManualPlayerLayout == targetValue)
            return;

        // TODO: make this an editor action https://github.com/Revolutionary-Games/Thrive/issues/7314
        // And also need to make the move actions into editor actions for the full layout.
        UsesManualPlayerLayout = targetValue;

        if (UsesManualPlayerLayout)
        {
            if (fullLayoutPreview.Count > 0)
            {
                CopyLayout(fullLayoutPreview, manualFullLayout);
                if (manualFullLayout.Count == 0)
                    StartLayoutCalculation();
            }
            else
            {
                StartLayoutCalculation();
            }
        }
        else
        {
            manualFullLayout.Clear();
            manualLayoutSources.Clear();
            manualLayoutSourceData.Clear();
            StartLayoutCalculation();
        }

        UpdateLayoutTabContent();
        if (layoutPreviewActive)
            UpdateFullLayoutVisuals();
    }

    private void OnReapplyAutomaticLayoutButtonPressed()
    {
        OnReapplyAutomaticLayoutPressed();
    }

    private void OpenMacroscopicRequirementsDialog()
    {
        // It would be nice to avoid this duplicate data generation, but for safety the GetEditedCellDataIfEdited
        // method needs to be called for now.
        var cellDataToUse = new List<HexWithData<CellTemplate>>();

        foreach (var editedCell in editedMicrobeCells)
        {
            cellDataToUse.Add(new HexWithData<CellTemplate>(new CellTemplate(
                    GetEditedCellDataIfEdited(editedCell.Data!.ModifiableCellType),
                    editedCell.Position, editedCell.Orientation, editedCell.Data!.IsCavity),
                editedCell.Position, editedCell.Orientation));
        }

        CellBodyPlanInternalCalculations.CalculateMacroscopicConditions(cellDataToUse, ReproductionMethod,
            macroscopicConditionResults);

        macroscopicConditionResultsBuilder.Clear();
        macroscopicConditionResultsBuilder.Append(Localization.Translate("MACROSCOPIC_CONDITIONS_INTRO"));
        macroscopicConditionResultsBuilder.Append('\n');
        bool canBecomeMacroscopic = true;

        foreach (var (fulfilled, description) in macroscopicConditionResults)
        {
            macroscopicConditionResultsBuilder.Append('\n');

            macroscopicConditionResultsBuilder.Append(GUICommon.RequirementFulfillmentIconRichText(fulfilled));
            macroscopicConditionResultsBuilder.Append(' ');
            macroscopicConditionResultsBuilder.Append(description);

            if (!fulfilled)
                canBecomeMacroscopic = false;
        }

        macroscopicConditionResultsBuilder.Append('\n');
        macroscopicConditionResultsBuilder.Append('\n');

        if (canBecomeMacroscopic)
        {
            macroscopicConditionResultsBuilder.Append(Localization.Translate("MACROSCOPIC_CONDITIONS_ALL_SUCCEEDED"));
            macroscopicConditionsView.WindowTitle = Localization.Translate("MACROSCOPIC_CONDITIONS_READY_TITLE");
        }
        else
        {
            macroscopicConditionsView.WindowTitle = Localization.Translate("MACROSCOPIC_CONDITIONS_TITLE");
        }

        macroscopicConditionsView.DialogText = macroscopicConditionResultsBuilder.ToString();
        macroscopicConditionsView.PopupCenteredShrink();

        if (Editor.TutorialState.Enabled)
        {
            Editor.TutorialState.SendEvent(TutorialEventType.MulticellularMacroscopicRequirementsOpened,
                EventArgs.Empty, this);
        }
    }
}
