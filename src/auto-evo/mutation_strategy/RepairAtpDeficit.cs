namespace AutoEvo;

using System;
using System.Collections.Generic;
using Godot;
using Systems;
using static CommonMutationFunctions;

/// <summary>
///   Tries to restore an ATP surplus by adding copies of each ATP-producing organelle the parent owns.
/// </summary>
public class RepairAtpDeficit : IMutationStrategy<Species>
{
    public bool Repeatable => false;

    public List<Mutant>? MutationsOf(Species baseSpecies, double mp, bool lawk, Random random,
        BiomeConditions biomeToConsider, SimulationCache cache)
    {
        bool moving = baseSpecies.Behaviour.Activity >= Constants.SESSILE_ACTIVITY_THRESHOLD;
        List<RepairTarget>? targets;
        HashSet<OrganelleDefinition> ownedOrganelleDefinitions;
        float[] adjacencyBonuses = [];
        if (baseSpecies is MicrobeSpecies microbe)
        {
            var energy = cache.GetEnergyBalanceForSpecies(microbe, biomeToConsider);
            float balance = moving ? energy.FinalBalance : energy.FinalBalanceStationary;
            if (balance > 0)
                return null;

            targets = [new RepairTarget(microbe, 0, balance, moving)];
            ownedOrganelleDefinitions = new HashSet<OrganelleDefinition>();
            CollectDefinitions(microbe.Organelles, ownedOrganelleDefinitions);
        }
        else if (baseSpecies is MulticellularSpecies multicellular)
        {
            var types = multicellular.ModifiableCellTypes;
            if (types.Count == 0)
                return null;

            // Adding organelles preserves body order, positions, type membership and cavities in every candidate.
            var cells = multicellular.ModifiableEditorCells;
            adjacencyBonuses = new float[cells.Count];
            for (int i = 0; i < cells.Count; ++i)
            {
                adjacencyBonuses[i] =
                    CellBodyPlanInternalCalculations.GetAdjacencySpecializationBonusFromBodyPlan(cells[i].Data!, cells);
            }

            var sizePenalty = multicellular.CalculateSizePenaltyMultiplier();
            var parentTolerances = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(
                multicellular.Tolerances, cells, biomeToConsider, false, adjacencyBonuses, sizePenalty);
            var resolvedTolerances = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(parentTolerances);
            targets = FindMulticellularRepairTargets(multicellular, moving, biomeToConsider, cache,
                resolvedTolerances, sizePenalty);
            if (targets == null)
                return null;

            ownedOrganelleDefinitions = new HashSet<OrganelleDefinition>();
            foreach (var type in types)
            {
                CollectDefinitions(type.ModifiableOrganelles, ownedOrganelleDefinitions);
            }
        }
        else
        {
            return null;
        }

        var atp = SimulationParameters.GetCompound(Compound.ATP);

        // Keep the order of candidates independent of the order organelles were placed in the parent.
        var definitions = new List<OrganelleDefinition>();
        foreach (var definition in SimulationParameters.Instance.GetAllOrganelles())
        {
            if (!ownedOrganelleDefinitions.Contains(definition) || (lawk && !definition.LAWK) ||
                UnitCost(baseSpecies, definition) > mp)
            {
                continue;
            }

            bool canPlaceInStage = baseSpecies is MicrobeSpecies ?
                CanPlaceInMicrobeStage(definition) :
                CanPlaceInMulticellularStage(definition);
            if (canPlaceInStage && ProducesAtp(definition, atp))
                definitions.Add(definition);
        }

        if (definitions.Count == 0)
            return null;

        RepairWorkMemory? workMemory = null;
        List<Mutant>? mutants = null;
        foreach (var target in targets)
        {
            var cell = target.GetCell(target.Parent);
            var movementDirection = Vector3.Zero;
            bool needsMovementDirection = target.Moving;
            foreach (var definition in definitions)
            {
                if ((cell.IsBacteria && definition.RequiresNucleus) ||
                    definition.IsIncompatibleWithMembrane(cell.MembraneType) ||
                    (definition.Unique && HasDefinition(cell.ModifiableOrganelles, definition)))
                {
                    continue;
                }

                // Movement direction selects the flagella that consume ATP. Default ATP producers preserve it.
                if (needsMovementDirection)
                {
                    movementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(cell.ModifiableOrganelles);
                    needsMovementDirection = false;
                }

                workMemory ??= new RepairWorkMemory();
                if (TryRepair(target, definition, mp, movementDirection, biomeToConsider, cache, random,
                        workMemory, adjacencyBonuses, out var mutant))
                {
                    mutants ??= new List<Mutant>();
                    mutants.Add(mutant);
                }
            }
        }

        return mutants;
    }

    private static List<RepairTarget>? FindMulticellularRepairTargets(MulticellularSpecies parent, bool moving,
        BiomeConditions biome, SimulationCache cache, ResolvedMicrobeTolerances parentTolerances, float sizePenalty)
    {
        var types = parent.ModifiableCellTypes;
        List<RepairTarget>? stationaryDeficits = null;
        List<RepairTarget>? movementOnlyDeficits = null;
        for (int i = 0; i < types.Count; ++i)
        {
            var energy = cache.GetEnergyBalanceForCellType(types[i], parent, biome, parentTolerances, sizePenalty);
            float balance = moving ? energy.FinalBalance : energy.FinalBalanceStationary;
            if (balance > 0)
                continue;

            var target = new RepairTarget(parent, i, balance, moving);
            if (energy.FinalBalanceStationary < 0)
            {
                stationaryDeficits ??= new List<RepairTarget>();
                stationaryDeficits.Add(target);
            }
            else
            {
                movementOnlyDeficits ??= new List<RepairTarget>();
                movementOnlyDeficits.Add(target);
            }
        }

        if (stationaryDeficits == null)
            return movementOnlyDeficits;

        if (movementOnlyDeficits != null)
            stationaryDeficits.AddRange(movementOnlyDeficits);

        return stationaryDeficits;
    }

    private static void CollectDefinitions(OrganelleLayout<OrganelleTemplate> organelles,
        HashSet<OrganelleDefinition> ownedOrganelleDefinitions)
    {
        // Repair can only copy organelle types already present in the parent species.
        for (int i = 0; i < organelles.Count; ++i)
        {
            ownedOrganelleDefinitions.Add(organelles[i].Definition);
        }
    }

    private static bool HasDefinition(OrganelleLayout<OrganelleTemplate> organelles, OrganelleDefinition definition)
    {
        for (int i = 0; i < organelles.Count; ++i)
        {
            if (ReferenceEquals(organelles[i].Definition, definition))
                return true;
        }

        return false;
    }

    private static double UnitCost(Species parent, OrganelleDefinition definition)
    {
        return parent is MulticellularSpecies ?
            definition.MPCost * Constants.MULTICELLULAR_EDITOR_COST_FACTOR :
            definition.MPCost;
    }

    private static bool ProducesAtp(OrganelleDefinition definition, CompoundDefinition atp)
    {
        foreach (var process in definition.RunnableProcesses)
        {
            if (process.Process.Outputs.ContainsKey(atp))
                return true;
        }

        return false;
    }

    private static bool TryRepair(RepairTarget target, OrganelleDefinition definition, double remainingMp,
        Vector3 movementDirection, BiomeConditions biome, SimulationCache cache, Random random,
        RepairWorkMemory workMemory, ReadOnlySpan<float> adjacencyBonuses, out Mutant mutant)
    {
        Species candidate = target.Parent is MulticellularSpecies multicellular ?
            multicellular.Clone(true, false) :
            ((MicrobeSpecies)target.Parent).Clone(true);
        var cell = target.GetCell(candidate);
        var organelles = cell.ModifiableOrganelles;
        double unitCost = UnitCost(candidate, definition);
        float bestBalance = target.ParentBalance;
        int bestOrganelleCount = 0;
        double bestRemainingMp = remainingMp;
        float bestSpecialization = cell.CellTypeSpecializationBonus;

        while (remainingMp >= unitCost)
        {
            bool placed = cell is CellType type ?
                AddOrganelle(definition, Direction.Neutral, type, workMemory.TemporaryHexes,
                    workMemory.TemporaryStorage2, workMemory.OccupiedHexes, random) :
                AddOrganelle(definition, Direction.Neutral, (MicrobeSpecies)cell, workMemory.TemporaryHexes,
                    workMemory.TemporaryStorage2, workMemory.OccupiedHexes, random);
            if (!placed)
                break;

            remainingMp -= unitCost;
            cell.CellTypeSpecializationBonus =
                MicrobeInternalCalculations.CalculateSpecializationBonus(organelles, workMemory.SpecializationCounts);

            // A new movement component can change the fastest direction after each placement.
            if (target.Moving && definition.HasMovementComponent)
                movementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(organelles);

            float balance = CalculateBalance(candidate, cell, target.Moving, movementDirection, biome, cache,
                workMemory.Energy, adjacencyBonuses);
            if (balance > 0)
            {
                mutant = new Mutant(candidate, remainingMp);
                return true;
            }

            // A tie keeps the earlier, cheaper layout. Even a loss can be followed by a gain on the next addition.
            if (balance > bestBalance)
            {
                bestBalance = balance;
                bestOrganelleCount = organelles.Count;
                bestRemainingMp = remainingMp;
                bestSpecialization = cell.CellTypeSpecializationBonus;
            }

            if (definition.Unique)
                break;
        }

        if (bestOrganelleCount == 0)
        {
            mutant = default;
            return false;
        }

        // Placements append organelles without moving earlier ones. Keep their actual positions and orientations.
        while (organelles.Count > bestOrganelleCount)
        {
            organelles.Remove(organelles[^1]);
        }

        cell.CellTypeSpecializationBonus = bestSpecialization;
        mutant = new Mutant(candidate, bestRemainingMp);
        return true;
    }

    private static float CalculateBalance(Species candidate, ICellDefinition cell, bool moving,
        Vector3 movementDirection, BiomeConditions biome, SimulationCache cache, EnergyBalanceInfoSimple energy,
        ReadOnlySpan<float> adjacencyBonuses)
    {
        var specialization = cell.CellTypeSpecializationBonus;
        var organelles = cell.ModifiableOrganelles;
        ToleranceResult tolerances;
        if (candidate is MulticellularSpecies multicellular)
        {
            // Placements change the number of organelle hexes in the body plan.
            var sizePenalty = multicellular.CalculateSizePenaltyMultiplier();
            tolerances = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(candidate.Tolerances,
                multicellular.ModifiableEditorCells, biome, false, adjacencyBonuses, sizePenalty);

            if (!multicellular.IsReproductiveCellType((CellType)cell))
                specialization *= sizePenalty;
        }
        else
        {
            tolerances = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(candidate.Tolerances, organelles,
                specialization, biome);
        }

        var resolved = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);
        energy.Clear();

        // Mutations are new non-player species, including when the parent belongs to the player.
        ProcessSystem.ComputeEnergyBalanceSimple(organelles, biome, resolved, specialization, cell.MembraneType,
            movementDirection, moving, false, cache.WorldSettings, CompoundAmountType.Average, cache, energy);
        return moving ? energy.FinalBalance : energy.FinalBalanceStationary;
    }

    private readonly record struct RepairTarget(Species Parent, int TypeIndex, float ParentBalance, bool Moving)
    {
        public ICellDefinition GetCell(Species species)
        {
            return species is MulticellularSpecies multicellular ?
                multicellular.ModifiableCellTypes[TypeIndex] :
                (MicrobeSpecies)species;
        }
    }

    /// <summary>
    ///   Temporary storage shared across the organelle types tried by one call to <see cref="MutationsOf"/>.
    /// </summary>
    private sealed class RepairWorkMemory
    {
        public Dictionary<OrganelleDefinition, int> SpecializationCounts { get; } = new();

        public EnergyBalanceInfoSimple Energy { get; } = new();

        /// <summary>
        ///   Rotated hex offsets of one organelle, refilled when the layout examines another organelle.
        /// </summary>
        public List<Hex> TemporaryHexes { get; } = new();

        /// <summary>
        ///   Second scratch list required by the layout placement API. It must be distinct from the first.
        /// </summary>
        public List<Hex> TemporaryStorage2 { get; } = new();

        /// <summary>
        ///   Occupied positions in the current layout, rebuilt for each placement search.
        /// </summary>
        public HashSet<Hex> OccupiedHexes { get; } = new();
    }
}
