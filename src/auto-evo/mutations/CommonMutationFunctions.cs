using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AutoEvo;

public static class CommonMutationFunctions
{
    public static readonly OrganelleDefinition Nucleus = SimulationParameters.Instance.GetOrganelleType("nucleus");

    private const int RANDOM_ORDER_STACK_LIMIT = 512;

    // These must be defined this way to avoid allocations
    private static readonly Hex.HexSide[] TraversalOrder1 = [Hex.HexSide.Top];
    private static readonly Hex.HexSide[] TraversalOrder2 = [Hex.HexSide.Bottom];

    private static readonly Hex.HexSide[] TraversalOrder3 =
    [
        Hex.HexSide.TopRight, Hex.HexSide.BottomRight,
        Hex.HexSide.Top, Hex.HexSide.Bottom, Hex.HexSide.BottomLeft, Hex.HexSide.TopLeft,
    ];

    private static readonly Hex.HexSide[] TraversalOrder4 =
    [
        Hex.HexSide.BottomRight, Hex.HexSide.TopRight,
        Hex.HexSide.Top, Hex.HexSide.BottomLeft, Hex.HexSide.Bottom, Hex.HexSide.TopLeft,
    ];

    private static readonly Hex.HexSide[] TraversalOrder5 =
    [
        Hex.HexSide.BottomLeft, Hex.HexSide.TopLeft,
        Hex.HexSide.Bottom, Hex.HexSide.Top, Hex.HexSide.TopRight, Hex.HexSide.BottomRight,
    ];

    private static readonly Hex.HexSide[] TraversalOrder6 =
    [
        Hex.HexSide.TopLeft, Hex.HexSide.BottomLeft,
        Hex.HexSide.Bottom, Hex.HexSide.Top, Hex.HexSide.BottomRight, Hex.HexSide.TopRight,
    ];

    private static readonly Hex.HexSide[] TraversalOrder7 =
    [
        Hex.HexSide.Top, Hex.HexSide.TopLeft, Hex.HexSide.TopRight,
        Hex.HexSide.BottomLeft, Hex.HexSide.BottomRight, Hex.HexSide.Bottom,
    ];

    private static readonly Hex.HexSide[] TraversalOrder8 =
    [
        Hex.HexSide.Top, Hex.HexSide.TopRight, Hex.HexSide.TopLeft,
        Hex.HexSide.BottomRight, Hex.HexSide.BottomLeft, Hex.HexSide.Bottom,
    ];

    /// <summary>
    ///   Direction bias for <see cref="OrganelleAddStrategy.Realistic"/>
    /// </summary>
    public enum Direction
    {
        Front,
        Neutral,
        Rear,
    }

    /// <summary>
    ///   Controls the overall used strategy to place an organelle
    /// </summary>
    public enum OrganelleAddStrategy
    {
        Realistic = 0,
        Spiral,
        Front,
        Back,
    }

    /// <summary>
    ///   Which adjacency direction to check/place hexes in, relative to existing hexes
    /// </summary>
    public enum AdjacencyDirection
    {
        Front,
        SideFront,
        SideRear,
        Rear,
    }

    public static MicrobeSpecies GenerateRandomMicrobeSpecies(MicrobeSpecies mutated, Patch forPatch,
        MutationWorkMemory workMemory, Random random, double mp = 300)
    {
        var mutationStrategy = new AddOrganelleAnywhere(_ => true);

        GameWorld.SetInitialSpeciesProperties(mutated, workMemory.WorkingMemory1, workMemory.WorkingMemory2);

        while (mp > 0)
        {
            var mutations = mutationStrategy.GenerateOrganelleAdditionMutants(mutated, mp, true, random);

            if (mutations == null || mutations.Count == 0)
                break;

            var mutation = mutations.Random(random);
            mutated = mutation.Species as MicrobeSpecies ?? throw new InvalidOperationException();
            mp = mutation.MP;

            MutationLogicFunctions.ColourNewMicrobeSpecies(random, mutated);
        }

        mutated.ModifiableTolerances.CopyFrom(forPatch.GenerateTolerancesForMicrobe(mutated.Organelles,
            MicrobeInternalCalculations.CalculateSpecializationBonus(mutated.Organelles,
                new Dictionary<OrganelleDefinition, int>())));

        // Override the default species starting name to have more variability in the names
        var nameGenerator = SimulationParameters.Instance.NameGenerator;
        mutated.Epithet = nameGenerator.GenerateNameSection(random, true);
        mutated.Genus = nameGenerator.GenerateNameSection(random);

        mutated.OnEdited();

        return mutated;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool AddOrganelle(OrganelleDefinition organelle, Direction direction, MicrobeSpecies newSpecies,
        List<Hex> workMemory1, List<Hex> workMemory2, HashSet<Hex> workMemory3, Random random)
    {
        return AddOrganelleWithStrategy(OrganelleAddStrategy.Realistic, organelle, direction, newSpecies, workMemory1,
            workMemory2, workMemory3, random);
    }

    public static bool AddOrganelle(OrganelleDefinition organelle, Direction direction, CellType cellType,
        List<Hex> workMemory1, List<Hex> workMemory2, HashSet<Hex> workMemory3, Random random)
    {
        return AddOrganelleWithStrategy(OrganelleAddStrategy.Realistic, organelle, direction, cellType, workMemory1,
            workMemory2, workMemory3, random);
    }

    public static bool AddOrganelleWithStrategy(OrganelleAddStrategy strategy, OrganelleDefinition organelle,
        Direction direction, MicrobeSpecies newSpecies, List<Hex> workMemory1, List<Hex> workMemory2,
        HashSet<Hex> workMemory3, Random random)
    {
        var position = GetOrganellePosition(strategy, organelle, newSpecies.Organelles, direction,
            workMemory1, workMemory3, random);

        // We return early as not being able to add an organelle is not a critical failure
        if (position == null)
            return false;

        AddOrganelleToSpecies(organelle, position, newSpecies, workMemory1, workMemory2);
        return true;
    }

    public static bool AddOrganelleWithStrategy(OrganelleAddStrategy strategy, OrganelleDefinition organelle,
        Direction direction, CellType cellType, List<Hex> workMemory1, List<Hex> workMemory2,
        HashSet<Hex> workMemory3, Random random)
    {
        var position = GetOrganellePosition(strategy, organelle, cellType.ModifiableOrganelles, direction,
            workMemory1, workMemory3, random);

        // We return early as not being able to add an organelle is not a critical failure
        if (position == null)
            return false;

        cellType.ModifiableOrganelles.AddFast(position, workMemory1, workMemory2);

        // This should not be possible in the current state, but I am leaving it for now just in case
        if (ReferenceEquals(organelle, Nucleus))
        {
            cellType.IsBacteria = false;
        }

        return true;
    }

    public static bool AddCellCenterline(Direction direction, CellType newCellType, MulticellularSpecies newSpecies,
        IndividualHexLayout<CellTemplate> existingCells, List<Hex> workMemory1, List<Hex> workMemory2, Random random)
    {
        HexWithData<CellTemplate>? position;

        switch (direction)
        {
            case Direction.Front:
                position = GetCenterlineFrontPosition(newCellType, existingCells);
                break;
            case Direction.Rear:
                position = GetCenterlineRearPosition(newCellType, existingCells);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(direction), direction, null);
        }

        // We return early as not being able to add a cell is not a critical failure
        if (position == null)
            return false;

        newSpecies.ModifiableEditorCells.AddFast(position, workMemory1, workMemory2);

        return true;
    }

    public static void AttachIslandHexes(OrganelleLayout<OrganelleTemplate> organelles, MutationWorkMemory workMemory)
    {
        // Use as much work memory as we can get from what we are given
        var islandHexes = workMemory.WorkingMemory1;

        organelles.GetIslandHexes(islandHexes, workMemory.WorkingMemory3, workMemory.WorkingMemory2,
            workMemory.WorkingMemory4);

        // Reuse the occupied hex cache after the island search has finished. This is safe as this data doesn't need
        // to be valid across island hex calculations.
        HashSet<Hex> mainHexes = workMemory.WorkingMemory3;

        // Attach islands
        while (islandHexes.Count > 0)
        {
            organelles.ComputeHexCache(mainHexes, workMemory.WorkingMemory2);

            // Compute the shortest hex distance
            Hex minSubHex = default;
            int minDistance = int.MaxValue;
            foreach (var mainHex in mainHexes)
            {
                if (islandHexes.Contains(mainHex))
                    continue;

                foreach (var islandHex in islandHexes)
                {
                    var sub = islandHex - mainHex;
                    int distance = (Math.Abs(sub.Q) + Math.Abs(sub.Q + sub.R) + Math.Abs(sub.R)) / 2;
                    if (distance < minDistance)
                    {
                        minDistance = distance;
                        minSubHex = sub;

                        // early exit if minDistance == 2 (distance 1 == direct neighbour => not an island)
                        if (minDistance == 2)
                            break;
                    }
                }

                // early exit if minDistance == 2 (distance 1 == direct neighbour => not an island)
                if (minDistance == 2)
                    break;
            }

            // Calculate the path to move island organelles.
            // This if-statement is here because otherwise the path could be (0, 0).
            if (minSubHex.Q != minSubHex.R)
                minSubHex.Q = (int)(minSubHex.Q * (minDistance - 1.0) / minDistance);

            minSubHex.R = (int)(minSubHex.R * (minDistance - 1.0) / minDistance);

            // Move all island organelles by minSubHex
            var organelleCount = organelles.Count;
            for (int i = 0; i < organelleCount; ++i)
            {
                var organelle = organelles[i];

                foreach (var islandHex in islandHexes)
                {
                    if (organelle.Definition.GetRotatedHexes(organelle.Orientation)
                        .Contains(islandHex - organelle.Position))
                    {
                        organelle.Position -= minSubHex;
                        break;
                    }
                }
            }

            organelles.GetIslandHexes(islandHexes, workMemory.WorkingMemory3, workMemory.WorkingMemory2,
                workMemory.WorkingMemory4);
        }
    }

    /// <summary>
    ///   Places cells of a given type adjacent in one direction to cells of a given type
    /// </summary>
    public static bool AddCellsAdjacent(MulticellularSpecies newSpecies, ref double mp,
        IndividualHexLayout<CellTemplate> baseSpeciesCells, int baseCellsCount,
        IReadOnlyCellTypeDefinition baseCellType, CellType newCellType, int mpCost, AdjacencyDirection direction,
        List<Hex> workMemory1, List<Hex> workMemory2)
    {
        if (mpCost > mp)
            return false;

        var newCells = newSpecies.ModifiableEditorCells;

        for (int j = 0; j < baseCellsCount; ++j)
        {
            var baseHex = baseSpeciesCells[j];

            var baseCell = baseHex.Data;
            if (baseCell != null && ReferenceEquals(baseCell.CellType, baseCellType))
            {
                switch (direction)
                {
                    case AdjacencyDirection.Front:
                    {
                        if (!TryAddNewCell(ref mp, newCellType, mpCost, workMemory1, workMemory2, baseCell,
                                Hex.HexSide.Top, baseHex, newCells))
                        {
                            return false;
                        }

                        break;
                    }

                    case AdjacencyDirection.Rear:
                    {
                        if (!TryAddNewCell(ref mp, newCellType, mpCost, workMemory1, workMemory2, baseCell,
                                Hex.HexSide.Bottom, baseHex, newCells))
                        {
                            return false;
                        }

                        break;
                    }

                    case AdjacencyDirection.SideFront:
                    {
                        if (!TryAddNewCell(ref mp, newCellType, mpCost, workMemory1, workMemory2, baseCell,
                                Hex.HexSide.TopLeft, baseHex, newCells))
                        {
                            return false;
                        }

                        if (!TryAddNewCell(ref mp, newCellType, mpCost, workMemory1, workMemory2, baseCell,
                                Hex.HexSide.TopRight, baseHex, newCells))
                        {
                            return false;
                        }

                        break;
                    }

                    case AdjacencyDirection.SideRear:
                    {
                        if (!TryAddNewCell(ref mp, newCellType, mpCost, workMemory1, workMemory2, baseCell,
                                Hex.HexSide.BottomLeft, baseHex, newCells))
                        {
                            return false;
                        }

                        if (!TryAddNewCell(ref mp, newCellType, mpCost, workMemory1, workMemory2, baseCell,
                                Hex.HexSide.BottomRight, baseHex, newCells))
                        {
                            return false;
                        }

                        break;
                    }

                    default:
                    {
                        throw new ArgumentOutOfRangeException(nameof(direction), direction, null);
                    }
                }

                // If we end up exceeding the cell cap, abort the procedure as a failure
                if (newSpecies.EditorCells.Count > Constants.AUTO_EVO_MAX_CELL_COUNT)
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    ///   Checks whether Auto-Evo can place this organelle during the microbe stage.
    /// </summary>
    internal static bool CanPlaceInMicrobeStage(OrganelleDefinition organelle)
    {
        return organelle.AutoEvoCanPlace &&
            organelle.EditorButtonGroup != OrganelleDefinition.OrganelleGroup.Multicellular &&
            organelle.EditorButtonGroup != OrganelleDefinition.OrganelleGroup.Macroscopic;
    }

    /// <summary>
    ///   Fills the output with distinct indices from [0, candidateCount), in random selection order.
    /// </summary>
    /// <param name="candidateCount">The number of available candidates. Must be non-negative.</param>
    /// <param name="candidates">
    ///   Receives the selected indices. Its length is the requested sample size and must not exceed
    ///   <paramref name="candidateCount"/>. An empty span produces no output and consumes no random values.
    /// </param>
    /// <param name="random">The random source used to choose ranks among the remaining candidates.</param>
    /// <remarks>
    ///   <para>
    ///     Each draw chooses a rank among the indices not yet selected, then maps that rank back to the original
    ///     index range. With uniform random draws, every ordered sample of distinct indices is equally likely.
    ///     The caller owns the output buffer; this method does not copy or modify the source collection.
    ///   </para>
    ///   <para>
    ///     For k output indices, this takes O(k^2) time and O(k) temporary stack space, with no heap allocations
    ///     by the sampling algorithm. Keep k small enough for the internal stack allocation, even when the output
    ///     buffer itself is not on the stack. Use another algorithm for large samples.
    ///   </para>
    /// </remarks>
    internal static void SelectCandidateIndices(int candidateCount, Span<int> candidates, Random random)
    {
        // At the start of each draw, selected[..i] is sorted for rank mapping, while candidates[..i] keeps draw order.
        Span<int> selected = stackalloc int[candidates.Length];
        for (int i = 0; i < candidates.Length; ++i)
        {
            var remaining = candidateCount - i;

            // A single remaining index needs no random draw.
            var index = remaining == 1 ? 0 : random.Next(remaining);
            var insertion = 0;

            // Skip previously selected indices to map the remaining rank to an original index.
            // Example: from [0, 6), with sorted selections [1, 3], the remaining indices are [0, 2, 4, 5].
            // Rank 2 maps to index 4: skipping 1 changes 2 to 3, then skipping 3 changes it to 4.
            while (insertion < i && selected[insertion] <= index)
            {
                ++index;
                ++insertion;
            }

            candidates[i] = index;

            // The final selection needs no sorted insertion because there is no next draw.
            if (i + 1 == candidates.Length)
                break;

            // Insert the new index in sorted order so the next draw can skip all previous selections.
            for (int j = i; j > insertion; --j)
            {
                selected[j] = selected[j - 1];
            }

            selected[insertion] = index;
        }
    }

    /// <summary>
    ///   Adds an organelle using realistic placement, optionally reusing a detached template owned by this candidate.
    ///   The reusable template must have the requested definition reference; its upgrades and endosymbiont flag remain.
    ///   It is only modified after a successful search, and ownership then passes to the species layout.
    /// </summary>
    internal static bool AddOrganelle(OrganelleDefinition organelle, Direction direction, MicrobeSpecies newSpecies,
        OrganelleTemplate? reusableTemplate, List<Hex> workMemory1, List<Hex> workMemory2, HashSet<Hex> workMemory3,
        Random random)
    {
        if (!TryGetRealisticPosition(organelle, newSpecies.Organelles, direction, workMemory1, workMemory3, random,
                out var position, out var orientation))
        {
            return false;
        }

        var template = reusableTemplate ?? new OrganelleTemplate(organelle, position, orientation);
        template.Position = position;
        template.Orientation = orientation;
        AddOrganelleToSpecies(organelle, template, newSpecies, workMemory1, workMemory2);
        return true;
    }

    private static void AddOrganelleToSpecies(OrganelleDefinition organelle, OrganelleTemplate template,
        MicrobeSpecies newSpecies, List<Hex> workMemory1, List<Hex> workMemory2)
    {
        newSpecies.Organelles.AddFast(template, workMemory1, workMemory2);

        // If the new species is eukaryotic, mark this as such.
        if (ReferenceEquals(organelle, Nucleus))
            newSpecies.IsBacteria = false;
    }

    private static bool TryAddNewCell(ref double mp, CellType newCellType, int mpCost, List<Hex> workMemory1,
        List<Hex> workMemory2, CellTemplate baseCell, Hex.HexSide hexSide, IReadOnlyHexWithData<CellTemplate> baseHex,
        IndividualHexLayout<CellTemplate> newCells)
    {
        var newCell = GetAdjacentPosition(baseCell, hexSide, baseHex.Position,
            newCellType, newCells);

        // We only consider the mutation attempt failed if there is space for a cell, but we do not have the mp to place
        // a cell in that place
        if (newCell == null)
            return true;

        if (mpCost > mp)
            return false;

        mp -= mpCost;

        newCells.AddFast(newCell, workMemory1, workMemory2);
        return true;
    }

    private static OrganelleTemplate? GetOrganellePosition(OrganelleAddStrategy strategy,
        OrganelleDefinition organelle, OrganelleLayout<OrganelleTemplate> existingOrganelles,
        Direction direction, List<Hex> workMemory1, HashSet<Hex> workMemory2, Random random)
    {
        return strategy switch
        {
            OrganelleAddStrategy.Realistic => GetRealisticPosition(organelle, existingOrganelles, direction,
                workMemory1, workMemory2, random),
            OrganelleAddStrategy.Spiral => GetSpiralPosition(organelle, existingOrganelles, workMemory1, workMemory2),
            OrganelleAddStrategy.Front => GetFrontPosition(organelle, existingOrganelles, workMemory1, workMemory2),
            OrganelleAddStrategy.Back => GetBackPosition(organelle, existingOrganelles, workMemory1, workMemory2),
            _ => throw new ArgumentOutOfRangeException(nameof(strategy), strategy, null),
        };
    }

    private static OrganelleTemplate? GetRealisticPosition(OrganelleDefinition organelle,
        OrganelleLayout<OrganelleTemplate> existingOrganelles, Direction direction, List<Hex> workMemory1,
        HashSet<Hex> workMemory2, Random random)
    {
        if (TryGetRealisticPosition(organelle, existingOrganelles, direction, workMemory1, workMemory2, random,
                out var position, out var orientation))
        {
            return new OrganelleTemplate(organelle, position, orientation);
        }

        return null;
    }

    private static bool TryGetRealisticPosition(OrganelleDefinition organelle,
        OrganelleLayout<OrganelleTemplate> existingOrganelles, Direction direction, List<Hex> workMemory1,
        HashSet<Hex> workMemory2, Random random, out Hex position, out int orientation)
    {
        bool isSingleHex = organelle.Hexes.Count < 2;

        // Create a cache of the already used positions to have much more efficient placement checking
        existingOrganelles.ComputeHexCache(workMemory2, workMemory1);

        var organelleCount = existingOrganelles.Count;

        var randomOrder = organelleCount <= RANDOM_ORDER_STACK_LIMIT ?
            stackalloc int[organelleCount] :
            new int[organelleCount].AsSpan();

        for (int i = 0; i < randomOrder.Length; ++i)
        {
            randomOrder[i] = i;
        }

        random.Shuffle(randomOrder);

        // Loop through all the organelles and find an open spot to
        // place our new organelle attached to existing organelles
        // This almost always is over at the first iteration, so it's
        // not a huge performance hog
        for (int i = 0; i < organelleCount; ++i)
        {
            var otherOrganelle = existingOrganelles[randomOrder[i]];

            // The otherOrganelle is the organelle we wish to be next to
            // Loop its hexes and check positions next to them
            var rotated = otherOrganelle.RotatedHexes;
            var rotatedCount = rotated.Count;
            for (int j = 0; j < rotatedCount; ++j)
            {
                var hex = rotated[j];

                // Offset by hexes in organelle we are looking at
                var pos = otherOrganelle.Position + hex;

                foreach (var side in SideTraversalOrder(hex, direction, random))
                {
                    // pick a hex direction, with a slight bias towards forwards
                    for (int radius = 1; radius <= 3; ++radius)
                    {
                        // Offset by hex offset multiplied by a factor to check for greater range
                        var hexOffset = Hex.HexNeighbourOffset[side];
                        hexOffset *= radius;
                        var currentPosition = pos + hexOffset;

                        // Face movement to move forward
                        if (organelle.HasMovementComponent && existingOrganelles.IsOrganellePositionFree(organelle,
                                currentPosition.Q, currentPosition.R, 3, workMemory2, out _))
                        {
                            position = currentPosition;
                            orientation = 3;
                            return true;
                        }

                        // Check every possible rotation value.
                        for (int rotation = 0; rotation <= 5; ++rotation)
                        {
                            if (existingOrganelles.IsOrganellePositionFree(organelle, currentPosition.Q,
                                    currentPosition.R, rotation, workMemory2, out var primaryHexWasFree))
                            {
                                position = currentPosition;
                                orientation = rotation;
                                return true;
                            }

                            // If the primary hex was occupied, no rotation value can ever cause that hex to be
                            // unoccupied, so we can fail early here to save a lot of computations
                            if (rotation == 0 && !primaryHexWasFree)
                                break;

                            // Single hex organelles don't change what they occupy if rotated
                            if (isSingleHex)
                                break;
                        }
                    }
                }
            }
        }

        position = default;
        orientation = 0;
        return false;
    }

    private static OrganelleTemplate? GetSpiralPosition(OrganelleDefinition organelle,
        OrganelleLayout<OrganelleTemplate> existingOrganelles, List<Hex> workMemory1, HashSet<Hex> workMemory2)
    {
        var result = new OrganelleTemplate(organelle, new Hex(0, 0), 0);

        existingOrganelles.ComputeHexCache(workMemory2, workMemory1);

        // Assume can't be placed at 0,0 so start at distance 1 (which is 2 as we divide by two in the real search
        // coordinates)
        for (int q = 2; q <= Constants.DIRECTION_ORGANELLE_CHECK_MAX_DISTANCE * 2; ++q)
        {
            int realQ = q / 2;
            int checkQ;

            if (q % 2 == 1)
            {
                // Alternative checking the negative distance
                checkQ = -realQ;
            }
            else
            {
                checkQ = realQ;
            }

            for (int r = -realQ; r <= checkQ; ++r)
            {
                if (existingOrganelles.IsOrganellePositionFree(organelle, checkQ, r, 0, workMemory2, out _))
                {
                    result.Position = new Hex(checkQ, r);
                    return result;
                }
            }
        }

        return null;
    }

    private static OrganelleTemplate? GetFrontPosition(OrganelleDefinition organelle,
        OrganelleLayout<OrganelleTemplate> existingOrganelles, List<Hex> workMemory1,
        HashSet<Hex> workMemory2)
    {
        var result = new OrganelleTemplate(organelle, new Hex(0, 0), 0);

        existingOrganelles.ComputeHexCache(workMemory2, workMemory1);

        // Assume can't be placed at 0,0 so start at -1
        for (int r = -1; r > -Constants.DIRECTION_ORGANELLE_CHECK_MAX_DISTANCE; --r)
        {
            if (existingOrganelles.IsOrganellePositionFree(organelle, 0, r, 0, workMemory2, out _))
            {
                result.Position = new Hex(0, r);
                return result;
            }
        }

        return null;
    }

    private static OrganelleTemplate? GetBackPosition(OrganelleDefinition organelle,
        OrganelleLayout<OrganelleTemplate> existingOrganelles, List<Hex> workMemory1, HashSet<Hex> workMemory2)
    {
        var result = new OrganelleTemplate(organelle, new Hex(0, 0), 0);

        existingOrganelles.ComputeHexCache(workMemory2, workMemory1);

        // Assume can't be placed at 0,0 so start at 1
        for (int r = 1; r < Constants.DIRECTION_ORGANELLE_CHECK_MAX_DISTANCE; ++r)
        {
            if (existingOrganelles.IsOrganellePositionFree(organelle, 0, r, 0, workMemory2, out _))
            {
                result.Position = new Hex(0, r);
                return result;
            }
        }

        return null;
    }

    private static HexWithData<CellTemplate>? GetAdjacentPosition(IReadOnlyCellTemplate cellTemplate, Hex.HexSide side,
        Hex oldHex, CellType newCellType, IndividualHexLayout<CellTemplate> existingCells)
    {
        var newHexPosition = oldHex - Hex.HexNeighbourOffset[side];
        var orientation = cellTemplate.Orientation;

        if (!existingCells.CanPlace(newHexPosition))
            return null;

        var newCellTemplate = new CellTemplate(newCellType, newHexPosition, orientation);
        return new HexWithData<CellTemplate>(newCellTemplate, newHexPosition, orientation);
    }

    private static HexWithData<CellTemplate>? GetCenterlineFrontPosition(CellType newCellType,
        IndividualHexLayout<CellTemplate> existingCells)
    {
        // Assume can't be placed at 0,0 so start at -1
        for (int r = -1; r > -Constants.DIRECTION_ORGANELLE_CHECK_MAX_DISTANCE; --r)
        {
            var newHexPosition = new Hex(0, r);
            if (existingCells.CanPlace(newHexPosition))
            {
                var result = new HexWithData<CellTemplate>(new CellTemplate(newCellType, newHexPosition, 0),
                    newHexPosition, 0);
                return result;
            }
        }

        return null;
    }

    private static HexWithData<CellTemplate>? GetCenterlineRearPosition(CellType newCellType,
        IndividualHexLayout<CellTemplate> existingCells)
    {
        // Assume can't be placed at 0,0 so start at 1
        for (int r = 1; r < Constants.DIRECTION_ORGANELLE_CHECK_MAX_DISTANCE; ++r)
        {
            var newHexPosition = new Hex(0, r);
            if (existingCells.CanPlace(newHexPosition))
            {
                var result = new HexWithData<CellTemplate>(new CellTemplate(newCellType, newHexPosition, 0),
                    newHexPosition, 0);
                return result;
            }
        }

        return null;
    }

    private static Hex.HexSide[] SideTraversalOrder(Hex hex, Direction direction, Random random)
    {
        if (hex.Q < 0)
        {
            if (direction == Direction.Front)
            {
                return TraversalOrder1;
            }

            if (direction == Direction.Rear)
            {
                return TraversalOrder2;
            }

            if (hex.R < 0)
            {
                return TraversalOrder3;
            }

            return TraversalOrder4;
        }

        if (hex.Q > 0)
        {
            if (direction == Direction.Front)
            {
                return TraversalOrder1;
            }

            if (direction == Direction.Rear)
            {
                return TraversalOrder2;
            }

            if (hex.R < 0)
            {
                return TraversalOrder5;
            }

            return TraversalOrder6;
        }

        if (random.Next(2) == 1)
        {
            return TraversalOrder7;
        }

        return TraversalOrder8;
    }

    public readonly record struct Mutant(Species Species, double MP);
}
