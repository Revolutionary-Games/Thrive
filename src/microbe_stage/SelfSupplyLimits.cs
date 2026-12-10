using System;
using System.Collections.Generic;

/// <summary>
///   Result of <see cref="SelfSupplySolver"/>. Tells how fast processes can run (as a fraction of their environment
///   limited speed) when some of their inputs are not present in the environment and must instead be produced by the
///   organism itself.
/// </summary>
/// <remarks>
///   <para>
///     Process speed calculations that take an instance of this use the limits here instead of the simple check
///     that all process inputs are present in the biome. Processes that are not known by an instance of this fall
///     back to that simple check.
///   </para>
///   <para>
///     When a solve includes multiple groups (cell types in a multicellular organism), the top level object
///     describes the whole organism and <see cref="GetGroupLimits"/> gives access to the per group results.
///   </para>
/// </remarks>
public class SelfSupplyLimits
{
    private readonly Dictionary<BioProcess, ProcessLimit> processLimits = new();
    private readonly Dictionary<Compound, CompoundSupply> compoundSupplies = new();

    private List<SelfSupplyLimits>? groups;
    private int usedGroups;

    /// <summary>
    ///   The compound amount type these limits were calculated with. Process speeds should be calculated with the
    ///   same amount type for the limits to be accurate.
    /// </summary>
    public CompoundAmountType AmountType { get; private set; }

    /// <summary>
    ///   Number of groups that have results. 0 if this object is a group result itself.
    /// </summary>
    public int GroupCount => usedGroups;

    /// <summary>
    ///   Information about all compounds that the organism (or group) needed to supply itself.
    /// </summary>
    public IReadOnlyDictionary<Compound, CompoundSupply> CompoundSupplies => compoundSupplies;

    /// <summary>
    ///   True if any process needed a compound the environment doesn't provide. When false, all processes known by
    ///   this can run at their full speed.
    /// </summary>
    public bool HasSelfSuppliedCompounds => compoundSupplies.Count > 0;

    public bool TryGetProcessLimit(BioProcess process, out ProcessLimit limit)
    {
        return processLimits.TryGetValue(process, out limit);
    }

    public bool TryGetCompoundSupply(Compound compound, out CompoundSupply supply)
    {
        return compoundSupplies.TryGetValue(compound, out supply);
    }

    /// <summary>
    ///   Gets the results for a single group (for example a single cell type in a multicellular organism).
    ///   Compounds shared within the organism are calculated organism-wide, so their info is the same in each group.
    /// </summary>
    /// <param name="group">The group index that was used when adding processes to the solver</param>
    /// <returns>The group's limits</returns>
    /// <exception cref="KeyNotFoundException">If the group has no results</exception>
    public SelfSupplyLimits GetGroupLimits(int group)
    {
        if (groups == null || group < 0 || group >= usedGroups)
            throw new KeyNotFoundException($"No self-supply results for group {group}");

#if DEBUG
        if (usedGroups > groups.Count)
        {
            throw new InvalidOperationException(
                "Group count is greater than the number of groups (variable is not in sync)");
        }
#endif

        return groups[group];
    }

    internal void Reset(CompoundAmountType amountType, int groupCount)
    {
        AmountType = amountType;
        processLimits.Clear();
        compoundSupplies.Clear();

        if (groupCount > 0)
        {
            groups ??= new List<SelfSupplyLimits>();

            while (groups.Count < groupCount)
                groups.Add(new SelfSupplyLimits());

            for (int i = 0; i < groupCount; ++i)
                groups[i].Reset(amountType, 0);
        }

        usedGroups = groupCount;
    }

    internal void SetProcessLimit(BioProcess process, ProcessLimit limit)
    {
        processLimits[process] = limit;
    }

    internal void SetCompoundSupply(Compound compound, CompoundSupply supply)
    {
        compoundSupplies[compound] = supply;
    }

    /// <summary>
    ///   How fast a process can run due to self-supplied inputs
    /// </summary>
    /// <param name="Limit">Multiplier (between 0 and 1) on the process speed</param>
    /// <param name="LimitingCompound">
    ///   The self-supplied input that limits the speed the most. <see cref="Compound.Invalid"/> if the process is
    ///   not limited by self-supplied inputs.
    /// </param>
    public readonly record struct ProcessLimit(float Limit, Compound LimitingCompound);

    /// <summary>
    ///   Supply and demand of a compound that the environment doesn't provide (so the organism needs to produce it
    ///   itself)
    /// </summary>
    /// <param name="Production">
    ///   Amount produced per second by the organism's processes (when those are limited by the supply of their
    ///   inputs)
    /// </param>
    /// <param name="Demand">
    ///   Amount per second the processes using this compound would consume if this compound was not limiting them
    /// </param>
    /// <param name="StorageBuffer">
    ///   Extra supply rate (per second) from stored compounds that was assumed to be available
    /// </param>
    /// <param name="Shared">
    ///   True when this compound is shared between the cells of a multicellular organism and so the values are for
    ///   the whole organism
    /// </param>
    public readonly record struct CompoundSupply(float Production, float Demand, float StorageBuffer, bool Shared);
}
