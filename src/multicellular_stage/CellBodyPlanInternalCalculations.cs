using System;
using System.Collections.Generic;
using Components;
using Godot;

public static class CellBodyPlanInternalCalculations
{
    public static Dictionary<Compound, float> GetTotalSpecificCapacity(IReadOnlyList<HexWithData<CellTemplate>> cells,
        float sizeCostMultiplier, out float nominalCapacity, StorageValueBreakdown? breakdown = null)
    {
        nominalCapacity = 0.0f;

        var capacities = new Dictionary<Compound, float>();

        var sizePenalty = CalculateSizePenaltyMultiplier(cells, sizeCostMultiplier);

        // TODO: Check if it's possible to do those calculations per cell type and multiply by the types' cell counts
        foreach (var hex in cells)
        {
            var cell = hex.Data!;

            var totalSpecializationBonus =
                GetTotalSpecializationFromBodyPlan(cell, cell.CellTypeSpecializationBonus, cells, sizePenalty);

            var totalNominalCap = MicrobeInternalCalculations.GetTotalNominalCapacity(cell.ModifiableOrganelles,
                totalSpecializationBonus, breakdown);
            nominalCapacity += totalNominalCap;

            MicrobeInternalCalculations.AddSpecificCapacity(cell.ModifiableOrganelles, capacities,
                totalSpecializationBonus, breakdown);
        }

        return capacities;
    }

    /// <summary>
    ///   Calculates the editor self-supply limits for a body plan. Compounds shared within the organism are
    ///   calculated for the whole organism. The storage of all cells is used for storing self-made compounds for
    ///   the night.
    /// </summary>
    /// <param name="cells">The body plan</param>
    /// <param name="tolerances">The organism's environmental tolerances</param>
    /// <param name="sizePenalty">The organism size penalty</param>
    /// <param name="moving">If true, movement costs are taken into account when calculating the ATP equilibrium</param>
    /// <param name="playerSpecies">True when this is for the player's species</param>
    /// <param name="biome">The environment</param>
    /// <param name="worldSettings">World settings</param>
    /// <param name="target">Where to put the results</param>
    /// <param name="cellTypeGroups">
    ///   Receives the group of each cell type in the results (groups are given in the order cell types first appear)
    /// </param>
    /// <param name="isReplacedCellType">
    ///   If not null, cells with a type this returns true for use <paramref name="replacementOrganelles"/> instead
    ///   of their cell type's organelles. Used for in-progress cell type edits.
    /// </param>
    /// <param name="replacementOrganelles">The organelles to use for the replaced cell type</param>
    public static void CalculateBodyPlanSupplyLimits(IReadOnlyList<HexWithData<CellTemplate>> cells,
        in ResolvedMicrobeTolerances tolerances, float sizePenalty, bool moving, bool playerSpecies,
        IBiomeConditions biome, WorldGenerationSettings worldSettings, EditorSupplyLimits target,
        Dictionary<CellType, int> cellTypeGroups, Func<CellType, bool>? isReplacedCellType = null,
        IReadOnlyList<OrganelleTemplate>? replacementOrganelles = null)
    {
        cellTypeGroups.Clear();

        var specificCapacities = new Dictionary<Compound, float>();
        float nominalCapacity = 0;

        var specializationWorkMemory = new Dictionary<OrganelleDefinition, int>();
        var typeSpecializations = new Dictionary<CellType, float>();
        var cellData = new List<(IReadOnlyList<OrganelleTemplate> Organelles, MembraneType Membrane,
            float Specialization, int Group)>(cells.Count);

        var solver = target.BeginCalculation(biome);

        foreach (var hex in cells)
        {
            var cell = hex.Data!;
            var cellType = cell.ModifiableCellType;

            IReadOnlyList<OrganelleTemplate> organelles = cellType.ModifiableOrganelles;
            if (replacementOrganelles != null && isReplacedCellType != null && isReplacedCellType(cellType))
                organelles = replacementOrganelles;

            if (!cellTypeGroups.TryGetValue(cellType, out var group))
            {
                group = cellTypeGroups.Count;
                cellTypeGroups[cellType] = group;
            }

            if (!typeSpecializations.TryGetValue(cellType, out var typeSpecialization))
            {
                typeSpecialization =
                    MicrobeInternalCalculations.CalculateSpecializationBonus(organelles, specializationWorkMemory);
                typeSpecializations[cellType] = typeSpecialization;
            }

            // Same total specialization as the cells get in gameplay
            var totalSpecialization = GetTotalSpecializationFromBodyPlan(cell, typeSpecialization, cells, sizePenalty);

            solver.AddOrganelles(organelles, tolerances.ProcessSpeedModifier * totalSpecialization, group);
            cellData.Add((organelles, cell.MembraneType, totalSpecialization, group));

            nominalCapacity += MicrobeInternalCalculations.GetTotalNominalCapacity(organelles, totalSpecialization);
            MicrobeInternalCalculations.AddSpecificCapacity(organelles, specificCapacities, totalSpecialization, null);
        }

        target.SolveDay();

        // ATP is not shared, so the equilibrium is per cell, but the resulting balances are summed for the organism
        var dayBalances = new Dictionary<Compound, CompoundBalance>();
        foreach (var (organelles, membrane, specialization, group) in cellData)
        {
            MicrobeInternalCalculations.AddDayEquilibriumBalance(organelles, membrane, specialization, tolerances,
                moving, playerSpecies, biome, worldSettings, target.Day.GetGroupLimits(group), dayBalances);
        }

        target.SolveCurrent(dayBalances, specificCapacities, nominalCapacity, worldSettings);
    }

    /// <summary>
    ///   Calculates a colony's speed. The algorithm is an approximation but should be based on the one in
    ///   MicrobeMovementSystem.cs
    /// </summary>
    /// <param name="cells">The body plan cells</param>
    /// <param name="sizeCostMultiplier">
    ///   Size cost multiplier from the difficulty settings, see
    ///   <see cref="WorldGenerationSettings.GetSizeCostMultiplier"/>
    /// </param>
    /// <param name="useEstimate">Whether to estimate cell mass</param>
    public static float CalculateSpeed(IReadOnlyList<HexWithData<CellTemplate>> cells, float sizeCostMultiplier,
        bool useEstimate = false)
    {
        return CalculateSpeed(cells, sizeCostMultiplier, useEstimate, -1);
    }

    /// <summary>
    ///   Calculates a colony's nutrient cost
    /// </summary>
    public static (int AmmoniaCost, int PhosphatesCost) CalculateOrganellesCost(
        IReadOnlyList<HexWithData<CellTemplate>> cells)
    {
        float ammoniaCostTotal = 0;
        float phosphatesCostTotal = 0;

        foreach (var hex in cells)
        {
            var cell = hex.Data!;

            foreach (var organelle in cell.Organelles)
            {
                ammoniaCostTotal += organelle.Definition.InitialComposition.GetValueOrDefault(Compound.Ammonia, 0);
                phosphatesCostTotal +=
                    organelle.Definition.InitialComposition.GetValueOrDefault(Compound.Phosphates, 0);
            }
        }

        return ((int)ammoniaCostTotal, (int)phosphatesCostTotal);
    }

    public static void ModifyCellSpeedWithColony(ref float speed, int cellCount)
    {
        // Multiplies the movement factor as if the colony has the normal microbe speed
        // Then it subtracts movement speed from 100% up to 75%(soft cap),
        // using a series that converges to 1 , value = (1/2 + 1/4 + 1/8 +.....) = 1 - 1/2^n
        // when specialized cells become a reality the cap could be lowered to encourage cell specialization
        // Note that the multiplier below was added as a workaround for colonies being faster than individual cells
        // TODO: a proper rebalance of the algorithm would be excellent to do

        speed *= cellCount * Constants.CELL_COLONY_MOVEMENT_FORCE_MULTIPLIER;
        var seriesValue = 1 - 1 / (float)Math.Pow(2, cellCount - 1);
        speed -= speed * 0.15f * seriesValue;
    }

    /// <summary>
    ///   Calculates a colony's rotation speed. The code here should be based on the algorithm in
    ///   <see cref="MicrobeColonyHelpers.CalculateRotationSpeed"/>
    /// </summary>
    public static float CalculateRotationSpeed(IReadOnlyList<HexWithData<CellTemplate>> cells,
        float sizeCostMultiplier)
    {
        float totalRotationSpeed = 0;

        var sizePenalty = CalculateSizePenaltyMultiplier(cells, sizeCostMultiplier);

        // Just in case there is a "colony" given with only one cell (for example, from the Multicellular Editor):
        if (cells.Count == 1)
        {
            var leader = cells[0].Data!;
            var leaderTotalSpecializationBonus =
                GetTotalSpecializationFromBodyPlan(leader.Data, leader.CellTypeSpecializationBonus, cells, sizePenalty);

            return MicrobeInternalCalculations.CalculateRotationSpeed(leader.ModifiableOrganelles,
                leaderTotalSpecializationBonus);
        }

        // We first calculate the axon and actomyosin bonuses, because the individual cell calculations will be using
        // them.
        var axonPower = 0.0f;
        var axonCount = 0;
        float effectiveActomyosinCount = 0;
        int count = cells.Count;

        for (int i = 0; i < count; ++i)
        {
            var colonyMember = cells[i];

            var colonyMemberData = colonyMember.Data!;
            var memberTotalSpecializationBonus =
                GetTotalSpecializationFromBodyPlan(colonyMemberData.Data, colonyMemberData.CellTypeSpecializationBonus,
                    cells, sizePenalty);

            var cellAxonCount = GetAxonCount(colonyMemberData);
            axonPower += cellAxonCount * memberTotalSpecializationBonus;
            if (cellAxonCount > 0)
                ++axonCount;

            effectiveActomyosinCount +=
                CalculateEffectiveActomyosinCount(colonyMemberData) * memberTotalSpecializationBonus;
        }

        // The actomyosin bonus should only be applied to base rotation speed, not organelles.
        // The axon bonus should be applied to organelles, including to actomyosin.
        var axonBonus = CalculateAxonRotationMultiplier(axonPower, axonCount);
        var actomyosinMultiplier = CalculateActomyosinRotationMultiplier(effectiveActomyosinCount * axonBonus);

        for (int i = 0; i < count; ++i)
        {
            var colonyMember = cells[i];
            var colonyMemberData = colonyMember.Data!;

            var memberTotalSpecializationBonus =
                GetTotalSpecializationFromBodyPlan(colonyMemberData.Data, colonyMemberData.CellTypeSpecializationBonus,
                    cells, sizePenalty);

            // NOTE: to get this more in line with the gameplay side we just multiply the positions by 10 as an
            // average cell size. This should make the display roughly correlate with the gameplay, though the exact
            // rotations should be a bit different, but the overall trend should follow the same direction.
            totalRotationSpeed += AdjustedColonyMemberRotationFromPosition(
                Hex.AxialToCartesian(colonyMember.Position) * 10,
                MicrobeInternalCalculations.CalculateRotationSpeed(colonyMemberData.ModifiableOrganelles,
                    memberTotalSpecializationBonus * axonBonus, actomyosinMultiplier));
        }

        return CalculateFinalColonyRotation(totalRotationSpeed / cells.Count, cells.Count);
    }

    public static float AdjustedColonyMemberRotationFromPosition(Vector3 relativePosition, float rawRotation)
    {
        // Rotation is around the Y axis, so visual height offsets for cavity cells must not add leverage
        relativePosition.Y = 0;

        var distance = relativePosition.Length();

        // Colony leader check if it is passed through this method
        if (distance <= 1)
            return rawRotation;

        // Again, lower rotation value is faster, so we want the value to go down the farther the distance is.
        return rawRotation / (1 + Constants.COLONY_ROTATION_CELL_LEVERAGE_FROM_DISTANCE * distance);
    }

    public static float CalculateFinalColonyRotation(float averageCellRotationSpeed, int totalCellCount)
    {
        return averageCellRotationSpeed * CellCountRotationPenalty(totalCellCount);
    }

    public static float CalculateActomyosinRotationMultiplier(float effectiveActomyosinCount)
    {
        // The higher the rotation value, the slower the rotation is.
        // But this is used to multiply the denominator in the rotation calculation, so higher numbers result in faster
        // rotation.
        return 1 + Constants.ACTOMYOSIN_ROTATION_BUFF_PER * effectiveActomyosinCount;
    }

    /// <summary>
    ///   This calculates a penalty to the rotation speed based on the number of cells in the colony. It starts off
    ///   very small to make small colonies turn faster, but then goes to full penalty once the "expected" max cell
    ///   count is reached.
    /// </summary>
    /// <param name="totalCellCount">Total cells</param>
    /// <returns>Rotation penalty multiplier (note: higher value means slower rotation)</returns>
    public static float CellCountRotationPenalty(int totalCellCount)
    {
        // This ensures that if someone makes ridiculously large colony, they don't get hit with not being able to turn
        var count = Math.Clamp(totalCellCount, 1, 40);

        // This is implemented as a piece-wise step function for maximum manual tweaking

        if (count <= 3)
        {
            // 1 cell = 1.0x, 3 cells = 1.3x
            return MathUtils.InterpolateSmoothStep(1.0f, 1.3f, (count - 1.0f) / 2.0f);
        }

        if (count <= 5)
        {
            // 3 cells = 1.3x, 5 cells = 1.5x
            return MathUtils.InterpolateSmoothStep(1.3f, 1.5f, (count - 3.0f) / 2.0f);
        }

        if (count <= 20)
        {
            // 5 cells = 1.5x, 20 cells = 5.0x
            return MathUtils.InterpolateSmoothStep(1.5f, 5.0f, (count - 5.0f) / 15.0f);
        }

        if (count <= 30)
        {
            // 20 cells = 5.0x, 30 cells = 10.0x
            return MathUtils.InterpolateSmoothStep(5.0f, 10.0f, (count - 20.0f) / 10.0f);
        }

        // 30 cells = 10.0x, 40 cells = 20.0x, capped after that
        return MathUtils.InterpolateSmoothStep(10.0f, 20.0f, (count - 30.0f) / 10.0f);
    }

    /// <summary>
    ///   Calculates the organism-wide size penalty multiplier. This is applied by multiplying it into the total
    ///   specialization bonus of each cell in the body plan, so this works like a negative specialization bonus.
    /// </summary>
    /// <param name="totalHexCount">Total number of hexes in all the cells of the full body plan</param>
    /// <param name="sizeCostMultiplier">
    ///   Multiplier on the penalty strength from the difficulty settings. Species should get this through
    ///   <see cref="WorldGenerationSettings.GetSizeCostMultiplier"/>.
    /// </param>
    /// <returns>Multiplier between 1 (no penalty) and a small positive value (very big penalty)</returns>
    public static float CalculateSizePenaltyMultiplier(int totalHexCount, float sizeCostMultiplier)
    {
        return SizePenaltyStrengthToMultiplier(CalculateSizePenaltyStrength(totalHexCount), sizeCostMultiplier);
    }

    public static float CalculateSizePenaltyMultiplier(IReadOnlyList<HexWithData<CellTemplate>> bodyPlan,
        float sizeCostMultiplier)
    {
        return CalculateSizePenaltyMultiplier(CalculateTotalHexCount(bodyPlan), sizeCostMultiplier);
    }

    /// <summary>
    ///   Calculates the base strength of the size penalty (before applying the difficulty size cost multiplier).
    ///   Convert the result to a final multiplier with <see cref="SizePenaltyStrengthToMultiplier"/>.
    /// </summary>
    /// <param name="totalHexCount">Total number of hexes in all the cells of the full body plan</param>
    /// <returns>The penalty strength, 0 if there is no penalty</returns>
    public static float CalculateSizePenaltyStrength(int totalHexCount)
    {
        var extraHexes = totalHexCount - Constants.ORGANISM_SIZE_PENALTY_FREE_HEXES;

        if (extraHexes <= 0)
            return 0;

        // Linear penalty per hex that is made to grow exponentially the more extra hexes there are
        return extraHexes * Constants.ORGANISM_SIZE_PENALTY_PER_HEX *
            MathF.Exp(extraHexes / Constants.ORGANISM_SIZE_PENALTY_EXPONENTIAL_SCALE);
    }

    /// <summary>
    ///   Converts a size penalty strength (from <see cref="CalculateSizePenaltyStrength"/>) into the final penalty
    ///   multiplier that is applied to specialization
    /// </summary>
    public static float SizePenaltyStrengthToMultiplier(float penaltyStrength, float sizeCostMultiplier)
    {
        if (penaltyStrength <= 0)
            return 1;

        // Convert to a multiplier in a way that can never reach 0 or go negative. With small penalties this is
        // very close to 1 - penaltyStrength.
        return Math.Max(MathF.Exp(-penaltyStrength * sizeCostMultiplier),
            Constants.ORGANISM_SIZE_PENALTY_MIN_MULTIPLIER);
    }

    /// <summary>
    ///   Counts the total number of hexes (i.e. organelle sizes) of all cells in the body plan
    /// </summary>
    public static int CalculateTotalHexCount(IReadOnlyList<HexWithData<CellTemplate>> bodyPlan)
    {
        int total = 0;

        var count = bodyPlan.Count;
        for (int i = 0; i < count; ++i)
        {
            total += CalculateHexCount(bodyPlan[i].Data!.ModifiableOrganelles.Organelles);
        }

        return total;
    }

    /// <summary>
    ///   Counts the hexes of a single cell's organelles
    /// </summary>
    public static int CalculateHexCount(IReadOnlyList<OrganelleTemplate> organelles)
    {
        int total = 0;

        var count = organelles.Count;
        for (int i = 0; i < count; ++i)
        {
            total += organelles[i].Definition.HexCount;
        }

        return total;
    }

    /// <summary>
    ///   Calculates the total specialization of a cell that is part of a full body plan. This combines the cell type
    ///   specialization bonus, the adjacency bonus and the organism size penalty.
    /// </summary>
    /// <param name="cellInBodyPlan">The cell to calculate the bonus for</param>
    /// <param name="cellTypeSpecialization">
    ///   Specialization bonus of the cell's type, usually the type's
    ///   <see cref="IReadOnlyCellTypeDefinition.CellTypeSpecializationBonus"/>
    /// </param>
    /// <param name="bodyPlan">The full body plan the cell is in</param>
    /// <param name="sizePenalty">
    ///   Size penalty of the organism, calculated once per body plan with
    ///   <see cref="CalculateSizePenaltyMultiplier(IReadOnlyList{HexWithData{CellTemplate}}, float)"/>
    /// </param>
    /// <returns>The total specialization multiplier</returns>
    public static float GetTotalSpecializationFromBodyPlan(IReadOnlyCellTemplate? cellInBodyPlan,
        float cellTypeSpecialization, IReadOnlyList<HexWithData<CellTemplate>> bodyPlan, float sizePenalty)
    {
        return cellTypeSpecialization * GetAdjacencySpecializationBonusFromBodyPlan(cellInBodyPlan, bodyPlan) *
            sizePenalty;
    }

    /// <summary>
    ///   Read-only body plan variant of the other <c>GetTotalSpecializationFromBodyPlan</c> overload
    /// </summary>
    public static float GetTotalSpecializationFromBodyPlan(IReadOnlyCellTemplate? cellInBodyPlan,
        float cellTypeSpecialization, IReadOnlyIndividualLayout<IReadOnlyCellTemplate> bodyPlan, float sizePenalty)
    {
        return cellTypeSpecialization * GetAdjacencySpecializationBonusFromBodyPlan(cellInBodyPlan, bodyPlan) *
            sizePenalty;
    }

    public static float GetAdjacencySpecializationBonusFromBodyPlan(IReadOnlyCellTemplate? cellInBodyPlan,
        IReadOnlyIndividualLayout<IReadOnlyCellTemplate> bodyPlan)
    {
        var bonus = 0.0f;

        // We sadly have duplicated code with the other overload as the data interfaces don't really line up, so
        // we need to have this algorithm twice.
        foreach (var cell in bodyPlan)
        {
            // Must skip self
            if (cellInBodyPlan == cell)
                continue;

            if (ReferenceEquals(cellInBodyPlan!.CellType, cell.Data!.CellType)
                && cell.Position.DistanceTo(cellInBodyPlan.Position) <= 1)
            {
                bonus += Constants.CELL_ADJACENCY_SPECIALIZATION_BONUS *
                    (cell.Data.IsCavity ? Constants.CAVITY_CELL_ADJACENCY_BONUS_MULTIPLIER : 1);
            }
        }

        return 1 + bonus;
    }

    public static float GetAdjacencySpecializationBonusFromBodyPlan(IReadOnlyCellTemplate? cellInBodyPlan,
        IReadOnlyList<HexWithData<CellTemplate>> bodyPlan)
    {
        var bonus = 0.0f;

        // If this loop is modified, see also the other overload
        var count = bodyPlan.Count;
        for (int i = 0; i < count; ++i)
        {
            var cell = bodyPlan[i];

            // Must skip self
            if (cellInBodyPlan == cell.Data)
                continue;

            if (ReferenceEquals(cellInBodyPlan!.CellType, cell.Data!.CellType)
                && cell.Position.DistanceTo(cellInBodyPlan.Position) <= 1)
            {
                bonus += Constants.CELL_ADJACENCY_SPECIALIZATION_BONUS *
                    (cell.Data.IsCavity ? Constants.CAVITY_CELL_ADJACENCY_BONUS_MULTIPLIER : 1);
            }
        }

        return 1 + bonus;
    }

    /// <summary>
    ///   Checks support for a cavity in the main body plan, where each cell occupies a single position.
    ///   Neighbours count regardless of their type or cavity status.
    /// </summary>
    /// <typeparam name="T">The type of the cell template.</typeparam>
    public static bool HasEnoughCavityNeighbours<T>(Hex position, IReadOnlyIndividualLayout<T> bodyPlan)
        where T : class, IReadOnlyCellTemplate
    {
        int neighbourCount = 0;
        foreach (var offset in Hex.HexNeighbourOffset.Values)
        {
            if (bodyPlan.GetByExactElementRootPosition(position + offset)?.Data != null)
                ++neighbourCount;
        }

        return neighbourCount >= Constants.CAVITY_CELL_MINIMUM_NEIGHBOURS;
    }

    public static bool HasUnsupportedCavities<T>(IReadOnlyIndividualLayout<T> bodyPlan)
        where T : class, IReadOnlyCellTemplate
    {
        foreach (var cell in bodyPlan)
        {
            if (cell.Data!.IsCavity && !HasEnoughCavityNeighbours(cell.Position, bodyPlan))
                return true;
        }

        return false;
    }

    /// <summary>
    ///   Returns the maximum allowed bud size for a colony of a given max size.
    /// </summary>
    public static int MaxBudSize(int cellCount)
    {
        return cellCount / 2 + 1;
    }

    public static float CalculateEffectiveActomyosinCount(CellTemplate cell)
    {
        var actomyosinCount = 0;

        foreach (var organelle in cell.Organelles)
        {
            if (organelle.Definition.HasActomyosinComponent)
                ++actomyosinCount;
        }

        return CalculateEffectiveActomyosinCount(actomyosinCount);
    }

    public static float CalculateEffectiveActomyosinCount(int rawCountInCellType)
    {
        if (rawCountInCellType < 1)
            return 0;

        // The first actomyosin counts fully, and the other ones are then just a little effective.
        // NOTE: at the time of writing actomyosin is marked as a unique organelle so this formula doesn't really
        // affect anything.
        return 1 + (rawCountInCellType - 1) * Constants.EFFECTIVE_ACTOMYOSIN_MULTIPLIER;
    }

    public static float GetAxonCount(CellTemplate cell)
    {
        var axonCount = 0;

        foreach (var organelle in cell.Organelles)
        {
            if (organelle.Definition.HasAxonFeature)
            {
                ++axonCount;

                // cells can only have one axon.
                return axonCount;
            }
        }

        return axonCount;
    }

    public static float CalculateActomyosinMovementMultiplier(float effectiveActomyosinCount)
    {
        return 1 + Constants.ACTOMYOSIN_MOVEMENT_BUFF_PER * effectiveActomyosinCount;
    }

    public static float CalculateAxonMovementMultiplier(float axonPower, int axonCount)
    {
        if (axonPower <= 0)
        {
            return 1.0f;
        }

        return 1 + Constants.AXON_MOVEMENT_BUFF_PER * AxonDiminishingReturns(axonPower, axonCount);
    }

    public static float CalculateAxonRotationMultiplier(float axonPower, int axonCount)
    {
        if (axonPower <= 0)
        {
            return 1.0f;
        }

        return 1 + Constants.AXON_ROTATION_BUFF_PER * AxonDiminishingReturns(axonPower, axonCount);
    }

    /// <summary>
    ///   Applies a multiplier causing diminishing returns on axon effectiveness based on the count of actual axons.
    ///   This makes specialization of just a few cells more valuable.
    /// </summary>
    public static float AxonDiminishingReturns(float axonPower, int axonCount)
    {
        return axonPower * MathF.Pow(axonCount, -Constants.AXON_DIMINISHING_RETURNS_SCALE);
    }

    /// <summary>
    ///   Checks if a species is ready for macroscopic. This variant just returns an overall bool rather than
    ///   individual condition info.
    /// </summary>
    /// <returns>True if ready</returns>
    public static bool CalculateIsReadyForMacroscopic(IReadOnlyIndividualLayout<IReadOnlyCellTemplate> bodyPlan,
        MulticellularReproductionMethod reproductionMethod)
    {
        // NOTE: this code must be kept in sync with CalculateMacroscopicConditions
        // The organism size penalty is intentionally not applied to the specialization here as becoming bigger is
        // needed for macroscopic, so it shouldn't make reaching the requirements harder
        if (bodyPlan.Count < Constants.COLONY_SIZE_REQUIRED_FOR_MACROSCOPIC)
            return false;

        if (reproductionMethod == MulticellularReproductionMethod.Budding)
            return false;

        float totalSpecialization = 0;
        float totalAdjacencyBonus = 0;

        // TODO: avoid this temporary memory
        var cellTypes = new HashSet<string>();

        foreach (var cell in bodyPlan)
        {
            if (cell.Data == null)
                throw new InvalidOperationException("Cell with no data set");

            var adjacencySpecialization = GetAdjacencySpecializationBonusFromBodyPlan(cell.Data!, bodyPlan);
            totalSpecialization += cell.Data!.CellType.CellTypeSpecializationBonus * adjacencySpecialization;

            // -1 is here because the bonus is always above 1, so we take out the base portion
            totalAdjacencyBonus += adjacencySpecialization - 1;

            cellTypes.Add(cell.Data.CellType.ReadableName);
        }

        if (cellTypes.Count < Constants.CELL_TYPES_REQUIRED_FOR_MACROSCOPIC)
            return false;

        totalSpecialization /= bodyPlan.Count;

        // Convert from a multiplier to a raw fraction
        totalSpecialization -= 1;

        totalAdjacencyBonus /= bodyPlan.Count;

        if (totalSpecialization < Constants.SPECIALIZATION_REQUIRED_FOR_MACROSCOPIC)
            return false;

        if (totalAdjacencyBonus < Constants.AVERAGE_ADJACENCY_REQUIRED_FOR_MACROSCOPIC)
            return false;

        return true;
    }

    public static void CalculateMacroscopicConditions(IReadOnlyList<HexWithData<CellTemplate>> cells,
        MulticellularReproductionMethod reproductionMethod, List<(bool FulFilled, string Description)> conditionResults)
    {
        conditionResults.Clear();

        // NOTE: the check conditions have to be kept in sync with CalculateIsReadyForMacroscopic
        // (that also explains why the size penalty isn't used here)

        bool cellCountPass = cells.Count >= Constants.COLONY_SIZE_REQUIRED_FOR_MACROSCOPIC;
        conditionResults.Add((cellCountPass,
            Localization.Translate("MACROSCOPIC_CONDITION_CELL_COUNT")
                .FormatSafe(cells.Count, Constants.COLONY_SIZE_REQUIRED_FOR_MACROSCOPIC)));

        bool reproductionPass = reproductionMethod != MulticellularReproductionMethod.Budding;
        conditionResults.Add((reproductionPass,
            Localization.Translate("MACROSCOPIC_CONDITION_REPRODUCTION_METHOD")));

        float totalSpecialization = 0;
        float totalAdjacencyBonus = 0;
        var cellTypes = new HashSet<string>();

        int cellCount = cells.Count;
        for (int i = 0; i < cellCount; ++i)
        {
            var cell = cells[i];

            var adjacencySpecialization = GetAdjacencySpecializationBonusFromBodyPlan(cell.Data!, cells);
            totalSpecialization += cell.Data!.CellTypeSpecializationBonus * adjacencySpecialization;
            totalAdjacencyBonus += adjacencySpecialization - 1;

            cellTypes.Add(cell.Data!.ReadableName);
        }

        bool typeCountPass = cellTypes.Count >= Constants.CELL_TYPES_REQUIRED_FOR_MACROSCOPIC;
        conditionResults.Add((typeCountPass,
            Localization.Translate("MACROSCOPIC_CONDITION_CELL_TYPE_COUNT").FormatSafe(cellTypes.Count,
                Constants.CELL_TYPES_REQUIRED_FOR_MACROSCOPIC)));

        totalSpecialization /= cells.Count;

        // Convert from a multiplier to a raw fraction
        totalSpecialization -= 1;

        totalAdjacencyBonus /= cells.Count;

        bool specializationPass = totalSpecialization >= Constants.SPECIALIZATION_REQUIRED_FOR_MACROSCOPIC;
        var targetSpecialization = Math.Round(Constants.SPECIALIZATION_REQUIRED_FOR_MACROSCOPIC * 100, 1);
        var currentSpecialization = Math.Round(totalSpecialization * 100, 1);

        // Force the display value lower if not fulfilled to avoid showing a rounded value at the threshold.
        // ReSharper disable once CompareOfFloatsByEqualityOperator
        if (!specializationPass && targetSpecialization == currentSpecialization)
            currentSpecialization -= 0.1;

        conditionResults.Add((specializationPass,
            Localization.Translate("MACROSCOPIC_CONDITION_SPECIALIZATION").FormatSafe(currentSpecialization,
                targetSpecialization)));

        bool adjacencyPass = totalAdjacencyBonus >= Constants.AVERAGE_ADJACENCY_REQUIRED_FOR_MACROSCOPIC;
        var targetAdjacency = Math.Round(Constants.AVERAGE_ADJACENCY_REQUIRED_FOR_MACROSCOPIC * 100, 1);
        var currentAdjacency = Math.Round(totalAdjacencyBonus * 100, 1);

        // Force the display value lower if not fulfilled to not get bug reports about an exact edge condition.
        // ReSharper disable once CompareOfFloatsByEqualityOperator
        if (!adjacencyPass && targetAdjacency == currentAdjacency)
            currentAdjacency -= 0.1;

        conditionResults.Add((adjacencyPass,
            Localization.Translate("MACROSCOPIC_CONDITION_AVERAGE_ADJACENCY")
                .FormatSafe(currentAdjacency, targetAdjacency)));
    }

    /// <summary>
    ///   Calculates the colony's speed from its body plan.
    /// </summary>
    /// <param name="cells">
    ///   All cells placed in the body plan, with the leader first. All of them will contribute to the calculation,
    ///   even when several cells share a type.
    /// </param>
    /// <param name="sizeCostMultiplier">
    ///   Size cost multiplier from the difficulty settings, see
    ///   <see cref="WorldGenerationSettings.GetSizeCostMultiplier"/>
    /// </param>
    /// <param name="useEstimate">
    ///   Whether to estimate cell mass. Estimation is much faster, but have up to ~0.5% bias,
    ///   so usually used in Auto-Evo.
    /// </param>
    /// <param name="registeredCellTypeCount">
    ///   Number of cell types registered for the species. Cells of the same type share a mass estimate,
    ///   so this count determines the initial cache capacity, capped at the number of placed cells.
    ///   Pass -1 when the count is unknown to reserve one entry per placed cell when estimating mass.
    /// </param>
    internal static float CalculateSpeed(IReadOnlyList<HexWithData<CellTemplate>> cells, float sizeCostMultiplier,
        bool useEstimate, int registeredCellTypeCount)
    {
        var leader = cells[0].Data!;

        var sizePenalty = CalculateSizePenaltyMultiplier(cells, sizeCostMultiplier);

        // Just in case there is a "colony" given with only one cell (for example, from the Multicellular Editor):
        if (cells.Count == 1)
        {
            var leaderTotalSpecializationBonus =
                GetTotalSpecializationFromBodyPlan(leader.Data, leader.CellTypeSpecializationBonus, cells, sizePenalty);

            return MicrobeInternalCalculations.CalculateSpeed(leader.ModifiableOrganelles, leader.MembraneType,
                leader.MembraneRigidity, leader.IsBacteria, leaderTotalSpecializationBonus, useEstimate);
        }

        var speed = MicrobeInternalCalculations.CalculateBaseMovement(leader.MembraneType, leader.MembraneRigidity,
            leader.ModifiableOrganelles.HexCount, leader.IsBacteria);

        ModifyCellSpeedWithColony(ref speed, cells.Count);

        var totalMass = 0.0f;

        // Cells of the same type share the same mass estimate. For each type we encounter,
        // store the first cell's index alongside its estimated mass.
        if (registeredCellTypeCount < 0)
            registeredCellTypeCount = int.MaxValue;

        int capacity = useEstimate ? Math.Min(cells.Count, registeredCellTypeCount) : 0;
        Span<(int Member, float Mass)> masses = capacity <= 64 ?
            stackalloc (int, float)[capacity] :
            new (int, float)[capacity];
        int typeCount = 0;
        int memberIndex = 0;

        var addedSpeed = 0.0f;
        var axonPower = 0.0f;
        var axonCount = 0;
        var actomyosinCount = 0.0f;

        foreach (var hex in cells)
        {
            var cell = hex.Data!;

            var cellActomyosinCount = 0;

            // Calculate cell specialization bonus
            var totalSpecializationBonus =
                GetTotalSpecializationFromBodyPlan(cell, cell.CellTypeSpecializationBonus, cells, sizePenalty);

            int typeIndex = 0;
            if (useEstimate)
            {
                // Look up each saved cell and compare its type with the current cell's type.
                // If none matches, typeIndex reaches typeCount and we calculate a new mass estimate.
                while (typeIndex < typeCount &&
                       !ReferenceEquals(cells[masses[typeIndex].Member].Data!.ModifiableCellType,
                           cell.ModifiableCellType))
                {
                    ++typeIndex;
                }
            }

            bool needsMass = useEstimate && typeIndex == typeCount;
            int memberHexCount = 0;
            foreach (var organelle in cell.Organelles)
            {
                if (needsMass)
                    memberHexCount += organelle.Definition.HexCount;

                if (organelle.Definition.HasActomyosinComponent)
                    ++cellActomyosinCount;

                if (organelle.Definition.HasAxonFeature)
                {
                    axonPower += totalSpecializationBonus;
                    ++axonCount;
                }

                if (!organelle.Definition.HasMovementComponent)
                    continue;

                var upgradeForce = 0.0f;

                if (organelle.Upgrades?.CustomUpgradeData is FlagellumUpgrades flagellumUpgrades)
                {
                    upgradeForce = Constants.FLAGELLA_MAX_UPGRADE_FORCE * flagellumUpgrades.LengthFraction;
                }

                var flagellumForce = (Constants.FLAGELLA_BASE_FORCE + upgradeForce)
                    * organelle.Definition.Components.Movement!.Momentum;

                if (!cell.IsBacteria)
                    flagellumForce *= Constants.EUKARYOTIC_MOVEMENT_FORCE_MULTIPLIER;

                flagellumForce *= totalSpecializationBonus;

                addedSpeed += flagellumForce;
            }

            if (useEstimate)
            {
                if (needsMass)
                {
                    float mass = MicrobeInternalCalculations.EstimateShapeMass(cell.ModifiableOrganelles,
                        memberHexCount, cell.IsBacteria);

                    // If we find more cell types than were registered, copy the saved estimates into a larger array.
                    // Make room for every cell so that even if each has a different type, they all fit.
                    if (typeCount == masses.Length)
                    {
                        var expanded = new (int Member, float Mass)[cells.Count];
                        masses.CopyTo(expanded);
                        masses = expanded;
                    }

                    masses[typeCount++] = (memberIndex, mass);
                }

                totalMass += masses[typeIndex].Mass;
            }
            else
            {
                totalMass += MicrobeInternalCalculations.CalculateShapeMass(cell.ModifiableOrganelles,
                    cell.MembraneType, cell.IsBacteria);
            }

            ++memberIndex;

            if (cellActomyosinCount > 0)
            {
                // The first actomyosin in a cell counts fully, while additional ones have diminishing returns.
                actomyosinCount += CalculateEffectiveActomyosinCount(cellActomyosinCount) * totalSpecializationBonus;
            }
        }

        // The coordination bonus from axons should apply to all propulsion granted by organelles
        var axonMovementMultiplier = CalculateAxonMovementMultiplier(axonPower, axonCount);

        // Actomyosin buffs the base movement of cells (not from organelles)
        speed *= CalculateActomyosinMovementMultiplier(actomyosinCount * axonMovementMultiplier);

        // This matches the bonus applied to colony members in MicrobeMovementSystem.
        addedSpeed *= axonMovementMultiplier;

        return (speed + addedSpeed) / totalMass;
    }
}
