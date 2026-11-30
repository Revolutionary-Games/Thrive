using System;
using Godot;
using SharedBase.Archive;

/// <content>
///   Callbacks of the cell body plan editor
/// </content>
public partial class CellBodyPlanEditorComponent
{
    [ArchiveAllowedMethod]
    private void OnCellAdded(HexWithData<CellTemplate> hexWithData)
    {
        cellDataDirty = true;
    }

    [ArchiveAllowedMethod]
    private void OnCellRemoved(HexWithData<CellTemplate> hexWithData)
    {
        cellDataDirty = true;
    }

    [ArchiveAllowedMethod]
    private void DoCellCavityAction(CellCavityActionData data)
    {
        data.Cell.Data!.IsCavity = data.NewIsCavity;
        InvalidateCalculatedLayout();
        UpdateSpecializationDisplay();
        cellDataDirty = true;

        if (data.NewIsCavity)
        {
            Editor.TutorialState.SendEvent(TutorialEventType.MulticellularCellMadeCavity, EventArgs.Empty, this);
        }
    }

    [ArchiveAllowedMethod]
    private void UndoCellCavityAction(CellCavityActionData data)
    {
        data.Cell.Data!.IsCavity = data.OldIsCavity;
        InvalidateCalculatedLayout();
        UpdateSpecializationDisplay();
        cellDataDirty = true;
    }

    [ArchiveAllowedMethod]
    private void DoCellRemoveAction(CellRemoveActionData data)
    {
        editedMicrobeCells.Remove(data.RemovedHex);
        UpdateSpecializationDisplay();
    }

    [ArchiveAllowedMethod]
    private void UndoCellRemoveAction(CellRemoveActionData data)
    {
        editedMicrobeCells.AddFast(data.RemovedHex, hexTemporaryMemory, hexTemporaryMemory2);
        UpdateSpecializationDisplay();
    }

    [ArchiveAllowedMethod]
    private void DoCellPlaceAction(CellPlacementActionData data)
    {
        editedMicrobeCells.AddFast(data.PlacedHex, hexTemporaryMemory, hexTemporaryMemory2);
        UpdateSpecializationDisplay();
    }

    [ArchiveAllowedMethod]
    private void UndoCellPlaceAction(CellPlacementActionData data)
    {
        if (!editedMicrobeCells.Remove(data.PlacedHex))
            GD.PrintErr("Failed to remove placed cell from layout");

        UpdateSpecializationDisplay();
    }

    [ArchiveAllowedMethod]
    private void DuplicateCellType(DuplicateDeleteCellTypeData data)
    {
        OnCellTypeAdded(data.CellType);

        OnCellToPlaceSelected(data.CellType.CellTypeName);
    }

    [ArchiveAllowedMethod]
    private void DeleteCellType(DuplicateDeleteCellTypeData data)
    {
        if (!Editor.EditedSpecies.ModifiableCellTypes.Remove(data.CellType))
            GD.PrintErr("Failed to delete cell type from species");

        if (!data.Delete)
        {
            CellTypeVisualsOverride?.ForgetChanges(data.CellType);
        }

        UpdateCellTypeSelections();

        Editor.DirtyMutationPointsCache();

        if (ReferenceEquals(data.CellType, SporeCellType))
        {
            SporeCellType = null;
        }

        if (ReferenceEquals(data.CellType, GameteACellType))
        {
            GameteACellType = null;
        }

        if (ReferenceEquals(data.CellType, GameteBCellType))
        {
            GameteBCellType = null;
        }
    }

    [ArchiveAllowedMethod]
    private void DoCellMoveAction(CellMoveActionData data)
    {
        data.MovedHex.Position = data.NewLocation;
        data.MovedHex.Orientation = data.NewRotation;
        data.MovedHex.Data!.Orientation = data.NewRotation;
        data.MovedHex.Data.Position = data.NewLocation;

        if (editedMicrobeCells.Contains(data.MovedHex))
        {
            cellDataDirty = true;
            UpdateAlreadyPlacedVisuals();
        }
        else
        {
            editedMicrobeCells.AddFast(data.MovedHex, hexTemporaryMemory, hexTemporaryMemory2);
        }

        UpdateSpecializationDisplay();
        cellDataDirty = true;
    }

    [ArchiveAllowedMethod]
    private void UndoCellMoveAction(CellMoveActionData data)
    {
        data.MovedHex.Position = data.OldLocation;
        data.MovedHex.Orientation = data.OldRotation;
        data.MovedHex.Data!.Orientation = data.OldRotation;
        data.MovedHex.Data.Position = data.OldLocation;

        UpdateAlreadyPlacedVisuals();
        UpdateSpecializationDisplay();

        cellDataDirty = true;
    }

    [ArchiveAllowedMethod]
    private void DoReproductionMethodChangeAction(MulticellularReproductionActionData data)
    {
        ReproductionMethod = data.NewReproductionMethod;
        autoEvoPrediction.MarkDirty();

        if (ReproductionMethod == MulticellularReproductionMethod.Sporulation)
        {
            UpdateSpecialCellTypeDisplays();
        }

        if (ReproductionMethod is MulticellularReproductionMethod.SexualIsogamy
            or MulticellularReproductionMethod.SexualAnisogamy)
        {
            UpdateSpecialCellTypeDisplays();
        }

        if (ReproductionMethod == MulticellularReproductionMethod.MassBudding)
        {
            // Make sure mass budding is selecting at least the minimum count
            DesiredMassBuddingCellCount =
                Math.Max(DesiredMassBuddingCellCount, Constants.MASS_BUDDING_MINIMUM_BUD_SIZE);
            UpdateMassBuddingCellCountSlider();
        }

        OnReproductionMethodChangedToSexual();

        UpdateReproductionMethodChoice();
        UpdateAnisogamyStateAndCost();
    }

    [ArchiveAllowedMethod]
    private void UndoReproductionMethodChangeAction(MulticellularReproductionActionData data)
    {
        ReproductionMethod = data.OldReproductionMethod;
        autoEvoPrediction.MarkDirty();

        if (ReproductionMethod == MulticellularReproductionMethod.Sporulation)
        {
            UpdateSpecialCellTypeDisplays();
        }

        if (ReproductionMethod is MulticellularReproductionMethod.SexualIsogamy
            or MulticellularReproductionMethod.SexualAnisogamy)
        {
            UpdateSpecialCellTypeDisplays();
        }

        OnReproductionMethodChangedToSexual();

        UpdateReproductionMethodChoice();
        UpdateAnisogamyStateAndCost();
    }

    [ArchiveAllowedMethod]
    private void DoSpecialCellChangeAction(SpecialCellTypeChangeActionData data)
    {
        ChangeCellType(data.OldCellType, data.NewCellType, data.CellArchetype);
    }

    [ArchiveAllowedMethod]
    private void UndoSpecialCellChangeAction(SpecialCellTypeChangeActionData data)
    {
        if (data.NewCellType != null)
        {
            CellTypeVisualsOverride?.ForgetChanges(data.NewCellType);
        }

        ChangeCellType(data.NewCellType, data.OldCellType, data.CellArchetype);
    }

    private void ChangeCellType(CellType? oldCellType, CellType? newCellType, SpecialCellArchetype specialCellArchetype)
    {
        if (oldCellType != null)
        {
            if (!Editor.EditedSpecies.ModifiableCellTypes.Remove(oldCellType))
                GD.PrintErr("Failed to delete a special cell type from species");
        }

        SetSpecialCellType(specialCellArchetype, newCellType);

        if (newCellType != null)
        {
            OnCellTypeAdded(newCellType);

            UpdateSpecialCellTypeDisplays();
        }
    }

    private void OnCellTypeAdded(CellType added)
    {
        var originalName = added.CellTypeName;
        var count = 1;

        // Renaming a cell doesn't create an editor action, so it's possible for someone to duplicate a cell type, undo
        // the duplication, change another cell type's name to the old duplicate's name, then redo the duplication,
        // which would lead to duplicate names, so this loop ensures the duplicated cell's name will be unique
        while (!Editor.IsCellTypeNameUnique(added.CellTypeName))
        {
            added.CellTypeName = $"{originalName} {count++}";
        }

        Editor.EditedSpecies.ModifiableCellTypes.Add(added);
        GD.Print("New cell type created: ", added.CellTypeName);

        EmitSignal(SignalName.OnCellTypeToEditSelected, added.CellTypeName, false);

        UpdateCellTypeSelections();

        UpdateCellTypesSecondaryInfo();

        Editor.DirtyMutationPointsCache();
    }

    // These next 6 functions are only here for save compatibility and shouldn't be used otherwise
    [ArchiveAllowedMethod]
    private void DoGameteACellChangeAction(GameteACellTypeChangeActionData data)
    {
        // Because of the new gamete selector functionality, this intentionally does nothing
        _ = data;
    }

    [ArchiveAllowedMethod]
    private void UndoGameteACellChangeAction(GameteACellTypeChangeActionData data)
    {
        // Because of the new gamete selector functionality, this intentionally does nothing
        _ = data;
    }

    [ArchiveAllowedMethod]
    private void DoGameteBCellChangeAction(GameteBCellTypeChangeActionData data)
    {
        // Because of the new gamete selector functionality, this intentionally does nothing
        _ = data;
    }

    [ArchiveAllowedMethod]
    private void UndoGameteBCellChangeAction(GameteBCellTypeChangeActionData data)
    {
        // Because of the new gamete selector functionality, this intentionally does nothing
        _ = data;
    }

    [ArchiveAllowedMethod]
    private void DoSporeCellChangeAction(SpecialCellTypeChangeActionData data)
    {
        ChangeCellType(data.OldCellType, data.NewCellType, SpecialCellArchetype.Spore);
    }

    [ArchiveAllowedMethod]
    private void UndoSporeCellChangeAction(SpecialCellTypeChangeActionData data)
    {
        if (data.NewCellType != null)
        {
            CellTypeVisualsOverride?.ForgetChanges(data.NewCellType);
        }

        ChangeCellType(data.NewCellType, data.OldCellType, SpecialCellArchetype.Spore);
    }

    [ArchiveAllowedMethod]
    private void DoMassBuddingCellCountChangeAction(MassBuddingCellCountActionData data)
    {
        DesiredMassBuddingCellCount = data.NewCellCount;
        autoEvoPrediction.MarkDirty();

        UpdateMassBuddingCellCountSlider();
    }

    [ArchiveAllowedMethod]
    private void UndoMassBuddingCellCountChangeAction(MassBuddingCellCountActionData data)
    {
        DesiredMassBuddingCellCount = data.OldCellCount;
        autoEvoPrediction.MarkDirty();

        UpdateMassBuddingCellCountSlider();
    }

    private void OnBehaviourChanged()
    {
        autoEvoPrediction.MarkDirty();
    }

    private void OnReproductionMethodChangedToSexual()
    {
        // If the player hasn't set a sex type, force one to be set here now
        if (SelectedGameteTypeForPlayer == GameteType.All)
        {
            GD.Print("Forcing gamete type for player after switching to a sexual reproduction method");
            SelectedGameteTypeForPlayer = GameteType.A;
        }
    }
}
