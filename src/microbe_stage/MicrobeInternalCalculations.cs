using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using Components;
using Godot;
using Systems;
using BitOperations = System.Numerics.BitOperations;

public static class MicrobeInternalCalculations
{
    private const float MEMBRANE_MARGIN_DISC_AREA =
        MathF.PI * Constants.MEMBRANE_ROOM_FOR_ORGANELLES * Constants.MEMBRANE_ROOM_FOR_ORGANELLES;

    public static Vector3 MaximumSpeedDirection(IReadOnlyList<OrganelleTemplate> organelles)
    {
        Vector3 maximumMovementDirection = Vector3.Zero;

        var organelleCount = organelles.Count;

        for (int i = 0; i < organelleCount; ++i)
        {
            var organelle = organelles[i];

            if (!organelle.Definition.HasMovementComponent)
                continue;

            maximumMovementDirection += GetOrganelleDirection(organelle);
        }

        // After calculating the sum of all organelle directions we subtract the movement components which
        // are symmetric, and we choose the one that would benefit the max-speed the most.
        for (int i = 0; i < organelleCount; ++i)
        {
            var organelle = organelles[i];

            if (!organelle.Definition.HasMovementComponent)
                continue;

            maximumMovementDirection = ChooseFromSymmetricFlagella(organelles, organelle, maximumMovementDirection);
        }

        // If the flagella are positioned symmetrically we assume the forward position as default
        if (maximumMovementDirection == Vector3.Zero)
            return Vector3.Forward;

        return maximumMovementDirection;
    }

    public static Vector3 MaximumSpeedDirection(IReadOnlyCollection<IReadOnlyOrganelleTemplate> organelles)
    {
        Vector3 maximumMovementDirection = Vector3.Zero;

        foreach (var organelle in organelles)
        {
            if (!organelle.Definition.HasMovementComponent)
                continue;

            maximumMovementDirection += GetOrganelleDirection(organelle);
        }

        // After calculating the sum of all organelle directions we subtract the movement components which
        // are symmetric, and we choose the one that would benefit the max-speed the most.
        foreach (var organelle in organelles)
        {
            if (!organelle.Definition.HasMovementComponent)
                continue;

            maximumMovementDirection = ChooseFromSymmetricFlagella(organelles, organelle, maximumMovementDirection);
        }

        // If the flagella are positioned symmetrically we assume the forward position as default
        if (maximumMovementDirection == Vector3.Zero)
            return Vector3.Forward;

        return maximumMovementDirection;
    }

    public static Vector3 GetOrganelleDirection(IReadOnlyOrganelleTemplate organelle)
    {
        return CellPropertiesHelpers.CalculateExternalOrganelleDirectionToMiddle(organelle.Position,
            organelle.Orientation).Normalized();
    }

    public static Vector3 CalculateCenterOfMass<T>(IReadOnlyList<T> organelles, Hex positionOffset = default)
        where T : IReadOnlyPositionedOrganelle
    {
        // TODO: this used to weigh the center position based on the organelle masses, this is no longer possible
        // to do as simply
        // float totalMass = 0;
        int count = 0;
        Vector3 weightedSum = Vector3.Zero;

        // NOTE: if this is modified, the below variant also needs changes

        // TODO: shouldn't this take multihex organelles into account?
        var listLength = organelles.Count;

        // We have two variant loops to make the much more common case of no offset faster by avoiding subtracting
        // zero from a bunch of positions.
        if (positionOffset == default)
        {
            for (int i = 0; i < listLength; ++i)
            {
                // totalMass += organelle.Definition.Mass;
                ++count;
                weightedSum += Hex.AxialToCartesian(organelles[i].Position) /* * organelle.Definition.Mass*/;
            }
        }
        else
        {
            for (int i = 0; i < listLength; ++i)
            {
                // totalMass += organelle.Definition.Mass;
                ++count;
                weightedSum += Hex.AxialToCartesian(organelles[i].Position - positionOffset)
                    /* * organelle.Definition.Mass*/;
            }
        }

        if (count == 0)
            return new Vector3(0, 0, 0);

        weightedSum /= count;

        // Truncate towards zero to avoid layout shifts.
        // This is not a technically correct result as this will round some small changes to 0, however, this is
        // needed to not end up with oscillations around like (-1, 0), (0, -1) loops, which cause errors in
        // multicellular.
        // The reason is that our hex size does not match up with integer coordinates, so theoretically values like
        // 0.9 should not round to zero, but using rounding here results in still problems with the repositioning
        // infinitely moving around the 0, 0 point.
        return new Vector3((int)weightedSum.X, weightedSum.Y, (int)weightedSum.Z);
    }

    public static Vector3 CalculateCenterOfMass<T>(IReadOnlyCollection<T> organelles)
        where T : IReadOnlyPositionedOrganelle
    {
        // Implementation variant that doesn't get an index accessor. See the above method for comments.
        int count = 0;
        Vector3 weightedSum = Vector3.Zero;

        foreach (var organelle in organelles)
        {
            // totalMass += organelle.Definition.Mass;
            ++count;
            weightedSum += Hex.AxialToCartesian(organelle.Position) /* * organelle.Definition.Mass*/;
        }

        if (count == 0)
            return new Vector3(0, 0, 0);

        weightedSum /= count;
        return new Vector3((int)weightedSum.X, weightedSum.Y, (int)weightedSum.Z);
    }

    public static float GetTotalNominalCapacity(IEnumerable<OrganelleTemplate> organelles,
        float totalSpecializationBonus, StorageValueBreakdown? breakdown = null)
    {
        float capacity = 0;
        foreach (var organelle in organelles)
        {
            capacity += GetNominalCapacityForOrganelle(organelle.Definition, organelle.Upgrades,
                totalSpecializationBonus, breakdown);
        }

        return capacity;
    }

    public static Dictionary<Compound, float> GetTotalSpecificCapacity(IReadOnlyList<OrganelleTemplate> organelles,
        float totalSpecializationBonus, out float nominalCapacity, StorageValueBreakdown? breakdown = null)
    {
        var totalNominalCap = GetTotalNominalCapacity(organelles, totalSpecializationBonus, breakdown);
        nominalCapacity = totalNominalCap;

        var capacities = new Dictionary<Compound, float>();

        AddSpecificCapacity(organelles, capacities, totalSpecializationBonus, breakdown);

        return capacities;
    }

    public static void AddSpecificCapacity(IReadOnlyList<OrganelleTemplate> organelles,
        Dictionary<Compound, float> capacities, float totalSpecializationBonus, StorageValueBreakdown? breakdown)
    {
        var count = organelles.Count;

        // Update the variant of this logic in UpdateSpecificCapacities if changes are made
        for (int i = 0; i < count; ++i)
        {
            var organelle = organelles[i];

            var specificCapacity = GetAdditionalCapacityForOrganelle(organelle.Definition, organelle.Upgrades,
                totalSpecializationBonus, breakdown);

            if (specificCapacity.Compound == Compound.Invalid)
                continue;

            // If this is updated the code in CompoundBag.AddSpecificCapacityForCompound must also be updated
            capacities.TryGetValue(specificCapacity.Compound, out var currentCapacity);
            capacities[specificCapacity.Compound] = currentCapacity + specificCapacity.Capacity;
        }
    }

    /// <summary>
    ///   Variant of <see cref="GetTotalSpecificCapacity"/> to update spawned microbe stats. The used
    ///   <see cref="CompoundBag"/> must already have the correct nominal capacity set for this to work correctly.
    /// </summary>
    /// <param name="compoundBag">Target compound bag to set info in (this doesn't update nominal capacity)</param>
    /// <param name="organelles">Organelles to find specific capacity from</param>
    /// <param name="totalSpecializationBonus">
    ///   The cell specialization bonus for this microbe/cell, including adjacency when relevant
    /// </param>
    public static void UpdateSpecificCapacities(CompoundBag compoundBag, IReadOnlyList<PlacedOrganelle> organelles,
        float totalSpecializationBonus)
    {
        compoundBag.ClearSpecificCapacities();

        int count = organelles.Count;
        for (int i = 0; i < count; ++i)
        {
            var organelle = organelles[i];
            var specificCapacity = GetAdditionalCapacityForOrganelle(organelle.Definition, organelle.Upgrades,
                totalSpecializationBonus);

            if (specificCapacity.Compound == Compound.Invalid)
                continue;

            compoundBag.AddSpecificCapacityForCompound(specificCapacity.Compound, specificCapacity.Capacity);
        }
    }

    public static float GetNominalCapacityForOrganelle(OrganelleDefinition definition,
        IReadOnlyOrganelleUpgrades? upgrades, float totalSpecializationBonus, StorageValueBreakdown? breakdown = null)
    {
        if (upgrades?.CustomUpgradeData is StorageComponentUpgrades storage &&
            storage.SpecializedFor != Compound.Invalid)
        {
            return 0;
        }

        if (definition.Components.Storage == null)
            return 0;

        float total = definition.Components.Storage!.Capacity * totalSpecializationBonus;

        if (breakdown != null)
        {
            breakdown.NominalStorage.Total += total;
            breakdown.NominalStorage.Base += definition.Components.Storage!.Capacity;
            breakdown.NominalStorage.Specialization += total - definition.Components.Storage!.Capacity;
        }

        return total;
    }

    public static (Compound Compound, float Capacity)
        GetAdditionalCapacityForOrganelle(OrganelleDefinition definition, IReadOnlyOrganelleUpgrades? upgrades,
            float totalSpecializationBonus, StorageValueBreakdown? breakdown = null)
    {
        if (definition.Components.Storage == null)
            return (Compound.Invalid, 0);

        if (upgrades?.CustomUpgradeData is StorageComponentUpgrades storage &&
            storage.SpecializedFor != Compound.Invalid)
        {
            var specialization = storage.SpecializedFor;
            var capacity = definition.Components.Storage!.Capacity;
            var extraCapacity = capacity * Constants.VACUOLE_SPECIALIZED_MULTIPLIER;

            breakdown?.Add(specialization, extraCapacity, totalSpecializationBonus);

            return (specialization, extraCapacity * totalSpecializationBonus);
        }

        return (Compound.Invalid, 0);
    }

    public static float CalculateCapacity(IEnumerable<OrganelleTemplate> organelles)
    {
        return organelles.Where(o => o.Definition.Components.Storage != null)
            .Sum(o => o.Definition.Components.Storage!.Capacity);
    }

    // TODO: maybe this should return a ValueTask as this is getting pretty computation intensive
    /// <summary>
    ///   Calculates the speed for a cell.
    /// </summary>
    /// <param name="organelles">The organelles the cell has with their positions for the calculations</param>
    /// <param name="membraneType">The membrane type for this cell</param>
    /// <param name="membraneRigidity">The membrane rigidity for this cell</param>
    /// <param name="isBacteria">True if this cell does not have a nucleus</param>
    /// <param name="totalSpecializationBonus">
    ///   Total bonus that organelles should get to their functioning. This includes the cell specialization bonus,
    ///   but potentially also cell adjacency and axon bonuses.
    /// </param>
    /// <param name="useEstimate">
    ///   Getting the exact mass requires a membrane outline and a collision shape. Building these for every
    ///   Auto-Evo candidate takes too long. Set this to true to estimate mass from the organelle layout and densities.
    /// </param>
    /// <returns>
    ///   A single speed value taking into account both thrust and drag.
    /// </returns>
    public static float CalculateSpeed(IReadOnlyList<OrganelleTemplate> organelles, MembraneType membraneType,
        float membraneRigidity, bool isBacteria, float totalSpecializationBonus, bool useEstimate = false)
    {
        var force = CalculateMovementForce(organelles, membraneType, membraneRigidity, isBacteria,
            totalSpecializationBonus, out int hexCount);
        var mass = useEstimate ?
            EstimateShapeMass(organelles, hexCount, isBacteria) :
            CalculateShapeMass(organelles, membraneType, isBacteria);
        return force / mass;
    }

    /// <summary>
    ///   Calculates a microbe species' base speed using its organelle layout and membrane properties.
    /// </summary>
    /// <param name="species">The species to calculate speed for</param>
    /// <param name="useEstimate">
    ///   True to estimate mass from the organelle layout and densities. False to use the collision shape's mass.
    /// </param>
    public static float CalculateSpeed(MicrobeSpecies species, bool useEstimate = false)
    {
        return CalculateSpeed(species.Organelles.Organelles, species.MembraneType, species.MembraneRigidity,
            species.IsBacteria, species.CellTypeSpecializationBonus, useEstimate);
    }

    public static float CalculateShapeMass(IReadOnlyList<OrganelleTemplate> organelles, MembraneType membraneType,
        bool isBacteria)
    {
        var averageDensity = CalculateAverageDensity(organelles);

        var membraneShape = MembraneComputationHelpers.GetOrComputeMembraneShape(organelles, membraneType);

        var shape = PhysicsShape.GetOrCreateMicrobeShape(membraneShape.Vertices2D, membraneShape.VertexCount,
            averageDensity, isBacteria);

        return shape.GetMass();
    }

    public static float CalculateBaseMovement(MembraneType membraneType, float membraneRigidity, int hexCount,
        bool isBacteria)
    {
        var movement = Constants.BASE_MOVEMENT_FORCE;

        // Extra movement from organelles
        movement += Math.Clamp(hexCount - Constants.BASE_MOVEMENT_EXTRA_HEX_START, 0,
                Constants.BASE_MOVEMENT_EXTRA_HEX_END - Constants.BASE_MOVEMENT_EXTRA_HEX_START) *
            Constants.BASE_MOVEMENT_PER_HEX;

        // Apply membrane adjustment
        movement *= membraneType.MovementFactor - membraneRigidity * Constants.MEMBRANE_RIGIDITY_BASE_MOBILITY_MODIFIER;

        if (!isBacteria)
            movement *= Constants.EUKARYOTIC_MOVEMENT_FORCE_MULTIPLIER;

        return movement;
    }

    public static float SpeedToUserReadableNumber(float rawSpeed)
    {
        return rawSpeed * 100;
    }

    public static float CalculateHealth(ResolvedMicrobeTolerances tolerances, MembraneType membrane, float rigidity)
    {
        var maxHitpoints = membrane.Hitpoints + rigidity * Constants.MEMBRANE_RIGIDITY_HITPOINTS_MODIFIER;

        // Tolerances affect health
        maxHitpoints *= tolerances.HealthModifier;

        return maxHitpoints;
    }

    /// <summary>
    ///   Calculates the rotation speed for a cell. Note that higher value means slower rotation.
    /// </summary>
    /// <param name="organelles">The organelles the cell has with their positions for the calculations</param>
    /// <param name="totalOrganelleBonus">
    ///   Total bonus that organelles should get to their functioning. This includes the cell specialization bonus,
    ///   but potentially also cell adjacency and axon bonuses.
    /// </param>
    /// <param name="baseRotationMultiplier">Bonus to base rotation (not organelles) right now just actomyosin</param>
    /// <returns>
    ///   The rotation speed value for putting in <see cref="Components.OrganelleContainer.RotationSpeed"/>
    /// </returns>
    public static float CalculateRotationSpeed(IReadOnlyList<IPositionedOrganelle> organelles,
        float totalOrganelleBonus, float baseRotationMultiplier = 1.0f)
    {
        // TODO: it would be very nice to be able to switch this back to a more physically accurate calculation using
        // the real physics shape here
        // shape.TestYRotationInertiaFactor()

        float inertia = 1;
        float ciliaFactor = 0;

        int count = organelles.Count;

        // Simple moment of inertia calculation. Note that it is mass multiplied by square of the distance, so we can
        // use the cheaper distance calculations
        for (int i = 0; i < count; ++i)
        {
            var organelle = organelles[i];

            // TODO: should this be switched to calculate things per-hex instead of just organelle center positions?
            var distance = Hex.AxialToCartesian(organelle.Position).LengthSquared();

            inertia += distance * organelle.Definition.HexCount * organelle.Definition.Density *
                organelle.Definition.RelativeDensityVolume * Constants.CELL_ROTATION_RADIUS_FACTOR;

            if (organelle.Definition.HasCiliaComponent)
            {
                ciliaFactor += Constants.CILIA_ROTATION_FACTOR + distance * Constants.CILIA_RADIUS_FACTOR_MULTIPLIER;
            }
        }

        ciliaFactor *= totalOrganelleBonus;

        return inertia / ((Constants.CELL_ROTATION_INFLECTION_INERTIA + inertia) * baseRotationMultiplier + ciliaFactor)
            * Constants.CELL_MAX_ROTATION + Constants.CELL_MIN_ROTATION / baseRotationMultiplier;
    }

    /// <summary>
    ///   Converts the speed from <see cref="CalculateRotationSpeed"/> to a user displayable form
    /// </summary>
    /// <param name="rawSpeed">The raw speed value</param>
    /// <returns>Converted value to be shown in the GUI</returns>
    public static float RotationSpeedToUserReadableNumber(float rawSpeed)
    {
        return 1 / rawSpeed * 100;
    }

    public static float CalculateAverageDensity(IEnumerable<IPositionedOrganelle> organelles)
    {
        var density = new CellDensityAccumulator();
        foreach (var organelle in organelles)
        {
            density.Add(organelle.Definition);
        }

        return density.AverageDensity;
    }

    public static float CalculateDigestionSpeed(int enzymeCount, float totalSpecializationBonus)
    {
        var amount = Constants.ENGULF_COMPOUND_ABSORBING_PER_SECOND;
        var buff = amount * Constants.ENZYME_DIGESTION_SPEED_UP_FRACTION * enzymeCount * totalSpecializationBonus;

        return amount + buff;
    }

    public static float CalculateTotalDigestionSpeed(IEnumerable<OrganelleTemplate> organelles,
        float totalSpecializationBonus)
    {
        var multiplier = 0;
        foreach (var organelle in organelles)
        {
            if (organelle.Definition.HasComponentFactory<LysosomeComponentFactory>())
                ++multiplier;
        }

        return CalculateDigestionSpeed(multiplier, totalSpecializationBonus);
    }

    public static float CalculateDigestionEfficiency(int enzymeCount, float totalSpecializationBonus)
    {
        var absorption = Constants.ENGULF_BASE_COMPOUND_ABSORPTION_YIELD;
        var buff = absorption * Constants.ENZYME_DIGESTION_EFFICIENCY_BUFF_FRACTION * enzymeCount *
            totalSpecializationBonus;

        return Math.Clamp(absorption + buff, 0.0f, Constants.ENZYME_DIGESTION_EFFICIENCY_MAXIMUM);
    }

    /// <summary>
    ///   Returns the efficiency of all enzymes present in the given organelles.
    /// </summary>
    public static Dictionary<Enzyme, float> CalculateDigestionEfficiencies(IEnumerable<OrganelleTemplate> organelles,
        float totalSpecializationBonus)
    {
        var enzymes = new Dictionary<Enzyme, int>();
        var result = new Dictionary<Enzyme, float>();

        var lipase = SimulationParameters.Instance.GetEnzyme(Constants.LIPASE_ENZYME);

        foreach (var organelle in organelles)
        {
            if (!organelle.Definition.HasComponentFactory<LysosomeComponentFactory>())
                continue;

            var configuration = organelle.Upgrades?.CustomUpgradeData;
            var upgrades = configuration as LysosomeUpgrades;
            var enzyme = upgrades == null ? lipase : upgrades.Enzyme;

            enzymes.TryGetValue(enzyme, out int count);
            enzymes[enzyme] = count + 1;
        }

        result[lipase] = CalculateDigestionEfficiency(0, totalSpecializationBonus);

        foreach (var enzyme in enzymes)
        {
            result[enzyme.Key] = CalculateDigestionEfficiency(enzyme.Value, totalSpecializationBonus);
        }

        return result;
    }

    public static (int AmmoniaCost, int PhosphatesCost) CalculateOrganellesCosts(
        IEnumerable<OrganelleTemplate> organelles)
    {
        float ammoniaCostTotal = 0;
        float phosphatesCostTotal = 0;

        foreach (var organelle in organelles)
        {
            ammoniaCostTotal += organelle.Definition.InitialComposition.GetValueOrDefault(Compound.Ammonia, 0);
            phosphatesCostTotal += organelle.Definition.InitialComposition.GetValueOrDefault(Compound.Phosphates, 0);
        }

        return ((int)ammoniaCostTotal, (int)phosphatesCostTotal);
    }

    /// <summary>
    ///   Gives bonus compounds if time is close to night. This is done to compensate spawning stuff close to night to
    ///   fill them up as if they had been spawned earlier.
    /// </summary>
    /// <param name="compoundReceiver">
    ///   Compound bag to add the extra compounds to. Note that this gets the compounds added using a special method
    ///   that allows initial compound adding when things aren't fully set up yet.
    /// </param>
    /// <param name="fillTimes">
    ///   Info from <see cref="CalculateDayVaryingCompoundsFillTimes"/> used to determine how much compounds to give
    /// </param>
    /// <param name="lightLevel">Used to access current time</param>
    public static void GiveNearNightInitialCompoundBuff(CompoundBag compoundReceiver,
        Dictionary<Compound, (float TimeToFill, float Storage)> fillTimes, IDaylightInfo lightLevel)
    {
        var untilNight = lightLevel.SecondsUntilNightStart;

        if (untilNight > Constants.INITIAL_RESOURCE_BUFF_WHEN_NIGHT_CLOSER_THAN)
            return;

        // Night is close enough to give resources
        foreach (var fillTime in fillTimes)
        {
            var (timeToFill, totalToFill) = fillTime.Value;

            var timeToGive = timeToFill;

            // Compensate for the still remaining time (when it is not night yet)
            if (untilNight > 0)
                timeToGive -= untilNight;

            // TODO: give slightly less resources when it is starting to be early morning

            // Don't give resources for ridiculously long fill up times
            timeToGive = Math.Min(Constants.NIGHT_RESOURCE_BUFF_MAX_FILL_SECONDS, timeToGive);

            var compoundAmount = totalToFill * (timeToGive / timeToFill);

            compoundReceiver.AddExtraInitialCompoundIfUnderStorageLimit(fillTime.Key, compoundAmount);
        }
    }

    /// <summary>
    ///   Calculates how long it takes to fill up on compounds that vary throughout the day
    /// </summary>
    /// <returns>
    ///   Dictionary mapping compounds to a tuple telling how long it takes to fill and what the storage capacity for
    ///   that compound is
    /// </returns>
    public static Dictionary<Compound, (float TimeToFill, float Storage)> CalculateDayVaryingCompoundsFillTimes(
        IReadOnlyList<OrganelleTemplate> organelles, MembraneType membraneType, bool moving, bool playerSpecies,
        float totalSpecializationBonus, BiomeConditions biomeConditions,
        ResolvedMicrobeTolerances environmentalTolerances, WorldGenerationSettings worldSettings)
    {
        var energyBalance = new EnergyBalanceInfoSimple();

        var (daySupply, nightDrainSupply) = CalculateDayAndNightDrainSupplyLimits(organelles,
            environmentalTolerances.ProcessSpeedModifier * totalSpecializationBonus, biomeConditions);

        var maximumMovementDirection = MaximumSpeedDirection(organelles);
        ProcessSystem.ComputeEnergyBalanceSimple(organelles, biomeConditions, environmentalTolerances,
            totalSpecializationBonus, membraneType, maximumMovementDirection, moving, playerSpecies,
            worldSettings, CompoundAmountType.Biome, daySupply, null, energyBalance);

        var compoundBalances = new Dictionary<Compound, CompoundBalance>();

        ProcessSystem.ComputeCompoundBalanceAtEquilibrium(organelles, biomeConditions, environmentalTolerances,
            totalSpecializationBonus, CompoundAmountType.Biome, daySupply, energyBalance, compoundBalances);

        // TODO: is it fine to use energy balance calculated with the biome numbers here?
        var minimums = new Dictionary<Compound, CompoundBalance>();

        ProcessSystem.ComputeCompoundBalanceAtEquilibrium(organelles, biomeConditions, environmentalTolerances,
            totalSpecializationBonus, CompoundAmountType.Minimum, nightDrainSupply, energyBalance, minimums);

        var cachedCapacities =
            GetTotalSpecificCapacity(organelles, totalSpecializationBonus, out var cachedCapacity);

        var result = new Dictionary<Compound, (float TimeToFill, float Storage)>();

        foreach (var normalBalance in compoundBalances)
        {
            if (!minimums.TryGetValue(normalBalance.Key, out var minimumValue) ||
                Math.Abs(minimumValue.Balance - normalBalance.Value.Balance) > 0.001f)
            {
                // Found a compound that varies during the day/night cycle

                if (normalBalance.Value.Balance < 0.001f)
                {
                    // But it isn't generated so skip
                    continue;
                }

                var capacity = cachedCapacities.GetValueOrDefault(normalBalance.Key, cachedCapacity);

                var time = capacity / normalBalance.Value.Balance;

                result[normalBalance.Key] = (time, capacity);
            }
        }

        return result;
    }

    /// <summary>
    ///   Checks if the organelles use any processes that depend on compounds that vary during the day
    /// </summary>
    /// <param name="organelles">Organelles to check</param>
    /// <param name="biomeConditions">Patch to check this in</param>
    /// <param name="usedProcessesCache">Can be non-null to give existing memory access</param>
    /// <returns>True if the organelles depend on any compounds that vary during the day</returns>
    public static bool UsesDayVaryingCompounds(IReadOnlyCollection<OrganelleTemplate> organelles,
        BiomeConditions biomeConditions, HashSet<BioProcess>? usedProcessesCache)
    {
        if (usedProcessesCache == null)
        {
            usedProcessesCache = new HashSet<BioProcess>(organelles.Count + 1);
        }
        else
        {
            usedProcessesCache.Clear();
        }

        foreach (var organelle in organelles)
        {
            foreach (var tweakedProcess in ProcessSystem.GetOrganelleProcesses(organelle))
            {
                usedProcessesCache.Add(tweakedProcess.Process);
            }
        }

        foreach (var usedProcess in usedProcessesCache)
        {
            foreach (var input in usedProcess.Inputs)
            {
                if (biomeConditions.IsVaryingCompound(input.Key.ID))
                    return true;
            }
        }

        return false;
    }

    public static bool UsesDayVaryingCompounds(IReadOnlyCollection<IReadOnlyOrganelleTemplate> organelles,
        BiomeConditions biomeConditions, HashSet<BioProcess>? usedProcessesCache)
    {
        if (usedProcessesCache == null)
        {
            usedProcessesCache = new HashSet<BioProcess>(organelles.Count + 1);
        }
        else
        {
            usedProcessesCache.Clear();
        }

        foreach (var organelle in organelles)
        {
            foreach (var tweakedProcess in ProcessSystem.GetOrganelleProcesses(organelle))
            {
                usedProcessesCache.Add(tweakedProcess.Process);
            }
        }

        foreach (var usedProcess in usedProcessesCache)
        {
            foreach (var input in usedProcess.Inputs)
            {
                if (biomeConditions.IsVaryingCompound(input.Key.ID))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///   Calculates how much storage is needed to survive the night for a cell.
    /// </summary>
    /// <returns>
    ///   A tuple of bool indicating if the cell can survive the night, and then the specific checked capacities that
    ///   should be present
    /// </returns>
    public static (bool CanSurvive, Dictionary<Compound, float> RequiredStorage) CalculateNightStorageRequirements(
        IReadOnlyList<OrganelleTemplate> organelles, MembraneType membraneType, bool moving, bool playerSpecies,
        float totalSpecializationBonus, BiomeConditions biomeConditions,
        ResolvedMicrobeTolerances environmentalTolerances, WorldGenerationSettings worldSettings,
        ref Dictionary<Compound, CompoundBalance>? dayCompoundBalances)
    {
        var (daySupply, nightDrainSupply) = CalculateDayAndNightDrainSupplyLimits(organelles,
            environmentalTolerances.ProcessSpeedModifier * totalSpecializationBonus, biomeConditions);

        if (dayCompoundBalances == null)
        {
            var energyBalance = new EnergyBalanceInfoSimple();

            ProcessSystem.ComputeEnergyBalanceSimple(organelles, biomeConditions, environmentalTolerances,
                totalSpecializationBonus, membraneType, Vector3.Forward, moving, playerSpecies, worldSettings,
                CompoundAmountType.Biome, daySupply, null, energyBalance);

            dayCompoundBalances = new Dictionary<Compound, CompoundBalance>();

            ProcessSystem.ComputeCompoundBalanceAtEquilibrium(organelles, biomeConditions, environmentalTolerances,
                totalSpecializationBonus, CompoundAmountType.Biome, daySupply, energyBalance, dayCompoundBalances);
        }

        // The night calculations assume compounds made during the day are stored. Otherwise, processes using them
        // would be calculated to stop during the night and stored compounds would seem to not get used at all.
        var energyBalanceAtMinimum = new EnergyBalanceInfoSimple();

        ProcessSystem.ComputeEnergyBalanceSimple(organelles, biomeConditions, environmentalTolerances,
            totalSpecializationBonus, membraneType, Vector3.Forward, moving, playerSpecies,
            worldSettings, CompoundAmountType.Minimum, nightDrainSupply, null,
            energyBalanceAtMinimum);

        var minimums = new Dictionary<Compound, CompoundBalance>();

        ProcessSystem.ComputeCompoundBalanceAtEquilibrium(organelles, biomeConditions, environmentalTolerances,
            totalSpecializationBonus, CompoundAmountType.Minimum, nightDrainSupply, energyBalanceAtMinimum,
            minimums);

        var cachedCapacities =
            GetTotalSpecificCapacity(organelles, totalSpecializationBonus, out var cachedCapacity);

        var nightSeconds = worldSettings.DayLength * (1 - worldSettings.DaytimeFraction);

        bool enoughStorage = true;
        var requiredCapacities = new Dictionary<Compound, float>();

        foreach (var normalBalance in dayCompoundBalances)
        {
            // Only handle compounds that are differently generated during the night and don't have a positive night
            // balance
            if (minimums.TryGetValue(normalBalance.Key, out var minimumValue) && !(minimumValue.Balance < 0) &&
                !(Math.Abs(minimumValue.Balance - normalBalance.Value.Balance) > 0.001f))
            {
                continue;
            }

            // Skip things that aren't generated during the day
            if (normalBalance.Value.Balance < 0.00001f)
                continue;

            // Found a compound that is generated during the day more than night

            var drainRate = -minimumValue?.Balance ?? normalBalance.Value.Consumption;

            // As things slowly pick up again after the night, it isn't fully this bad, this is just a worst case
            // scenario
            // TODO: more accurate math
            var overestimatedDrain = drainRate * nightSeconds;

            var capacity = cachedCapacities.GetValueOrDefault(normalBalance.Key, cachedCapacity);

            if (overestimatedDrain > capacity)
            {
                enoughStorage = false;
            }

            requiredCapacities[normalBalance.Key] = overestimatedDrain;
        }

        return (enoughStorage, requiredCapacities);
    }

    /// <summary>
    ///   Calculates the self-supply limits for a cell during the day and for draining stored compounds during the
    ///   night. See <see cref="SelfSupplySolver.SolveDayAndNightDrain"/>.
    /// </summary>
    public static (SelfSupplyLimits Day, SelfSupplyLimits NightDrain) CalculateDayAndNightDrainSupplyLimits(
        IReadOnlyList<OrganelleTemplate> organelles, float speedModifier, IBiomeConditions biomeConditions)
    {
        var day = new SelfSupplyLimits();
        var nightDrain = new SelfSupplyLimits();

        var solver = new SelfSupplySolver();
        solver.Begin(biomeConditions);
        solver.AddOrganelles(organelles, speedModifier, 0);
        solver.SolveDayAndNightDrain(day, nightDrain);

        return (day, nightDrain);
    }

    /// <summary>
    ///   Calculates the editor self-supply limits for a single cell (that doesn't share compounds with other cells)
    /// </summary>
    /// <param name="organelles">Organelles of the cell</param>
    /// <param name="membrane">Membrane of the cell</param>
    /// <param name="totalSpecialization">Total specialization of the cell</param>
    /// <param name="tolerances">Environmental tolerances of the cell</param>
    /// <param name="moving">If true, movement costs are taken into account when calculating the ATP equilibrium</param>
    /// <param name="playerSpecies">True when this is for the player's species</param>
    /// <param name="biome">The environment</param>
    /// <param name="worldSettings">World settings</param>
    /// <param name="target">Where to put the results</param>
    public static void CalculateCellSupplyLimits(IReadOnlyList<OrganelleTemplate> organelles, MembraneType membrane,
        float totalSpecialization, in ResolvedMicrobeTolerances tolerances, bool moving, bool playerSpecies,
        IBiomeConditions biome, WorldGenerationSettings worldSettings, EditorSupplyLimits target)
    {
        var solver = target.BeginCalculation(biome);
        solver.AddOrganelles(organelles, tolerances.ProcessSpeedModifier * totalSpecialization, 0);
        target.SolveDay();

        var dayBalances = new Dictionary<Compound, CompoundBalance>();
        AddDayEquilibriumBalance(organelles, membrane, totalSpecialization, tolerances, moving, playerSpecies,
            biome, worldSettings, target.Day.GetGroupLimits(0), dayBalances);

        var capacities = GetTotalSpecificCapacity(organelles, totalSpecialization, out var nominalCapacity);

        target.SolveCurrent(dayBalances, capacities, nominalCapacity, worldSettings);
    }

    /// <summary>
    ///   Adds a cell's daytime compound balance at ATP equilibrium to <paramref name="result"/>. Used for
    ///   calculating how much of self-made compounds a cell can store for the night.
    /// </summary>
    public static void AddDayEquilibriumBalance(IReadOnlyList<OrganelleTemplate> organelles, MembraneType membrane,
        float totalSpecialization, in ResolvedMicrobeTolerances tolerances, bool moving, bool playerSpecies,
        IBiomeConditions biome, WorldGenerationSettings worldSettings, SelfSupplyLimits daySupplyLimits,
        Dictionary<Compound, CompoundBalance> result)
    {
        var energyBalance = new EnergyBalanceInfoSimple();
        ProcessSystem.ComputeEnergyBalanceSimple(organelles, biome, tolerances, totalSpecialization, membrane,
            MaximumSpeedDirection(organelles), moving, playerSpecies, worldSettings, CompoundAmountType.Biome,
            daySupplyLimits, null, energyBalance);

        ProcessSystem.ComputeCompoundBalanceAtEquilibrium(organelles, biome, tolerances, totalSpecialization,
            CompoundAmountType.Biome, daySupplyLimits, energyBalance, result);
    }

    /// <summary>
    ///   Finds all compounds that are produced from the given compound.
    /// </summary>
    /// <param name="compound">Compound that is used as an input</param>
    /// <param name="organelles">Organelles present in cell</param>
    /// <returns>The produced compounds</returns>
    public static HashSet<Compound> GetCompoundsProducedByProcessesTakingIn(Compound compound,
        IReadOnlyCollection<OrganelleTemplate> organelles)
    {
        var result = new HashSet<Compound>();

        foreach (var organelle in organelles)
        {
            foreach (var process in organelle.Definition.RunnableProcesses)
            {
                bool usesInput = false;

                foreach (var processInput in process.Process.Inputs)
                {
                    if (processInput.Key.ID == compound)
                    {
                        usesInput = true;
                        break;
                    }
                }

                if (!usesInput)
                    continue;

                foreach (var processOutput in process.Process.Outputs)
                {
                    result.Add(processOutput.Key.ID);
                }
            }
        }

        return result;
    }

    public static void CalculatePossibleEndosymbiontsFromSpecies(MicrobeSpecies species,
        List<(OrganelleDefinition Organelle, int Cost)> result, bool lawk)
    {
        var organelles = species.Organelles.Organelles;

        int organelleCount = organelles.Count;
        for (int i = 0; i < organelleCount; ++i)
        {
            var organelle = organelles[i];

            // Skip things that don't give anything from endosymbiosis or don't suit LAWK
            var resultType = organelle.Definition.EndosymbiosisUnlocks;
            if (resultType == null)
                continue;

            if (!resultType.LAWK && lawk)
                continue;

            // Handle each resulting organelle type just once
            bool alreadyHandled = false;

            foreach (var handledTuple in result)
            {
                if (ReferenceEquals(handledTuple.Organelle, resultType))
                {
                    alreadyHandled = true;
                    break;
                }
            }

            if (alreadyHandled)
                continue;

            int count = 1;

            // Count all other instances giving the same thing to calculate the cost
            for (int j = i + 1; j < organelleCount; ++j)
            {
                if (ReferenceEquals(organelles[j].Definition.EndosymbiosisUnlocks, resultType))
                    ++count;
            }

            result.Add((resultType, EndosymbiosisCostFromCount(count)));
        }
    }

    public static int EndosymbiosisCostFromCount(int organelleCount)
    {
        return Math.Max((int)Math.Ceiling(Constants.ENDOSYMBIOSIS_COST_BASE -
                (float)organelleCount * Constants.ENDOSYMBIOSIS_COST_REDUCTION_PER_ORGANELLE),
            Constants.ENDOSYMBIOSIS_COST_MIN);
    }

    /// <summary>
    ///   Checks if stocking up compound during the day is possible. <see cref="nightBalance"/> should be negative
    ///   otherwise this will just return true and not fill the out variables
    /// </summary>
    /// <returns>True if there is enough compound generation during the day</returns>
    public static bool CanGenerateEnoughCompoundToSurviveNight(float nightBalance, float dayBalance,
        float nightDuration, float timeToFillDuringDay, out float generated, out float required)
    {
        if (nightBalance >= 0)
        {
            // Positive during the night, this is a pointless calculation
            // TODO: should this give some kind of error?
            required = -1;
            generated = -1;
            return false;
        }

        required = -(nightDuration * nightBalance);

        if (dayBalance <= 0)
        {
            generated = 0;
            return false;
        }

        generated = timeToFillDuringDay * dayBalance;

        // Give tiny bit of wiggle room in the amounts
        return required <= generated + 0.1f;
    }

    /// <summary>
    ///   Gets a modifier telling how active a species is during the night
    /// </summary>
    /// <param name="activity">The base activity of the species</param>
    /// <returns>A multiplier to multiply the activity with to get effective activity during the night</returns>
    public static float GetActivityNightModifier(float activity)
    {
        if (activity >= Constants.AI_ACTIVITY_TO_BE_FULLY_ACTIVE_DURING_NIGHT)
            return 1;

        if (activity <= Constants.AI_ACTIVITY_TO_BE_SESSILE_DURING_NIGHT)
            return Constants.AI_ACTIVITY_NIGHT_MULTIPLIER_SESSILE;

        return Constants.AI_ACTIVITY_NIGHT_MULTIPLIER;
    }

    public static void GetBindingAndSignalling(IReadOnlyList<OrganelleTemplate> organelles, out bool hasBindingAgent,
        out bool hasSignallingAgent)
    {
        int count = organelles.Count;
        hasBindingAgent = false;
        hasSignallingAgent = false;

        for (int i = 0; i < count; ++i)
        {
            var organelleDefinition = organelles[i].Definition;

            if (organelleDefinition.HasBindingFeature)
            {
                hasBindingAgent = true;

                if (hasSignallingAgent)
                    break;
            }

            if (organelleDefinition.HasSignalingFeature)
            {
                hasSignallingAgent = true;

                if (hasBindingAgent)
                    break;
            }
        }
    }

    public static int CalculateMostCommonSpecializationOrganelle(IReadOnlyList<IReadOnlyOrganelleTemplate> organelles,
        Dictionary<OrganelleDefinition, int> tempWorkMemory)
    {
        int totalHexCount = 0;
        tempWorkMemory.Clear();

        var count = organelles.Count;
        for (int i = 0; i < count; ++i)
        {
            var organelle = organelles[i];

            var definition = organelle.Definition;

            // Don't count the nucleus, because of its omnipresence and large size
            if (definition.HasNucleusFeature)
            {
                tempWorkMemory[definition] = 0;
                continue;
            }

            var hexCount = definition.HexCount;

            tempWorkMemory.TryGetValue(definition, out var existingCount);
            tempWorkMemory[definition] = existingCount + hexCount;

            totalHexCount += hexCount;
        }

        if (totalHexCount < 1)
            return 0;

        // Merge equivalent organelles to make moving to eukaryotic variants easier
        foreach (var entry in tempWorkMemory)
        {
            var mergeInto = entry.Key.IsSameInSpecializationAs;

            if (mergeInto == null)
                continue;

            foreach (var entry2 in tempWorkMemory)
            {
                if (ReferenceEquals(entry2.Key, mergeInto))
                {
                    tempWorkMemory[entry2.Key] += entry.Value;
                    tempWorkMemory[entry.Key] = 0;

                    // We don't update the total as it should still be correct here
                    break;
                }
            }
        }

        return totalHexCount;
    }

    /// <summary>
    ///   Calculates a specialization bonus for a cell type based on its organelles. In the case of a multicellular
    ///   organism, this will need to be multiplied by the adjacency bonus for most purposes.
    /// </summary>
    /// <returns>A multiplier starting from 1 and going up as specialization improves</returns>
    public static float CalculateSpecializationBonus(IReadOnlyList<IReadOnlyOrganelleTemplate> organelles,
        Dictionary<OrganelleDefinition, int> tempWorkMemory)
    {
        int totalHexCount = CalculateMostCommonSpecializationOrganelle(organelles, tempWorkMemory);
        if (totalHexCount < 2)
            return 1;

        var hasNucleus = false;

        float concentration = 0.0f;

        // The following calculation of concentration is an implementation of the Simpson Diversity Index,
        // an existing algorithm used for evaluating ecological diversity, among other things
        // maximum possible diversity at a given size gives 0, while complete uniformity gives 1.
        // Additional explanation can be found at: https://en.wikipedia.org/wiki/Diversity_index#Simpson_index
        foreach (var entry in tempWorkMemory)
        {
            if (entry.Key.HasNucleusFeature)
            {
                hasNucleus = true;
                continue;
            }

            var hexCount = entry.Value;
            concentration += hexCount * (hexCount - 1);
        }

        concentration /= totalHexCount * (totalHexCount - 1);

        var strength = Constants.CELL_SPECIALIZATION_STRENGTH_MULTIPLIER;

        // If the cell has a nucleus max out the strength factor and apply an additional bonus
        if (hasNucleus)
        {
            return 1 + concentration * strength * Constants.CELL_SPECIALIZATION_NUCLEUS_MULTIPLIER;
        }

        // Calculate a strength factor that adjusts things
        strength *= Math.Min(((float)totalHexCount - 1) / Constants.CELL_SPECIALIZATION_STRENGTH_FULL_AT, 1);

        // Then return the final result as the bonus being anything above 1
        return 1 + concentration * strength;
    }

    /// <summary>
    ///   Estimates the mass enclosed by the membrane. The same organelles can form a compact cell or a long, thin
    ///   one. To account for their layout, trace the convex hull around the occupied hex centres, like stretching
    ///   a rubber band around them. Expand it by the membrane margin to include the space beyond the outermost
    ///   centres. With a collision shape one unit thick, its area times the volume-weighted average density gives
    ///   the estimated mass.
    /// </summary>
    internal static float EstimateShapeMass(IReadOnlyList<OrganelleTemplate> organelles, int hexCount, bool isBacteria)
    {
        if (hexCount == 0)
            return 0;

        float area;
        float averageDensity;
        if (hexCount == 1)
        {
            var density = new CellDensityAccumulator();
            density.Add(organelles[0].Definition);
            averageDensity = density.AverageDensity;
            area = MEMBRANE_MARGIN_DISC_AREA;
        }
        else if (hexCount <= 32)
        {
            // For 2 to 32 hexes, scanning the columns is faster than sorting every hex centre. Up to 32 connected
            // hexes fit in 63 column slots centred on the first organelle, so one 64-bit mask covers the whole range.
            area = CalculateMembraneAreaByColumns(organelles, hexCount, out averageDensity);
        }
        else
        {
            area = CalculateMembraneAreaBySorting(organelles, hexCount, out averageDensity);
        }

        // The collision shape has unit thickness. Only the horizontal dimensions scale for a bacterium.
        if (isBacteria)
            area *= Constants.BACTERIA_CELL_SCALE * Constants.BACTERIA_CELL_SCALE;

        return area * averageDensity;
    }

    private static float CalculateMovementForce(IReadOnlyList<OrganelleTemplate> organelles, MembraneType membraneType,
        float membraneRigidity, bool isBacteria, float totalSpecializationBonus, out int totalHexes)
    {
        float organelleThrust = 0;

        // Accumulate the thrust available in each direction across all movement organelles.
        float forwardThrust = 0;
        float backwardThrust = 0;
        float leftThrust = 0;
        float rightThrust = 0;

        // Force factor for each direction
        float forwardProjection;
        float backwardProjection;
        float rightProjection;
        float leftProjection;

        // TODO: balance the calculation in regards to the new flagella force and the base movement force

        totalHexes = 0;
        int organelleCount = organelles.Count;

        for (int i = 0; i < organelleCount; ++i)
        {
            var organelle = organelles[i];
            totalHexes += organelle.Definition.HexCount;

            if (!organelle.Definition.HasMovementComponent)
                continue;

            Vector3 organelleDirection = GetOrganelleDirection(organelle);

            // An organelle's position determines the direction of its thrust.
            forwardProjection = organelleDirection.Dot(Vector3.Forward);
            backwardProjection = -forwardProjection;
            rightProjection = organelleDirection.Dot(Vector3.Right);
            leftProjection = -rightProjection;

            float thrust =
                Constants.FLAGELLA_BASE_FORCE * organelle.Definition.Components.Movement!.Momentum;

            thrust += organelle.Upgrades?.CustomUpgradeData is FlagellumUpgrades configuration ?
                Constants.FLAGELLA_MAX_UPGRADE_FORCE
                * configuration.LengthFraction :
                0;

            if (!isBacteria)
                thrust *= Constants.EUKARYOTIC_MOVEMENT_FORCE_MULTIPLIER;

            forwardThrust += MovementForce(thrust, forwardProjection);
            backwardThrust += MovementForce(thrust, backwardProjection);
            rightThrust += MovementForce(thrust, rightProjection);
            leftThrust += MovementForce(thrust, leftProjection);
        }

        var maximumMovementDirection = MaximumSpeedDirection(organelles);

        // Maximum-force direction is not normalized so we need to normalize it here
        maximumMovementDirection = maximumMovementDirection.Normalized();

        forwardProjection = maximumMovementDirection.Dot(Vector3.Forward);
        backwardProjection = -forwardProjection;
        rightProjection = maximumMovementDirection.Dot(Vector3.Right);
        leftProjection = -rightProjection;

        // Project the accumulated thrust onto the cell's best movement direction.
        organelleThrust += MovementForce(forwardThrust, forwardProjection);
        organelleThrust += MovementForce(backwardThrust, backwardProjection);
        organelleThrust += MovementForce(rightThrust, rightProjection);
        organelleThrust += MovementForce(leftThrust, leftProjection);

        float baseMovementForce = CalculateBaseMovement(membraneType, membraneRigidity, totalHexes, isBacteria);

        // Specialization affects organelle thrust only.
        organelleThrust *= totalSpecializationBonus;

        return baseMovementForce + organelleThrust;
    }

    /// <summary>
    ///   Traces the hull from the lowest and highest occupied hex in each column. Falls back to sorting if a
    ///   hex lies outside the column range.
    /// </summary>
    private static float CalculateMembraneAreaByColumns(IReadOnlyList<OrganelleTemplate> organelles, int hexCount,
        out float averageDensity)
    {
        var density = new CellDensityAccumulator();
        int columnOffset = hexCount - 1 - organelles[0].Position.Q;
        Span<(int MinR, int MaxR)> columns = stackalloc (int, int)[2 * hexCount - 1];
        ulong occupiedColumns = 0;

        for (int i = 0; i < organelles.Count; ++i)
        {
            var organelle = organelles[i];
            var definition = organelle.Definition;
            density.Add(definition);
            if (definition.HexCount == 1 && definition.Hexes[0] == default)
            {
                if (!IncludeInColumn(columns, ref occupiedColumns, organelle.Position, columnOffset))
                    return CalculateMembraneAreaBySorting(organelles, hexCount, out averageDensity);

                continue;
            }

            var offsets = definition.GetRotatedHexes(organelle.Orientation);
            for (int j = 0; j < offsets.Count; ++j)
            {
                if (!IncludeInColumn(columns, ref occupiedColumns, organelle.Position + offsets[j], columnOffset))
                    return CalculateMembraneAreaBySorting(organelles, hexCount, out averageDensity);
            }
        }

        // A column's interior points lie between its endpoints and cannot extend the convex hull.
        Span<Hex> hull = stackalloc Hex[2 * BitOperations.PopCount(occupiedColumns)];
        int used = 0;
        ulong remaining = occupiedColumns;
        while (remaining != 0)
        {
            int column = BitOperations.TrailingZeroCount(remaining);
            AppendHullPoint(new Hex(column, columns[column].MinR), hull, ref used, 0);
            remaining &= remaining - 1;
        }

        int upperStart = used;
        remaining = occupiedColumns;
        while (remaining != 0)
        {
            int column = BitOperations.Log2(remaining);
            AppendHullPoint(new Hex(column, columns[column].MaxR), hull, ref used, upperStart);
            remaining ^= 1UL << column;
        }

        averageDensity = density.AverageDensity;
        return ExpandedHullArea(hull[..used]);
    }

    private static bool IncludeInColumn(Span<(int MinR, int MaxR)> columns, ref ulong occupiedColumns, Hex point,
        int columnOffset)
    {
        int column = point.Q + columnOffset;
        if ((uint)column >= (uint)columns.Length)
            return false;

        ulong bit = 1UL << column;
        ref var bounds = ref columns[column];
        if ((occupiedColumns & bit) == 0)
        {
            occupiedColumns |= bit;
            bounds = (point.R, point.R);
        }
        else
        {
            bounds.MinR = Math.Min(bounds.MinR, point.R);
            bounds.MaxR = Math.Max(bounds.MaxR, point.R);
        }

        return true;
    }

    /// <summary>
    ///   Sorts the occupied hex centres by column and then by row. Scanning them in both directions traces the
    ///   lower and upper edges of the same convex hull without a limit on the column range.
    /// </summary>
    private static float CalculateMembraneAreaBySorting(IReadOnlyList<OrganelleTemplate> organelles, int hexCount,
        out float averageDensity)
    {
        // The common small layouts fit on the stack. Both monotone chains together need at most 2 * hexCount slots.
        int scratchLength = 3 * hexCount;
        Hex[]? rented = hexCount > 64 ? ArrayPool<Hex>.Shared.Rent(scratchLength) : null;
        Span<Hex> scratch = rented == null ? stackalloc Hex[scratchLength] : rented;
        try
        {
            var points = scratch[..hexCount];
            var density = new CellDensityAccumulator();
            int next = 0;
            for (int i = 0; i < organelles.Count; ++i)
            {
                var organelle = organelles[i];
                var definition = organelle.Definition;
                density.Add(definition);
                var offsets = definition.GetRotatedHexes(organelle.Orientation);
                for (int j = 0; j < offsets.Count; ++j)
                    points[next++] = organelle.Position + offsets[j];
            }

            averageDensity = density.AverageDensity;
            var hull = scratch.Slice(hexCount, 2 * hexCount);
            int used = BuildHullBySorting(points, hull);
            return ExpandedHullArea(hull[..used]);
        }
        finally
        {
            if (rented != null)
                ArrayPool<Hex>.Shared.Return(rented);
        }
    }

    private static int BuildHullBySorting(Span<Hex> points, Span<Hex> hull)
    {
        // Build the convex hull of the occupied hex centres in axial coordinates, sorted along the grid axes.
        points.Sort(static (a, b) => a.Q == b.Q ? a.R.CompareTo(b.R) : a.Q.CompareTo(b.Q));
        int used = 0;
        for (int i = 0; i < points.Length; ++i)
            AppendHullPoint(points[i], hull, ref used, 0);

        int upperStart = used - 1;
        for (int i = points.Length - 2; i >= 0; --i)
            AppendHullPoint(points[i], hull, ref used, upperStart);

        return used;
    }

    private static float ExpandedHullArea(ReadOnlySpan<Hex> hull)
    {
        // Close the polygon. For a straight line both directions contribute to its perimeter.
        float perimeter = 0;
        float twiceArea = 0;
        var origin = hull[0];
        var previous = hull[^1];
        for (int i = 0; i < hull.Length; ++i)
        {
            var delta = hull[i] - previous;
            float deltaQ = delta.Q;
            float deltaR = delta.R;
            perimeter += MathF.Sqrt(deltaQ * deltaQ + deltaQ * deltaR + deltaR * deltaR);
            twiceArea += (previous.Q - origin.Q) * deltaR - (previous.R - origin.R) * deltaQ;
            previous = hull[i];
        }

        // Expand the centre polygon by the membrane margin: a strip along every edge and a disc around the corners.
        const float spacing = MathUtils.SQRT_3 * Constants.DEFAULT_HEX_SIZE;
        float area = twiceArea * (0.25f * MathUtils.SQRT_3 * spacing * spacing);
        return area + Constants.MEMBRANE_ROOM_FOR_ORGANELLES * spacing * perimeter + MEMBRANE_MARGIN_DISC_AREA;
    }

    private static void AppendHullPoint(Hex point, Span<Hex> hull, ref int used, int chainStart)
    {
        while (used - chainStart >= 2)
        {
            var previous = hull[used - 2];
            var last = hull[used - 1] - previous;
            var next = point - previous;
            if ((long)last.Q * next.R > (long)last.R * next.Q)
                break;

            --used;
        }

        hull[used++] = point;
    }

    private static float MovementForce(float movementForce, float directionFactor)
    {
        if (directionFactor < 0)
            return 0;

        return movementForce * directionFactor;
    }

    /// <summary>
    ///   Symmetric flagella are a corner case for speed calculations because the sum of all
    ///   directions is kind of broken in their case, so we have to choose which one of the symmetric flagella
    ///   we must discard from the direction calculation
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Here we only discard if the flagella we input is the "bad" one
    ///   </para>
    /// </remarks>
    private static Vector3 ChooseFromSymmetricFlagella(IReadOnlyList<OrganelleTemplate> organelles,
        OrganelleTemplate testedOrganelle, Vector3 maximumMovementDirection)
    {
        int organelleCount = organelles.Count;

        for (int i = 0; i < organelleCount; ++i)
        {
            var organelle = organelles[i];
            if (!organelle.Definition.HasMovementComponent)
                continue;

            if (!ReferenceEquals(organelle, testedOrganelle) &&
                organelle.Position + testedOrganelle.Position == new Hex(0, 0))
            {
                var organelleLength = (maximumMovementDirection - GetOrganelleDirection(organelle)).Length();
                var testedOrganelleLength = (maximumMovementDirection -
                    GetOrganelleDirection(testedOrganelle)).Length();

                if (organelleLength > testedOrganelleLength)
                    return maximumMovementDirection;

                return maximumMovementDirection - GetOrganelleDirection(testedOrganelle);
            }
        }

        return maximumMovementDirection;
    }

    private static Vector3 ChooseFromSymmetricFlagella(IReadOnlyCollection<IReadOnlyOrganelleTemplate> organelles,
        IReadOnlyOrganelleTemplate testedOrganelle, Vector3 maximumMovementDirection)
    {
        foreach (var organelle in organelles)
        {
            if (!organelle.Definition.HasMovementComponent)
                continue;

            if (!ReferenceEquals(organelle, testedOrganelle) &&
                organelle.Position + testedOrganelle.Position == new Hex(0, 0))
            {
                var organelleLength = (maximumMovementDirection - GetOrganelleDirection(organelle)).Length();
                var testedOrganelleLength = (maximumMovementDirection -
                    GetOrganelleDirection(testedOrganelle)).Length();

                if (organelleLength > testedOrganelleLength)
                    return maximumMovementDirection;

                return maximumMovementDirection - GetOrganelleDirection(testedOrganelle);
            }
        }

        return maximumMovementDirection;
    }

    /// <summary>
    ///   Accumulates the volume-weighted density of the base cell and its organelles.
    /// </summary>
    private record struct CellDensityAccumulator
    {
        private float totalVolume;
        private float weightedDensity;

        public CellDensityAccumulator()
        {
            totalVolume = Constants.BASE_CELL_DENSITY_VOLUME;
            weightedDensity = Constants.BASE_CELL_DENSITY * totalVolume;
        }

        public readonly float AverageDensity => weightedDensity / totalVolume;

        public void Add(OrganelleDefinition definition)
        {
            var volume = definition.HexCount * definition.RelativeDensityVolume;
            totalVolume += volume;
            weightedDensity += definition.Density * volume;
        }
    }
}
