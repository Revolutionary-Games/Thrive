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
        if (baseSpecies is not MicrobeSpecies parent)
            return null;

        bool moving = parent.Behaviour.Activity >= Constants.SESSILE_ACTIVITY_THRESHOLD;
        var parentEnergy = cache.GetEnergyBalanceForSpecies(parent, biomeToConsider);
        float parentBalance = moving ? parentEnergy.FinalBalance : parentEnergy.FinalBalanceStationary;
        if (parentBalance >= 0)
            return null;

        var originalOrganelles = parent.Organelles;
        var owned = new HashSet<OrganelleDefinition>();
        for (int i = 0; i < originalOrganelles.Count; ++i)
        {
            owned.Add(originalOrganelles[i].Definition);
        }

        var atp = SimulationParameters.GetCompound(Compound.ATP);

        // Registry order resolves ties independently of the order organelles were placed.
        using var definitions = SimulationParameters.Instance.GetAllOrganelles().GetEnumerator();
        if (!MoveToNextEligibleDefinition(definitions, parent, owned, atp, lawk, mp))
            return null;

        // Existing movement organelles keep their positions until after pruning. Default ATP producers have no
        // movement component, so adding them preserves the parent's direction before and after placement.
        var movementDirection = moving ?
            MicrobeInternalCalculations.MaximumSpeedDirection(originalOrganelles) :
            Vector3.Zero;
        var composition = new List<OrganelleTemplate>(originalOrganelles.Count +
            Constants.AUTO_EVO_MAX_MUTATION_RECURSIONS);
        composition.AddRange(originalOrganelles);
        var workMemory = new RepairWorkMemory();
        RepairPlan primary = default;
        RepairPlan cheapest = default;

        do
        {
            var definition = definitions.Current;

            // A composition only needs definitions and upgrades. No hexes are placed until a plan is selected.
            var addition = new OrganelleTemplate(definition, default, 0);
            for (int count = 1; count <= Constants.AUTO_EVO_MAX_MUTATION_RECURSIONS; ++count)
            {
                double cost = count * definition.MPCost;
                if (cost > mp)
                    break;

                composition.Add(addition);
                float specialization = MicrobeInternalCalculations.CalculateSpecializationBonus(composition,
                    workMemory.SpecializationCounts);
                float balance = CalculateBalance(parent, composition, specialization, moving, movementDirection,
                    biomeToConsider, cache, workMemory.Energy);
                if (balance <= parentBalance)
                    continue;

                var plan = new RepairPlan(definition, count, cost, balance);
                if (plan.IsBetterPrimaryThan(primary))
                    primary = plan;

                if (cheapest.Count == 0 || cost < cheapest.Cost ||
                    (cost == cheapest.Cost && balance > cheapest.Balance))
                {
                    cheapest = plan;
                }

                if (balance >= 0)
                    break;
            }

            composition.RemoveRange(originalOrganelles.Count, composition.Count - originalOrganelles.Count);
        }
        while (MoveToNextEligibleDefinition(definitions, parent, owned, atp, lawk, mp));

        if (primary.Count == 0)
            return null;

        var mutants = new List<Mutant>(2);
        ApplyRepair(primary, parent, mp, parentBalance, moving, movementDirection, biomeToConsider, cache, random,
            mutants, workMemory);
        if (cheapest.Cost < primary.Cost)
        {
            ApplyRepair(cheapest, parent, mp, parentBalance, moving, movementDirection, biomeToConsider, cache, random,
                mutants, workMemory);
        }

        return mutants.Count == 0 ? null : mutants;
    }

    private static bool MoveToNextEligibleDefinition(IEnumerator<OrganelleDefinition> definitions,
        MicrobeSpecies parent, HashSet<OrganelleDefinition> owned, CompoundDefinition atp, bool lawk, double mp)
    {
        while (definitions.MoveNext())
        {
            var definition = definitions.Current;
            if (!owned.Contains(definition) || !definition.AutoEvoCanPlace || (lawk && !definition.LAWK) ||
                definition.Unique || (parent.IsBacteria && definition.RequiresNucleus) ||
                definition.IsIncompatibleWithMembrane(parent.MembraneType) || definition.MPCost > mp ||
                definition.EditorButtonGroup is OrganelleDefinition.OrganelleGroup.Multicellular
                    or OrganelleDefinition.OrganelleGroup.Macroscopic)
            {
                continue;
            }

            foreach (var process in definition.RunnableProcesses)
            {
                if (process.Process.Outputs.ContainsKey(atp))
                    return true;
            }
        }

        return false;
    }

    private static float CalculateBalance(MicrobeSpecies species, IReadOnlyList<OrganelleTemplate> organelles,
        float specialization, bool moving, Vector3 movementDirection, BiomeConditions biome, SimulationCache cache,
        EnergyBalanceInfoSimple energy)
    {
        var tolerances = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(species.Tolerances, organelles,
            specialization, biome);
        var resolved = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);
        energy.Clear();

        // Mutations are new non-player species, including when the parent belongs to the player.
        ProcessSystem.ComputeEnergyBalanceSimple(organelles, biome, resolved, specialization, species.MembraneType,
            movementDirection, moving, false, cache.WorldSettings, CompoundAmountType.Average, cache, energy);
        return moving ? energy.FinalBalance : energy.FinalBalanceStationary;
    }

    private static void ApplyRepair(RepairPlan plan, MicrobeSpecies parent, double remainingMp, float parentBalance,
        bool moving, Vector3 movementDirection, BiomeConditions biome, SimulationCache cache, Random random,
        List<Mutant> mutants, RepairWorkMemory workMemory)
    {
        var candidate = parent.Clone(true);
        bool recalculateDirectionAfterPlacement = moving && plan.Definition.HasMovementComponent;
        float balance = parentBalance;
        for (int i = 0; i < plan.Count; ++i)
        {
            if (!AddOrganelle(plan.Definition, Direction.Neutral, candidate, workMemory.TemporaryHexes,
                    workMemory.TemporaryStorage2, workMemory.OccupiedHexes, random))
            {
                break;
            }

            remainingMp -= plan.Definition.MPCost;
            candidate.CellTypeSpecializationBonus = MicrobeInternalCalculations.CalculateSpecializationBonus(
                candidate.Organelles, workMemory.SpecializationCounts);
            if (recalculateDirectionAfterPlacement)
                movementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(candidate.Organelles);

            balance = CalculateBalance(candidate, candidate.Organelles, candidate.CellTypeSpecializationBonus,
                moving, movementDirection, biome, cache, workMemory.Energy);
            if (balance >= 0)
                break;
        }

        if (balance > parentBalance)
            mutants.Add(new Mutant(candidate, remainingMp));
    }

    private readonly record struct RepairPlan(OrganelleDefinition Definition, int Count, double Cost, float Balance)
    {
        public bool IsBetterPrimaryThan(RepairPlan other)
        {
            if (other.Count == 0)
                return true;

            if (Balance >= 0)
                return other.Balance < 0 || Cost < other.Cost;

            return Balance > other.Balance || (Balance == other.Balance && Cost < other.Cost);
        }
    }

    /// <summary>
    ///   Temporary storage shared by successive composition evaluations and candidate placements within one
    ///   <see cref="MutationsOf"/> call. Placement buffers are allocated when a plan is selected.
    /// </summary>
    private sealed class RepairWorkMemory
    {
        private List<Hex>? temporaryHexes;
        private List<Hex>? temporaryStorage2;
        private HashSet<Hex>? occupiedHexes;

        public Dictionary<OrganelleDefinition, int> SpecializationCounts { get; } = new();

        public EnergyBalanceInfoSimple Energy { get; } = new();

        /// <summary>
        ///   Rotated hex offsets of one organelle, refilled when the layout examines another organelle.
        /// </summary>
        public List<Hex> TemporaryHexes => temporaryHexes ??= new List<Hex>();

        /// <summary>
        ///   Second scratch list required by the layout placement API. It must be distinct from the first.
        /// </summary>
        public List<Hex> TemporaryStorage2 => temporaryStorage2 ??= new List<Hex>();

        /// <summary>
        ///   Occupied positions in the current layout, rebuilt for each placement search.
        /// </summary>
        public HashSet<Hex> OccupiedHexes => occupiedHexes ??= new HashSet<Hex>();
    }
}
