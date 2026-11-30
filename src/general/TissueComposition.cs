using System.Collections.Generic;
using System.Numerics;

/// <summary>
///   Derived, read-only summary of what a species body is made of. It describes the body plan in terms of tissues:
///   how many tissue units there are, how many distinct cell types they use and which functional roles those cell
///   types cover.
/// </summary>
/// <remarks>
///   <para>
///     This is intentionally derived data and is not saved. Tissue level information comes from the existing cell
///     types (multicellular cells and macroscopic metaballs), so every old save keeps loading and every new body plan
///     automatically gets a tissue composition without a save version bump.
///   </para>
///   <para>
///     The composition is the shared skeleton that multicellular and macroscopic code can both build on: scoring,
///     editor UI and future organ systems can ask the same object instead of each deriving roles again.
///   </para>
/// </remarks>
public class TissueComposition
{
    private TissueComposition(int tissueCount, int cellTypeCount, int contributingCellTypeCount,
        int tissueBlockCount, CellFunctionalRole coveredRoles, CellFunctionalRole dividedRoles,
        IReadOnlyDictionary<CellFunctionalRole, int> tissuesPerRole)
    {
        TissueCount = tissueCount;
        CellTypeCount = cellTypeCount;
        ContributingCellTypeCount = contributingCellTypeCount;
        TissueBlockCount = tissueBlockCount;
        CoveredRoles = coveredRoles;
        DividedRoles = dividedRoles;
        TissuesPerRole = tissuesPerRole;
    }

    /// <summary>
    ///   Number of tissue units in the body: cells for multicellular species, metaballs for macroscopic species.
    /// </summary>
    public int TissueCount { get; }

    /// <summary>
    ///   Number of distinct cell types used by the body plan.
    /// </summary>
    public int CellTypeCount { get; }

    /// <summary>
    ///   Number of distinct cell types that actually contribute at least one functional role. A cell type that only
    ///   exists as a plain cytoplasm filler does not count as a specialised tissue.
    /// </summary>
    public int ContributingCellTypeCount { get; }

    /// <summary>
    ///   Number of contiguous tissue blocks. A block is a connected group of touching tissue units of the same cell
    ///   type, so a body plan with the same cell type in two separate places counts as two blocks.
    /// </summary>
    public int TissueBlockCount { get; }

    /// <summary>
    ///   Combined roles covered by the cell types used in the body plan.
    /// </summary>
    public CellFunctionalRole CoveredRoles { get; }

    /// <summary>
    ///   How many tissue units cover each role (one unit can cover several roles).
    /// </summary>
    public IReadOnlyDictionary<CellFunctionalRole, int> TissuesPerRole { get; }

    /// <summary>
    ///   Number of tissue units covering the movement role.
    /// </summary>
    public int MovementTissueCount => TissuesPerRole[CellFunctionalRole.Movement];

    /// <summary>
    ///   Roles that are covered by only some of the contributing cell types. These are the roles that actually
    ///   require a division of labour, as opposed to a role every cell type already covers.
    /// </summary>
    public CellFunctionalRole DividedRoles { get; }

    /// <summary>
    ///   Number of distinct functional roles covered by the body plan.
    /// </summary>
    public int RoleCount => BitOperations.PopCount((uint)CoveredRoles);

    /// <summary>
    ///   Number of roles that are covered by only a subset of the contributing cell types.
    /// </summary>
    public int DividedRoleCount => BitOperations.PopCount((uint)DividedRoles);

    /// <summary>
    ///   True when at least one role is actually distributed between contributing cell types, rather than one type
    ///   covering every role by itself.
    /// </summary>
    public bool HasDivisionOfLabour => DividedRoleCount > 0;

    /// <summary>
    ///   Builds a composition from a multicellular body plan. Normal species use the compact editor cells so
    ///   adjacency is the authored topology, not the expanded organelle footprint. Manual player layouts use the
    ///   final gameplay positions, because that is the body the player actually built.
    /// </summary>
    public static TissueComposition FromMulticellular(MulticellularSpecies species)
    {
        // Manual player layouts keep compact editor positions but store the final physical body in the gameplay
        // layout. Fragmentation must follow the body the player actually built. Auto-evo clones do not copy the
        // manual flag, so this branch never touches their intentionally missing gameplay layout.
        var cellTypes = new List<CellType>();
        var positions = new List<Hex>();
        var owners = new Dictionary<Hex, int>();
        List<CellTemplate>? manualCells = null;

        if (species.UsesManualPlayerLayout && species.ModifiableGameplayCells is { Count: > 0 })
        {
            manualCells = new List<CellTemplate>();

            foreach (var cell in species.ModifiableGameplayCells)
            {
                AddCell(cell.CellType, cell.Position);
                manualCells.Add(cell);
            }
        }
        else
        {
            foreach (var cell in species.EditorCells)
            {
                if (cell.Data is CellTemplate template)
                    AddCell(template.CellType, cell.Position);
            }
        }

        void AddCell(IReadOnlyCellTypeDefinition definition, Hex position)
        {
            if (definition is not CellType cellType)
                return;

            var index = cellTypes.Count;
            cellTypes.Add(cellType);
            positions.Add(position);
            owners[position] = index;
        }

        return FromCellTypes(cellTypes, manualCells != null ?
            CountBlocksWithFootprints(manualCells, species.ModifiableGameplayCells) :
            CountBlocks(cellTypes, positions, owners));
    }

    /// <summary>
    ///   Builds the composition of a macroscopic species from its placed metaballs.
    /// </summary>
    public static TissueComposition FromMacroscopic(MacroscopicSpecies species)
    {
        var cellTypes = new List<IReadOnlyCellDefinition>(species.BodyLayout.Count);
        var metaballs = new List<IReadonlyMacroscopicMetaball>(species.BodyLayout.Count);

        foreach (var metaball in species.BodyLayout)
        {
            cellTypes.Add(metaball.CellType);
            metaballs.Add(metaball);
        }

        return FromCellTypes(cellTypes, CountMacroscopicBlocks(metaballs));
    }

    /// <summary>
    ///   Counts contiguous tissue blocks in a macroscopic body. Metaballs of the same cell type that are connected
    ///   through parent links form one block, separate groups of the same type are separate blocks.
    /// </summary>
    /// <summary>
    ///   Builds a composition from a flat list of tissue units (one entry per cell or metaball).
    /// </summary>
    /// <param name="tissueCellTypes">Cell definition of each tissue unit</param>
    /// <param name="tissueBlockCount">Known number of contiguous blocks, or the unit count when unknown</param>
    public static TissueComposition FromCellTypes(IReadOnlyList<IReadOnlyCellDefinition> tissueCellTypes,
        int tissueBlockCount)
    {
        var typeIndices = new Dictionary<IReadOnlyCellDefinition, int>(ReferenceEqualityComparer.Instance);
        var rolesByType = new List<CellFunctionalRole>();
        var roles = CellFunctionalRole.None;
        var tissuesPerRole = new Dictionary<CellFunctionalRole, int>();

        foreach (var cellType in tissueCellTypes)
        {
            var typeIndex = typeIndices.Count;

            if (!typeIndices.TryGetValue(cellType, out var existing))
            {
                typeIndices[cellType] = typeIndex;
                var typeRoles = CellFunctionalRoleCalculator.GetTissueRoles(cellType);
                rolesByType.Add(typeRoles);
                roles |= typeRoles;
            }
            else
            {
                typeIndex = existing;
            }

            // Multiplicity is kept: two tissue units of the same cell type count as two tissues for that role, while
            // the role itself is only classified once per distinct cell type.
            foreach (var role in CellFunctionalRoleCalculator.Split(rolesByType[typeIndex]))
            {
                tissuesPerRole.TryGetValue(role, out var current);
                tissuesPerRole[role] = current + 1;
            }
        }

        foreach (var role in CellFunctionalRoleCalculator.AllRoles)
            tissuesPerRole.TryAdd(role, 0);

        var contributingTypes = 0;
        foreach (var typeRoles in rolesByType)
        {
            if (typeRoles != CellFunctionalRole.None)
                ++contributingTypes;
        }

        var dividedRoles = CellFunctionalRole.None;
        foreach (var role in CellFunctionalRoleCalculator.AllRoles)
        {
            var coveringTypes = 0;
            foreach (var typeRoles in rolesByType)
            {
                if ((typeRoles & role) != 0)
                    ++coveringTypes;
            }

            if (coveringTypes > 0 && coveringTypes < contributingTypes)
                dividedRoles |= role;
        }

        return new TissueComposition(tissueCellTypes.Count, typeIndices.Count, contributingTypes, tissueBlockCount,
            roles, dividedRoles, tissuesPerRole);
    }

    public override string ToString()
    {
        return $"Tissues: {TissueCount}, blocks: {TissueBlockCount}, cell types: {CellTypeCount}, " +
            $"roles: {RoleCount}";
    }

    /// <summary>
    ///   Counts blocks for manual player layouts. Manual cells can be multi-hex, so two cells of the same type may
    ///   touch through organelle hexes while their roots are farther apart. Each cell's oriented footprint is used
    ///   for the neighbour test, matching how the gameplay layout itself determines contact.
    /// </summary>
    private static int CountBlocksWithFootprints(IReadOnlyList<CellTemplate> cells, CellLayout<CellTemplate> layout)
    {
        var ownerByHex = new Dictionary<Hex, int>();
        var footprints = new List<Hex>[cells.Count];
        var temporary = new List<Hex>();

        for (var i = 0; i < cells.Count; ++i)
        {
            layout.GetHexComponentPositions(cells[i], temporary);
            var footprint = new List<Hex>(temporary.Count);

            foreach (var localHex in temporary)
            {
                var hex = cells[i].Position + localHex;
                footprint.Add(hex);
                ownerByHex[hex] = i;
            }

            footprints[i] = footprint;
        }

        var blocks = 0;
        var visited = new bool[cells.Count];
        var queue = new Queue<int>();

        for (var i = 0; i < cells.Count; ++i)
        {
            if (visited[i])
                continue;

            ++blocks;
            visited[i] = true;
            queue.Clear();
            queue.Enqueue(i);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();

                foreach (var hex in footprints[current])
                {
                    foreach (var offset in Hex.HexNeighbourOffset.Values)
                    {
                        if (!ownerByHex.TryGetValue(hex + offset, out var neighbourIndex) ||
                            neighbourIndex == current || visited[neighbourIndex])
                        {
                            continue;
                        }

                        if (ReferenceEquals(cells[neighbourIndex].CellType, cells[current].CellType))
                        {
                            visited[neighbourIndex] = true;
                            queue.Enqueue(neighbourIndex);
                        }
                    }
                }
            }
        }

        return blocks;
    }

    private static int CountBlocks(IReadOnlyList<CellType> cellTypes, IReadOnlyList<Hex> positions,
        IReadOnlyDictionary<Hex, int> owners)
    {
        var blocks = 0;
        var visited = new bool[cellTypes.Count];
        var queue = new Queue<int>();

        for (var i = 0; i < cellTypes.Count; ++i)
        {
            if (visited[i])
                continue;

            ++blocks;
            visited[i] = true;
            queue.Clear();
            queue.Enqueue(i);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();

                foreach (var offset in Hex.HexNeighbourOffset.Values)
                {
                    var neighbourHex = positions[current] + offset;

                    if (!owners.TryGetValue(neighbourHex, out var neighbourIndex) || visited[neighbourIndex])
                        continue;

                    if (ReferenceEquals(cellTypes[neighbourIndex], cellTypes[current]))
                    {
                        visited[neighbourIndex] = true;
                        queue.Enqueue(neighbourIndex);
                    }
                }
            }
        }

        return blocks;
    }

    private static int CountMacroscopicBlocks(IReadOnlyList<IReadonlyMacroscopicMetaball> metaballs)
    {
        var blocks = 0;
        var visited = new bool[metaballs.Count];

        for (var i = 0; i < metaballs.Count; ++i)
        {
            if (visited[i])
                continue;

            ++blocks;
            visited[i] = true;
            var queue = new Queue<int>();
            queue.Enqueue(i);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();

                for (var other = 0; other < metaballs.Count; ++other)
                {
                    if (visited[other] || !ReferenceEquals(metaballs[other].CellType, metaballs[current].CellType))
                    {
                        continue;
                    }

                    if (!AreConnected(metaballs[current], metaballs[other]))
                        continue;

                    visited[other] = true;
                    queue.Enqueue(other);
                }
            }
        }

        return blocks;
    }

    private static bool AreConnected(IReadonlyMacroscopicMetaball first, IReadonlyMacroscopicMetaball second)
    {
        return ReferenceEquals(first.Parent, second) || ReferenceEquals(second.Parent, first);
    }
}
