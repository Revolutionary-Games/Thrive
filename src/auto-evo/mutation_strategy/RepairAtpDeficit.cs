namespace AutoEvo;

using System;
using System.Collections.Generic;
using Godot;
using Systems;
using static CommonMutationFunctions;

/// <summary>
///   Adds an ATP-producing organelle already present in the parent to repair a local energy deficit.
/// </summary>
public class RepairAtpDeficit : IMutationStrategy<Species>
{
    public bool Repeatable => false;

    public List<Mutant>? MutationsOf(Species baseSpecies, double mp, bool lawk, Random random,
        BiomeConditions biomeToConsider, SimulationCache cache)
    {
        bool moving = baseSpecies.Behaviour.Activity >= Constants.SESSILE_ACTIVITY_THRESHOLD;
        List<RepairTarget>? targets;
        HashSet<OrganelleDefinition> owned;
        float[] adjacencyBonuses = [];
        if (baseSpecies is MicrobeSpecies microbe)
        {
            var energy = cache.GetEnergyBalanceForSpecies(microbe, biomeToConsider);
            float balance = moving ? energy.FinalBalance : energy.FinalBalanceStationary;
            if (balance >= 0)
                return null;

            targets = [new RepairTarget(microbe, 0, balance, moving)];
            owned = new HashSet<OrganelleDefinition>();
            CollectDefinitions(microbe.Organelles, owned);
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

            var parentTolerances = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(
                multicellular.Tolerances, cells, biomeToConsider, false, null, adjacencyBonuses);
            var resolvedTolerances = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(parentTolerances);
            targets = FindMulticellularRepairTargets(multicellular, moving, biomeToConsider, cache,
                resolvedTolerances);
            if (targets == null)
                return null;

            owned = new HashSet<OrganelleDefinition>();
            foreach (var type in types)
            {
                CollectDefinitions(type.ModifiableOrganelles, owned);
            }
        }
        else
        {
            return null;
        }

        var atp = SimulationParameters.GetCompound(Compound.ATP);

        // Registry order resolves ties independently of the order organelles were placed.
        var definitions = new List<OrganelleDefinition>();
        foreach (var definition in SimulationParameters.Instance.GetAllOrganelles())
        {
            if (!owned.Contains(definition) || (lawk && !definition.LAWK) || UnitCost(baseSpecies, definition) > mp)
                continue;

            bool canPlaceInStage = baseSpecies is MicrobeSpecies ?
                CanPlaceInMicrobeStage(definition) :
                CanPlaceInMulticellularStage(definition);
            if (!canPlaceInStage)
                continue;

            foreach (var process in definition.RunnableProcesses)
            {
                if (process.Process.Outputs.ContainsKey(atp))
                {
                    definitions.Add(definition);
                    break;
                }
            }
        }

        if (definitions.Count == 0)
            return null;

        RepairWorkMemory? workMemory = null;
        var mutants = new List<Mutant>();
        foreach (var target in targets)
        {
            Repair(target, definitions, mp, biomeToConsider, cache, random, mutants, adjacencyBonuses, ref workMemory);
        }

        return mutants.Count == 0 ? null : mutants;
    }

    private static List<RepairTarget>? FindMulticellularRepairTargets(MulticellularSpecies parent, bool moving,
        BiomeConditions biome, SimulationCache cache, ResolvedMicrobeTolerances parentTolerances)
    {
        var types = parent.ModifiableCellTypes;
        List<RepairTarget>? stationaryDeficits = null;
        List<RepairTarget>? movementOnlyDeficits = null;
        for (int i = 0; i < types.Count; ++i)
        {
            var energy = cache.GetEnergyBalanceForCellType(types[i], parent, biome, parentTolerances);
            float balance = moving ? energy.FinalBalance : energy.FinalBalanceStationary;
            if (balance >= 0)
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
        HashSet<OrganelleDefinition> owned)
    {
        for (int i = 0; i < organelles.Count; ++i)
        {
            owned.Add(organelles[i].Definition);
        }
    }

    private static void Repair(RepairTarget target, List<OrganelleDefinition> definitions, double mp,
        BiomeConditions biome, SimulationCache cache, Random random, List<Mutant> mutants,
        ReadOnlySpan<float> adjacencyBonuses, ref RepairWorkMemory? workMemory)
    {
        var cell = target.GetCell(target.Parent);
        var originalOrganelles = cell.ModifiableOrganelles;
        int definitionIndex = FindNextEligibleDefinitionIndex(cell, definitions, 0);
        if (definitionIndex == definitions.Count)
            return;

        // Existing movement organelles keep their positions until after pruning. Default ATP producers have no
        // movement component, so adding them preserves the parent's direction before and after placement.
        var movementDirection = target.Moving ?
            MicrobeInternalCalculations.MaximumSpeedDirection(originalOrganelles) :
            Vector3.Zero;
        var composition = new List<OrganelleTemplate>(originalOrganelles.Count +
            Constants.AUTO_EVO_MAX_MUTATION_RECURSIONS);
        composition.AddRange(originalOrganelles);
        workMemory ??= new RepairWorkMemory();
        RepairPlan primary = default;
        RepairPlan cheapestImprovement = default;

        do
        {
            var definition = definitions[definitionIndex];
            double unitCost = UnitCost(target.Parent, definition);

            // A composition only needs definitions and upgrades. No hexes are placed until a plan is selected.
            var addition = new OrganelleTemplate(definition, default, 0);
            int maxCopies = definition.Unique ? 1 : Constants.AUTO_EVO_MAX_MUTATION_RECURSIONS;
            for (int count = 1; count <= maxCopies; ++count)
            {
                double cost = count * unitCost;
                if (cost > mp)
                    break;

                composition.Add(addition);
                float specialization = MicrobeInternalCalculations.CalculateSpecializationBonus(composition,
                    workMemory.SpecializationCounts);
                float balance = CalculateBalance(target.Parent, cell, composition, specialization, target.Moving,
                    movementDirection, biome, cache, workMemory.Energy, adjacencyBonuses);
                if (balance <= target.ParentBalance)
                    continue;

                var plan = new RepairPlan(definition, count, cost, balance);
                if (plan.IsBetterPrimaryThan(primary))
                    primary = plan;

                if (plan.IsBetterLowCostOptionThan(cheapestImprovement))
                    cheapestImprovement = plan;

                if (balance >= 0)
                    break;
            }

            composition.RemoveRange(originalOrganelles.Count, composition.Count - originalOrganelles.Count);
            definitionIndex = FindNextEligibleDefinitionIndex(cell, definitions, definitionIndex + 1);
        }
        while (definitionIndex < definitions.Count);

        if (primary.Count == 0)
            return;

        AddMutantIfImproved(primary, target, mp, movementDirection, biome, cache, random, mutants, adjacencyBonuses,
            workMemory);
        if (cheapestImprovement.Cost < primary.Cost)
        {
            AddMutantIfImproved(cheapestImprovement, target, mp, movementDirection, biome, cache, random, mutants,
                adjacencyBonuses, workMemory);
        }
    }

    private static int FindNextEligibleDefinitionIndex(ICellDefinition cell, List<OrganelleDefinition> definitions,
        int startIndex)
    {
        for (int i = startIndex; i < definitions.Count; ++i)
        {
            var definition = definitions[i];
            if ((cell.IsBacteria && definition.RequiresNucleus) ||
                definition.IsIncompatibleWithMembrane(cell.MembraneType) ||
                (definition.Unique && HasDefinition(cell.ModifiableOrganelles, definition)))
            {
                continue;
            }

            return i;
        }

        return definitions.Count;
    }

    private static bool HasDefinition(OrganelleLayout<OrganelleTemplate> organelles, OrganelleDefinition definition)
    {
        for (int i = 0; i < organelles.Count; ++i)
        {
            if (organelles[i].Definition == definition)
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

    private static float CalculateBalance(Species species, ICellDefinition cell,
        IReadOnlyList<OrganelleTemplate>? projectedOrganelles, float specialization, bool moving,
        Vector3 movementDirection, BiomeConditions biome, SimulationCache cache, EnergyBalanceInfoSimple energy,
        ReadOnlySpan<float> adjacencyBonuses)
    {
        var organelles = projectedOrganelles ?? cell.ModifiableOrganelles;
        ToleranceResult tolerances;
        if (species is MulticellularSpecies multicellular)
        {
            // Substitute projected organelles in every cell of the edited type. A placed clone already has the edit.
            tolerances = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(species.Tolerances,
                multicellular.ModifiableEditorCells, biome, false,
                projectedOrganelles == null ? null : (cell, projectedOrganelles, specialization),
                adjacencyBonuses);
        }
        else
        {
            tolerances = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(species.Tolerances, organelles,
                specialization, biome);
        }

        var resolved = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);
        energy.Clear();

        // Mutations are new non-player species, including when the parent belongs to the player.
        ProcessSystem.ComputeEnergyBalanceSimple(organelles, biome, resolved, specialization, cell.MembraneType,
            movementDirection, moving, false, cache.WorldSettings, CompoundAmountType.Average, cache, energy);
        return moving ? energy.FinalBalance : energy.FinalBalanceStationary;
    }

    private static void AddMutantIfImproved(RepairPlan plan, RepairTarget target, double remainingMp,
        Vector3 movementDirection, BiomeConditions biome, SimulationCache cache, Random random, List<Mutant> mutants,
        ReadOnlySpan<float> adjacencyBonuses, RepairWorkMemory workMemory)
    {
        Species candidate = target.Parent is MulticellularSpecies multicellular ?
            multicellular.Clone(true, false) :
            ((MicrobeSpecies)target.Parent).Clone(true);
        var cell = target.GetCell(candidate);
        var temporaryHexes = workMemory.TemporaryHexes;
        var temporaryStorage2 = workMemory.TemporaryStorage2;
        var occupiedHexes = workMemory.OccupiedHexes;
        bool recalculateDirectionAfterPlacement = target.Moving && plan.Definition.HasMovementComponent;
        float balance = target.ParentBalance;
        for (int i = 0; i < plan.Count; ++i)
        {
            bool placed = cell is CellType type ?
                AddOrganelle(plan.Definition, Direction.Neutral, type, temporaryHexes, temporaryStorage2, occupiedHexes,
                    random) :
                AddOrganelle(plan.Definition, Direction.Neutral, (MicrobeSpecies)cell, temporaryHexes,
                    temporaryStorage2, occupiedHexes, random);
            if (!placed)
                break;

            remainingMp -= UnitCost(target.Parent, plan.Definition);
            cell.CellTypeSpecializationBonus = MicrobeInternalCalculations.CalculateSpecializationBonus(
                cell.ModifiableOrganelles, workMemory.SpecializationCounts);
            if (recalculateDirectionAfterPlacement)
                movementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(cell.ModifiableOrganelles);

            balance = CalculateBalance(candidate, cell, null, cell.CellTypeSpecializationBonus,
                target.Moving, movementDirection, biome, cache, workMemory.Energy, adjacencyBonuses);
            if (balance >= 0)
                break;
        }

        if (balance > target.ParentBalance)
            mutants.Add(new Mutant(candidate, remainingMp));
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

    private readonly record struct RepairPlan(OrganelleDefinition Definition, int Count, double Cost,
        float EstimatedBalance)
    {
        public bool IsBetterPrimaryThan(RepairPlan other)
        {
            if (other.Count == 0)
                return true;

            if (EstimatedBalance >= 0)
                return other.EstimatedBalance < 0 || Cost < other.Cost;

            return EstimatedBalance > other.EstimatedBalance ||
                (EstimatedBalance == other.EstimatedBalance && Cost < other.Cost);
        }

        public bool IsBetterLowCostOptionThan(RepairPlan other)
        {
            return other.Count == 0 || Cost < other.Cost ||
                (Cost == other.Cost && EstimatedBalance > other.EstimatedBalance);
        }
    }

    /// <summary>
    ///   Temporary storage shared by successive composition evaluations and candidate placements within one
    ///   <see cref="MutationsOf"/> call. Placement buffers are allocated when a plan is selected.
    /// </summary>
    private sealed class RepairWorkMemory
    {
        public Dictionary<OrganelleDefinition, int> SpecializationCounts { get; } = new();

        public EnergyBalanceInfoSimple Energy { get; } = new();

        /// <summary>
        ///   Rotated hex offsets of one organelle, refilled when the layout examines another organelle.
        /// </summary>
        public List<Hex> TemporaryHexes => field ??= new List<Hex>();

        /// <summary>
        ///   Second scratch list required by the layout placement API. It must be distinct from the first.
        /// </summary>
        public List<Hex> TemporaryStorage2 => field ??= new List<Hex>();

        /// <summary>
        ///   Occupied positions in the current layout, rebuilt for each placement search.
        /// </summary>
        public HashSet<Hex> OccupiedHexes => field ??= new HashSet<Hex>();
    }
}
