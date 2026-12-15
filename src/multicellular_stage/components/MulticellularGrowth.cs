namespace Components;

using System;
using System.Collections.Generic;
using System.Linq;
using Arch.Buffer;
using Arch.Core;
using Arch.Core.Extensions;
using Godot;
using SharedBase.Archive;
using Systems;

/// <summary>
///   Keeps track of multicellular growth data
/// </summary>
public struct MulticellularGrowth : IArchivableComponent
{
    public const ushort SERIALIZATION_VERSION = 4;

    /// <summary>
    ///   List of cells that need to be regrown, after being lost, in
    ///   <see cref="MulticellularGrowthHelpers.AddMulticellularGrowthCell"/>
    /// </summary>
    public List<int>? LostPartsOfBodyPlan;

    // TODO: update the growth system to reuse these objects instead of needing to clear these to null
    public List<(Compound Compound, float AmountNeeded)>? CompoundsNeededForNextCell;

    public Dictionary<Compound, float>? CompoundsUsedForMulticellularGrowth;

    public Dictionary<Compound, float>? TotalNeededForMulticellularGrowth;

    /// <summary>
    ///   The final cell layout this multicellular species member is growing towards
    /// </summary>
    public CellLayout<CellTemplate>? TargetCellLayout;

    /// <summary>
    ///   Cached positions and rotation of all cells in the colony (used for membrane generation).
    /// </summary>
    public MulticellularMembraneGenerationCellData[]? GrownCellsData;

    // TODO: switch this to non-nullable (and add a separate variable indicating if replacing something)
    /// <summary>
    ///   Once all lost body plan parts have been grown, this is the index the growing resumes at
    /// </summary>
    public int? ResumeBodyPlanAfterReplacingLost;

    // TODO: MulticellularBodyPlanPartIndex used to be here, now it is in MulticellularSpeciesMember
    // which means that a new system is needed to create MulticellularGrowth components on ejected cells that
    // should be allowed to resume growing
    public int NextBodyPlanCellToGrowIndex;

    public bool EnoughResourcesForBudding;

    public bool IsASpore;

    public MulticellularMassBuddingState MassBuddingState = MulticellularMassBuddingState.NotSpawned;

    /// <summary>
    ///   What compounds need to be added after mass budding is done that otherwise would be over limit
    /// </summary>
    public Dictionary<Compound, float>? MassBuddingDelayedCompoundStorage;

    public MulticellularGrowth(MulticellularSpecies species)
    {
        this.ResetGrowthProgress();

        ResumeBodyPlanAfterReplacingLost = null;
        EnoughResourcesForBudding = false;

        TargetCellLayout = species.ModifiableGameplayCells;

        // This is updated by ReApplyCellTypeProperties when needed
        this.CalculateTotalBodyPlanCompounds(species);
        GrownCellsData = null;
    }

    /// <summary>
    ///   If the colony is fully grown (and is not a spore as the initial spore may not be the same as the grown
    ///   colony even if there's just one cell as the spore type can be different)
    /// </summary>
    public bool IsFullyGrownMulticellular => NextBodyPlanCellToGrowIndex >=
        (TargetCellLayout?.Count ?? throw new InvalidOperationException("Unknown full layout")) && !IsASpore;

    public ushort CurrentArchiveVersion => SERIALIZATION_VERSION;
    public ThriveArchiveObjectType ArchiveObjectType => ThriveArchiveObjectType.ComponentMulticellularGrowth;

    public void WriteToArchive(ISArchiveWriter writer)
    {
        writer.WriteObjectOrNull(LostPartsOfBodyPlan);
        writer.WriteObjectOrNull(CompoundsNeededForNextCell);

        if (CompoundsUsedForMulticellularGrowth != null)
        {
            writer.WriteObject(CompoundsUsedForMulticellularGrowth);
        }
        else
        {
            writer.WriteNullObject();
        }

        if (TotalNeededForMulticellularGrowth != null)
        {
            writer.WriteObject(TotalNeededForMulticellularGrowth);
        }
        else
        {
            writer.WriteNullObject();
        }

        writer.WriteObjectOrNull(TargetCellLayout);

        writer.Write(ResumeBodyPlanAfterReplacingLost.HasValue);
        if (ResumeBodyPlanAfterReplacingLost.HasValue)
            writer.Write(ResumeBodyPlanAfterReplacingLost.Value);

        writer.Write(NextBodyPlanCellToGrowIndex);
        writer.Write(EnoughResourcesForBudding);

        writer.Write(IsASpore);
        writer.Write((int)MassBuddingState);

        if (MassBuddingDelayedCompoundStorage != null)
        {
            writer.WriteObject(MassBuddingDelayedCompoundStorage);
        }
        else
        {
            writer.WriteNullObject();
        }
    }
}

public static class MulticellularGrowthHelpers
{
    public static MulticellularGrowth ReadFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > MulticellularGrowth.SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, MulticellularGrowth.SERIALIZATION_VERSION);

        var instance = new MulticellularGrowth
        {
            LostPartsOfBodyPlan = reader.ReadObjectOrNull<List<int>>(),
            CompoundsNeededForNextCell = reader.ReadObjectOrNull<List<(Compound Compound, float AmountNeeded)>>(),
            CompoundsUsedForMulticellularGrowth = reader.ReadObjectOrNull<Dictionary<Compound, float>>(),
            TotalNeededForMulticellularGrowth = reader.ReadObjectOrNull<Dictionary<Compound, float>>(),
            TargetCellLayout = reader.ReadObjectOrNull<CellLayout<CellTemplate>>(),
        };

        if (reader.ReadBool())
        {
            instance.ResumeBodyPlanAfterReplacingLost = reader.ReadInt32();
        }
        else
        {
            instance.ResumeBodyPlanAfterReplacingLost = null;
        }

        instance.NextBodyPlanCellToGrowIndex = reader.ReadInt32();
        instance.EnoughResourcesForBudding = reader.ReadBool();

        if (version >= 2)
        {
            instance.IsASpore = reader.ReadBool();
        }

        if (version >= 3)
        {
            if (version >= 4)
            {
                instance.MassBuddingState = (MulticellularMassBuddingState)reader.ReadInt32();

                instance.MassBuddingDelayedCompoundStorage = reader.ReadObjectOrNull<Dictionary<Compound, float>>();
            }
            else
            {
                instance.MassBuddingState = reader.ReadBool() ?
                    MulticellularMassBuddingState.Spawned :
                    MulticellularMassBuddingState.NotSpawned;
            }
        }

        return instance;
    }

    /// <summary>
    ///   Adds the next cell missing from this multicellular species' body plan to this microbe's colony
    /// </summary>
    public static void AddMulticellularGrowthCell(this ref MulticellularGrowth multicellularGrowth,
        in Entity entity, MulticellularSpecies species, IWorldSimulation worldSimulation,
        IMicrobeSpawnEnvironment spawnEnvironment, CommandBuffer recorder, ISpawnSystem notifySpawnTo,
        bool disallowDespawning = false)
    {
        if (!entity.Has<MicrobeColony>())
        {
            recorder.Add(entity, new MicrobeColony(true, entity, entity.Get<MicrobeControl>().State));
        }

        ref var colonyPosition = ref entity.Get<WorldPosition>();

        var cellTemplate = species.ModifiableGameplayCells[multicellularGrowth.NextBodyPlanCellToGrowIndex];

        // Remove the starting compounds as this is a growth cell which shouldn't give free resources to the
        // colony it joins
        DelayedColonyOperationSystem.CreateDelayAttachedMicrobe(ref colonyPosition, entity,
            multicellularGrowth.NextBodyPlanCellToGrowIndex, cellTemplate, species, worldSimulation, spawnEnvironment,
            recorder, notifySpawnTo, false, true, disallowDespawning);

        ++multicellularGrowth.NextBodyPlanCellToGrowIndex;
        multicellularGrowth.CompoundsNeededForNextCell = null;

        multicellularGrowth.GrownCellsData = null;
    }

    public static void ResetMulticellularProgress(this ref MulticellularGrowth multicellularGrowth,
        in Entity entity, IWorldSimulation worldSimulation)
    {
        // Clear variables
        multicellularGrowth.ResetGrowthProgress();

        // Delete the cells in our colony currently
        if (entity.Has<MicrobeColony>())
        {
            var recorder = worldSimulation.StartRecordingEntityCommands();

            ref var colony = ref entity.Get<MicrobeColony>();

            foreach (var member in colony.ColonyMembers)
            {
                if (member == entity)
                    continue;

                worldSimulation.DestroyEntity(member);
            }

            recorder.Remove<MicrobeColony>(entity);

            worldSimulation.FinishRecordingEntityCommands(recorder);
        }
    }

    /// <summary>
    ///   Resets all growth progress to grow the normal body plan. Used after exiting engulfment (which disbands the
    ///   colony), as well as after returning from the editor
    /// </summary>
    public static void ResetGrowthProgress(this ref MulticellularGrowth multicellularGrowth)
    {
        // Start growing cells starting with the second one. The first one is the lead cell and gets spawned
        // immediately. The same goes for a few more cells if the species uses the mass budding reproduction method,
        // but that is handled separately by MulticellularGrowthSystem
        multicellularGrowth.NextBodyPlanCellToGrowIndex = 1;
        multicellularGrowth.LostPartsOfBodyPlan = null;
        multicellularGrowth.ResumeBodyPlanAfterReplacingLost = null;
        multicellularGrowth.MassBuddingState = MulticellularMassBuddingState.NotSpawned;
        multicellularGrowth.EnoughResourcesForBudding = false;

        multicellularGrowth.CompoundsNeededForNextCell = null;
        multicellularGrowth.CompoundsUsedForMulticellularGrowth = null;

        multicellularGrowth.TotalNeededForMulticellularGrowth = null;
        multicellularGrowth.GrownCellsData = null;
    }

    public static void OnMulticellularColonyCellLost(this ref MulticellularGrowth multicellularGrowth,
        ref OrganelleContainer organelleContainer, CompoundBag compoundRefundLocation, in Entity colonyEntity,
        in Entity lostCell)
    {
        var species = colonyEntity.Get<MulticellularSpeciesMember>().Species;

        var lostPartIndex = lostCell.Get<MulticellularSpeciesMember>().MulticellularBodyPlanPartIndex;

        // If the lost index is the first cell, then it should be disbanding the colony. We don't need to keep
        // track of when that will regrow as entirely new colonies will be created for the surviving members.
        // This shouldn't really matter anyway as this growth object should be getting deleted anyway shortly along
        // with the removed cell.
        if (lostPartIndex == 0)
            return;

        if (lostPartIndex >= species.ModifiableGameplayCells.Count)
        {
            GD.PrintErr("Multicellular colony lost a cell at index that is no longer valid for the species, " +
                "ignoring this for regrowing");

            // TODO: does this need to  adjust multicellularGrowth.CompoundsUsedForMulticellularGrowth?
            return;
        }

        // We need to reset our growth towards the next cell and instead replace the cell we just lost
        multicellularGrowth.LostPartsOfBodyPlan ??= new List<int>();

        // TODO: figure out why these duplicate calls come from colonies, we ignore them for now
        if (multicellularGrowth.LostPartsOfBodyPlan.Contains(lostPartIndex))
            return;

        multicellularGrowth.LostPartsOfBodyPlan.Add(lostPartIndex);
        multicellularGrowth.GrownCellsData = null;

        bool wasReadyToReproduce = organelleContainer.AllOrganellesDivided;
        organelleContainer.AllOrganellesDivided = false;

        // Report that this is no longer ready to reproduce (for example, the player's editor button needs to go back
        // to the not-ready state)
        if (wasReadyToReproduce && colonyEntity.Has<MicrobeEventCallbacks>())
        {
            ref var callbacks = ref colonyEntity.Get<MicrobeEventCallbacks>();
            callbacks.OnReproductionStatus?.Invoke(colonyEntity, false);
        }

        if (multicellularGrowth.ResumeBodyPlanAfterReplacingLost != null)
        {
            // We are already regrowing something, so we need to remember that by adding it back to the list
            multicellularGrowth.LostPartsOfBodyPlan.Add(multicellularGrowth.NextBodyPlanCellToGrowIndex);
        }

        var usedForProgress = new List<(Compound Compound, float AmountNeeded)>();

        if (multicellularGrowth.CompoundsNeededForNextCell != null)
        {
            var totalNeededForCurrentlyGrowingCell = multicellularGrowth.GetCompoundsNeededForNextCell(species);

            foreach (var entry in totalNeededForCurrentlyGrowingCell)
            {
                var id = multicellularGrowth.CompoundsNeededForNextCell!.FindIndexByKey(entry.Compound);

                if (id != -1)
                {
                    var alreadyUsed = entry.AmountNeeded
                        - multicellularGrowth.CompoundsNeededForNextCell![id].AmountNeeded;

                    if (alreadyUsed > 0)
                        usedForProgress.Add((entry.Compound, alreadyUsed));
                }
            }

            multicellularGrowth.CompoundsNeededForNextCell = null;
        }
        else if (multicellularGrowth.EnoughResourcesForBudding)
        {
            // Refund the budding cost
            usedForProgress = multicellularGrowth.GetCompoundsNeededForNextCell(species);
        }

        multicellularGrowth.EnoughResourcesForBudding = false;

        // TODO: maybe we should use a separate store for the used compounds for the next cell progress, for now
        // just add those to our storage (even with the risk of us losing some compounds due to too little storage)
        foreach (var entry in usedForProgress)
        {
            if (entry.AmountNeeded > MathUtils.EPSILON)
                compoundRefundLocation.AddCompound(entry.Compound, entry.AmountNeeded);
        }

        // Adjust the already used compound amount to lose the progress we made for the current cell and also
        // towards the lost cell; this should ensure the total progress bar should be correct
        if (multicellularGrowth.CompoundsUsedForMulticellularGrowth != null)
        {
            var totalNeededForLostCell = species.ModifiableGameplayCells[lostPartIndex]
                .ModifiableCellType.CalculateTotalComposition();

            foreach (var compound in multicellularGrowth.CompoundsUsedForMulticellularGrowth.Keys.ToArray())
            {
                var totalUsed = multicellularGrowth.CompoundsUsedForMulticellularGrowth[compound];

                int index = usedForProgress.FindIndexByKey(compound);

                if (index != -1)
                {
                    totalUsed -= usedForProgress[index].AmountNeeded;
                }

                if (totalNeededForLostCell.TryGetValue(compound, out var wasted))
                {
                    totalUsed -= wasted;
                }

                if (totalUsed < 0)
                    totalUsed = 0;

                multicellularGrowth.CompoundsUsedForMulticellularGrowth[compound] = totalUsed;
            }
        }
    }

    public static List<(Compound Compound, float AmountNeeded)> GetCompoundsNeededForNextCell(
        this ref MulticellularGrowth multicellularGrowth, MulticellularSpecies species)
    {
        if (multicellularGrowth.IsFullyGrownMulticellular)
        {
            // Calculate compounds needed for reproduction
            if (species.ReproductionMethod is MulticellularReproductionMethod.Budding
                or MulticellularReproductionMethod.Sporulation)
            {
                return species.FirstCellTypeToSpawn().CalculateTotalCompositionList();
            }

            if (species.ReproductionMethod is MulticellularReproductionMethod.MassBudding)
            {
                var total = new List<(Compound Compound, float AmountNeeded)>();

                for (int i = 0; i < species.MassBuddingCellCount; ++i)
                {
                    species.ModifiableGameplayCells[i].CalculateTotalCompositionList(total);
                }

                return total;
            }

            if (species.ReproductionMethod is MulticellularReproductionMethod.SexualIsogamy)
            {
                return species.ModifiableGameteTypeA?.CalculateTotalCompositionList() ??
                    throw new Exception("Species using sexual reproduction is missing a gamete type");
            }

            if (species.ReproductionMethod is MulticellularReproductionMethod.SexualAnisogamy)
            {
                // Just need compounds for the gamete cell, however, as we don't track the sex, just take an average
                var result = species.ModifiableGameteTypeA?.CalculateTotalCompositionList() ??
                    throw new Exception("Species using sexual reproduction is missing a gamete type");

                if (species.ModifiableGameteTypeB == null)
                    throw new Exception("Species using sexual reproduction is missing a gamete type");

                species.ModifiableGameteTypeB.CalculateTotalCompositionList(result);

                int count = result.Count;
                for (int i = 0; i < count; ++i)
                {
                    var (type, amount) = result[i];
                    result[i] = (type, amount * 0.5f);
                }

                return result;
            }

            throw new NotImplementedException($"Reproduction method's reproduction cost calculation is " +
                $"unimplemented: {species.ReproductionMethod}");
        }

        return species.ModifiableGameplayCells[multicellularGrowth.NextBodyPlanCellToGrowIndex]
            .ModifiableCellType.CalculateTotalCompositionList();
    }

    public static void CalculateTotalBodyPlanCompounds(this ref MulticellularGrowth multicellularGrowth,
        MulticellularSpecies species)
    {
        multicellularGrowth.TotalNeededForMulticellularGrowth ??= new Dictionary<Compound, float>();
        multicellularGrowth.TotalNeededForMulticellularGrowth.Clear();

        var layout = multicellularGrowth.TargetCellLayout ??
            throw new InvalidOperationException("Unknown target layout");

        int nextCellCostToCalculate = 0;

        // First, calculate reproduction cost based on the type
        switch (species.ReproductionMethod)
        {
            case MulticellularReproductionMethod.Budding:
                // Base budding is the simple case that has no adjustments needed
                break;
            case MulticellularReproductionMethod.MassBudding:
                // When growing mass budding technically skips the first cells, but they are taken as an extra cost
                // at the end, so it should all balance out
                break;

            case MulticellularReproductionMethod.Sporulation:
            {
                if (species.ModifiableSporeCellType == null)
                    throw new InvalidOperationException("Species has no spore cell type but uses spore reproduction");

                // Sporulation skips the first cell but adds the spore cost
                multicellularGrowth.TotalNeededForMulticellularGrowth.Merge(species.ModifiableSporeCellType
                    .CalculateTotalComposition());
                nextCellCostToCalculate = 1;
                break;
            }

            case MulticellularReproductionMethod.SexualIsogamy:
            {
                if (species.ModifiableGameteTypeA == null)
                    throw new InvalidOperationException("Species has no gamete A type but uses sexual reproduction");

                multicellularGrowth.TotalNeededForMulticellularGrowth.Merge(species.ModifiableGameteTypeA
                    .CalculateTotalComposition());
                nextCellCostToCalculate = 1;
                break;
            }

            case MulticellularReproductionMethod.SexualAnisogamy:
            {
                if (species.ModifiableGameteTypeA == null || species.ModifiableGameteTypeB == null)
                {
                    throw new InvalidOperationException(
                        "Species has a missing gamete type type but uses sexual reproduction");
                }

                // Take an average of the two gametes as we don't represent cell sexes (yet)
                var localCost = species.ModifiableGameteTypeA.CalculateTotalComposition();
                localCost.Merge(species.ModifiableGameteTypeB.CalculateTotalComposition());

                foreach (var localCostKey in localCost.Keys)
                {
                    localCost[localCostKey] /= 2;
                }

                multicellularGrowth.TotalNeededForMulticellularGrowth.Merge(localCost);
                nextCellCostToCalculate = 1;
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(
                    $"Reproduction method's precalculated cost is unimplemented for: {species.ReproductionMethod}");
        }

        // Then add the remaining cost from rest of the body that needs to grow
        int count = layout.Count;
        for (int i = nextCellCostToCalculate; i < count; ++i)
        {
            multicellularGrowth.TotalNeededForMulticellularGrowth.Merge(layout[i].ModifiableCellType
                .CalculateTotalComposition());
        }

        // And finally, add the base reproduction cost
        multicellularGrowth.TotalNeededForMulticellularGrowth.Merge(species.BaseReproductionCost);
    }

    /// <summary>
    ///   Shoots a gamete cell from the given entity.
    /// </summary>
    public static void ShootGamete(this ref MulticellularGrowth multicellularGrowth, ref MicrobeColony colony,
        in Entity entity, MulticellularSpecies species, IWorldSimulation worldSimulation,
        IMicrobeSpawnEnvironment spawnEnvironment, ISpawnSystem spawnerToRegisterWith, bool isPlayer)
    {
        // Pick the cell's sex to shoot a gamete
        var targetGamete = entity.Get<MicrobeSex>().Sex;

        if (species.ReproductionMethod is MulticellularReproductionMethod.SexualIsogamy)
        {
            // Same gamete type so doesn't matter
            targetGamete = GameteType.All;
        }

        ref var position = ref entity.Get<WorldPosition>();

        var shootDirection = position.Rotation * Vector3.Forward;
        Vector3 initialVelocity = shootDirection * Constants.GAMETE_INITIAL_VELOCITY;
        Vector3 initialPosition = position.Position;

        // Find the closest cell towards the target position and pick it. Note this needs to be careful to not mix
        // world positions with direction or local coordinates.
        var shootPosition = position.Position + (shootDirection * 1000);
        float distance = float.MaxValue;

        foreach (var colonyMember in colony.ColonyMembers)
        {
            try
            {
                var memberPosition = colonyMember.Get<WorldPosition>().Position;
                var newDistance = memberPosition.DistanceSquaredTo(shootPosition);
                if (newDistance < distance)
                {
                    distance = newDistance;
                    initialPosition = memberPosition;
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("Couldn't check colony member for gamete shooting position: ", e);
            }
        }

        SpawnHelpers.SpawnGamete(worldSimulation, spawnEnvironment, spawnerToRegisterWith, species, initialPosition,
            initialVelocity, targetGamete, !isPlayer, entity);

        // Need to gather resources again.
        // Gamete consumed the resources.
        multicellularGrowth.EnoughResourcesForBudding = false;
        multicellularGrowth.CompoundsNeededForNextCell = null;
    }

    public static bool GerminateSpore(this ref MulticellularGrowth multicellularGrowth,
        in Entity entity, IWorldSimulation worldSimulation, IMicrobeSpawnEnvironment microbeSpawnEnvironment,
        List<Hex> workMemory1, List<Hex> workMemory2)
    {
        if (!entity.Has<MulticellularSpeciesMember>())
            return false;

        if (!multicellularGrowth.IsASpore)
            return false;

        ref var control = ref entity.Get<MicrobeControl>();

        control.GerminatingSpore = false;

        // A spore can retain the growth state of the colony it was produced from. This is especially likely after
        // returning from the editor, where the player is changed back into a spore, but the old colony still had its
        // growth index. Germination always starts a new colony with only its initial cell grown.
        // So to be sure that there can't be a bug with that, reset the growth progress here explicitly.
        multicellularGrowth.ResetGrowthProgress();

        ref var cellProperties = ref entity.Get<CellProperties>();

        ref var multicellularSpeciesType = ref entity.Get<MulticellularSpeciesMember>();

        multicellularSpeciesType.MulticellularCellType = multicellularSpeciesType.Species.ColonyRootCellType();

        multicellularGrowth.IsASpore = false;

        var resolvedTolerances = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(
            MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(multicellularSpeciesType.Species,
                microbeSpawnEnvironment.CurrentBiome, microbeSpawnEnvironment.WorldSettings));

        ref var environmentalEffects = ref entity.Get<MicrobeEnvironmentalEffects>();

        // Now that this is no longer a spore, the organism size penalty also applies
        var totalSpecializationBonus = multicellularSpeciesType.Species.GetTotalSpecializationBonus(0,
            multicellularSpeciesType.MulticellularCellType, microbeSpawnEnvironment.WorldSettings);

        environmentalEffects.ApplyEffects(resolvedTolerances, totalSpecializationBonus, ref entity.Get<BioProcesses>());

        cellProperties.ReApplyCellTypeProperties(ref environmentalEffects, entity,
            multicellularSpeciesType.MulticellularCellType, multicellularSpeciesType.Species, totalSpecializationBonus,
            worldSimulation, workMemory1, workMemory2);

        return true;
    }

    public static void SpawnInitialMassBuddingCells(this ref MulticellularGrowth multicellularGrowth, in Entity entity,
        MulticellularSpecies species, IWorldSimulation worldSimulation, IMicrobeSpawnEnvironment spawnEnvironment,
        CommandBuffer recorder, ISpawnSystem notifySpawnTo)
    {
        if (multicellularGrowth.NextBodyPlanCellToGrowIndex != 1)
        {
            GD.PrintErr($"Tried to spawn initial mass budding cells ({species.ReadableName}) while some colony"
                + $" cells were already grown (x{multicellularGrowth.NextBodyPlanCellToGrowIndex})");

            multicellularGrowth.MassBuddingState = MulticellularMassBuddingState.Spawned;
            return;
        }

        for (int i = 0; i < species.MassBuddingCellCount - 1; ++i)
        {
            multicellularGrowth.AddMulticellularGrowthCell(entity, species, worldSimulation, spawnEnvironment,
                recorder, notifySpawnTo, true);
        }

        multicellularGrowth.MassBuddingState = MulticellularMassBuddingState.Spawning;
    }
}
