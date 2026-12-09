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
        if (baseSpecies is not MicrobeSpecies parent)
            return null;

        bool moving = parent.Behaviour.Activity >= Constants.SESSILE_ACTIVITY_THRESHOLD;
        var parentEnergy = cache.GetEnergyBalanceForSpecies(parent, biomeToConsider);
        float parentBalance = moving ? parentEnergy.FinalBalance : parentEnergy.FinalBalanceStationary;
        if (parentBalance > 0)
            return null;

        // Record which organelle types this species already has, for later use.
        var originalOrganelles = parent.Organelles;

        // Repair can only copy organelle types already present in the parent.
        var ownedOrganelleDefinitions = new HashSet<OrganelleDefinition>();
        for (int i = 0; i < originalOrganelles.Count; ++i)
        {
            ownedOrganelleDefinitions.Add(originalOrganelles[i].Definition);
        }

        var atp = SimulationParameters.GetCompound(Compound.ATP);
        RepairWorkMemory? workMemory = null;
        List<Mutant>? mutants = null;

        // Keep the order of candidates independent of the order organelles were placed in the parent.
        foreach (var definition in SimulationParameters.Instance.GetAllOrganelles())
        {
            if (!ownedOrganelleDefinitions.Contains(definition) || !CanPlaceInMicrobeStage(definition) ||
                (lawk && !definition.LAWK) || definition.Unique || (parent.IsBacteria && definition.RequiresNucleus) ||
                definition.IsIncompatibleWithMembrane(parent.MembraneType) || definition.MPCost > mp ||
                !definition.HasDefaultProcessOutput(atp))
            {
                continue;
            }

            // Movement direction selects the flagella that consume ATP. Default ATP producers preserve the direction.
            workMemory ??= new RepairWorkMemory(moving ?
                MicrobeInternalCalculations.MaximumSpeedDirection(parent.Organelles) :
                Vector3.Zero);

            if (TryRepair(parent, definition, mp, parentBalance, moving, biomeToConsider, cache, random,
                    workMemory, out var mutant))
            {
                mutants ??= new List<Mutant>();
                mutants.Add(mutant);
            }
        }

        return mutants;
    }

    private static bool TryRepair(MicrobeSpecies parent, OrganelleDefinition definition, double remainingMp,
        float parentBalance, bool moving, BiomeConditions biome, SimulationCache cache, Random random,
        RepairWorkMemory workMemory, out Mutant mutant)
    {
        var candidate = parent.Clone(true);
        var organelles = candidate.Organelles;
        var movementDirection = workMemory.ParentMovementDirection;
        float bestBalance = parentBalance;
        int bestOrganelleCount = 0;
        double bestRemainingMp = remainingMp;
        float bestSpecialization = candidate.CellTypeSpecializationBonus;

        while (remainingMp >= definition.MPCost &&
               AddOrganelle(definition, Direction.Neutral, candidate, workMemory.TemporaryHexes,
                   workMemory.TemporaryStorage2, workMemory.OccupiedHexes, random))
        {
            remainingMp -= definition.MPCost;
            candidate.CellTypeSpecializationBonus =
                MicrobeInternalCalculations.CalculateSpecializationBonus(organelles, workMemory.SpecializationCounts);

            // A new movement component can change the fastest direction after each placement.
            if (moving && definition.HasMovementComponent)
                movementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(organelles);

            float balance = CalculateBalance(candidate, moving, movementDirection, biome, cache, workMemory);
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
                bestSpecialization = candidate.CellTypeSpecializationBonus;
            }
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

        candidate.CellTypeSpecializationBonus = bestSpecialization;
        mutant = new Mutant(candidate, bestRemainingMp);
        return true;
    }

    private static float CalculateBalance(MicrobeSpecies candidate, bool moving, Vector3 movementDirection,
        BiomeConditions biome, SimulationCache cache, RepairWorkMemory workMemory)
    {
        var specialization = candidate.CellTypeSpecializationBonus;
        var tolerances = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(candidate.Tolerances,
            candidate.Organelles, specialization, biome);
        var resolved = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);

        var energy = workMemory.Energy;
        energy.Clear();

        // The candidate changes after each placement, so its supply limits can't come from the cache
        var supplySolver = workMemory.SupplySolver;
        supplySolver.Begin(biome);
        supplySolver.AddOrganelles(candidate.Organelles, resolved.ProcessSpeedModifier * specialization, 0);
        supplySolver.Solve(CompoundAmountType.Average, workMemory.SupplyLimits);

        // Mutations are new non-player species, including when the parent belongs to the player.
        ProcessSystem.ComputeEnergyBalanceSimple(candidate.Organelles, biome, resolved, specialization,
            candidate.MembraneType, movementDirection, moving, false, cache.WorldSettings, CompoundAmountType.Average,
            workMemory.SupplyLimits, cache, energy);
        return moving ? energy.FinalBalance : energy.FinalBalanceStationary;
    }

    /// <summary>
    ///   Temporary storage shared across the organelle types tried by one call to <see cref="MutationsOf"/>.
    /// </summary>
    private sealed class RepairWorkMemory(Vector3 parentMovementDirection)
    {
        public Vector3 ParentMovementDirection { get; } = parentMovementDirection;

        public Dictionary<OrganelleDefinition, int> SpecializationCounts { get; } = new();

        public EnergyBalanceInfoSimple Energy { get; } = new();

        public SelfSupplySolver SupplySolver { get; } = new();

        public SelfSupplyLimits SupplyLimits { get; } = new();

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
