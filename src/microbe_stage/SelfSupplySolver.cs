using System;
using System.Collections.Generic;
using Systems;

/// <summary>
///   Calculates how fast processes can run when their inputs are not present in the environment but the organism
///   produces them itself (for example glucose made by photosynthesis in a patch without glucose). Results are
///   written to <see cref="SelfSupplyLimits"/>.
/// </summary>
/// <remarks>
///   <para>
///     Every process input (other than ATP, which is handled by the energy balance) that is not present in the
///     biome is a self-supplied compound. Processes using such compounds are slowed down so that their total use of
///     the compound is at most what the organism produces (plus any storage buffer that was added). When multiple
///     processes compete for a compound, they get an equal fraction of their demand.
///   </para>
///   <para>
///     Processes are added in groups (for example cell types of a multicellular organism, a single cell uses just
///     one group). Compounds that can be distributed in a colony (<see cref="CompoundDefinition.CanBeDistributed"/>)
///     are pooled for the whole organism, other compounds are only shared within a group.
///   </para>
///   <para>
///     Instances of this class are working memory that can be reused between solves but are not thread safe.
///   </para>
/// </remarks>
public class SelfSupplySolver
{
    /// <summary>
    ///   Limits maximum iterations of the solver. This is an iterative solver as multiple processes can produce and
    ///   consume different compounds and thus the available inputs can change after each solving step. Usually the
    ///   result variance starts to go down quickly, but it can take a while for the solver to converge. And in some
    ///   cases it doesn't converge so we have this absolute limit.
    /// </summary>
    private const int MAX_ITERATIONS = 100;

    // TODO: this can probably be increased a little bit to skip unnecessary iterations.
    private const float CONVERGENCE_THRESHOLD = 0.00001f;

    /// <summary>
    ///   Group value used for compound pools shared by the whole organism
    /// </summary>
    private const int SHARED_POOL_GROUP = -1;

    private readonly List<ProcessEntry> entries = new();
    private readonly Dictionary<(BioProcess Process, int Group), int> entryIndices = new();

    private readonly List<PoolUse> entryInputs = new();
    private readonly List<PoolUse> entryOutputs = new();

    private readonly List<CompoundPool> pools = new();
    private readonly Dictionary<(Compound Compound, int Group), int> poolIndices = new();

    private readonly Dictionary<Compound, bool> compoundAvailableInBiome = new();
    private readonly Dictionary<Compound, float> storageBuffers = new();

    private readonly Dictionary<BioProcess, OrganismProcessSum> organismProcessSums = new();
    private readonly Dictionary<Compound, SelfSupplyLimits.CompoundSupply> organismGroupSupplySums = new();

    private IBiomeConditions? biome;
    private int groupCount;

    /// <summary>
    ///   Calculates limits for a single cell. Allocates a new solver so this should not be used in performance
    ///   critical code.
    /// </summary>
    /// <param name="organelles">Organelles of the cell</param>
    /// <param name="speedModifier">Process speed modifier (tolerances and specialization)</param>
    /// <param name="biome">The environment the cell is in</param>
    /// <param name="amountType">How environmental compounds are sampled</param>
    /// <param name="result">Existing object to put the result in, if null a new one is created</param>
    /// <returns>The result</returns>
    public static SelfSupplyLimits CalculateForCell(IReadOnlyList<OrganelleTemplate> organelles, float speedModifier,
        IBiomeConditions biome, CompoundAmountType amountType, SelfSupplyLimits? result = null)
    {
        result ??= new SelfSupplyLimits();

        new SelfSupplySolver().SolveForCell(organelles, speedModifier, biome, amountType, result);
        return result;
    }

    /// <summary>
    ///   Calculates limits for a single cell (or cell type that doesn't share compounds with other cells) reusing
    ///   this solver's memory. Forgets all previously added data.
    /// </summary>
    /// <param name="organelles">Organelles of the cell</param>
    /// <param name="speedModifier">Process speed modifier (tolerances and specialization)</param>
    /// <param name="biomeConditions">The environment the cell is in</param>
    /// <param name="amountType">How environmental compounds are sampled</param>
    /// <param name="result">Where to put the result</param>
    public void SolveForCell(IReadOnlyList<OrganelleTemplate> organelles, float speedModifier,
        IBiomeConditions biomeConditions, CompoundAmountType amountType, SelfSupplyLimits result)
    {
        Begin(biomeConditions);
        AddOrganelles(organelles, speedModifier, 0);
        Solve(amountType, result);
    }

    /// <summary>
    ///   Variant of the other <c>SolveForCell</c> overload for other organelle collection types
    /// </summary>
    public void SolveForCell(IEnumerable<IReadOnlyOrganelleTemplate> organelles, float speedModifier,
        IBiomeConditions biomeConditions, CompoundAmountType amountType, SelfSupplyLimits result)
    {
        Begin(biomeConditions);
        AddOrganelles(organelles, speedModifier, 0);
        Solve(amountType, result);
    }

    /// <summary>
    ///   Starts a new calculation, forgetting all previously added data
    /// </summary>
    /// <param name="biomeConditions">The environment the organism is in</param>
    public void Begin(IBiomeConditions biomeConditions)
    {
        biome = biomeConditions;
        groupCount = 0;

        entries.Clear();
        entryIndices.Clear();
        entryInputs.Clear();
        entryOutputs.Clear();
        pools.Clear();
        poolIndices.Clear();
        compoundAvailableInBiome.Clear();
        storageBuffers.Clear();
    }

    /// <summary>
    ///   Adds all processes of the organelles (taking upgrades changing the processes into account the same way as
    ///   the compound and energy balance calculations in <see cref="ProcessSystem"/> do)
    /// </summary>
    /// <param name="organelles">The organelles to add</param>
    /// <param name="speedModifier">
    ///   Speed modifier of the processes (environmental tolerance modifier multiplied by the specialization). If the
    ///   same group has multiple identical cells, this can be the sum of their modifiers.
    /// </param>
    /// <param name="group">The group (cell type) these belong to</param>
    public void AddOrganelles(IReadOnlyList<OrganelleTemplate> organelles, float speedModifier, int group)
    {
        RegisterGroup(group);

        int count = organelles.Count;
        for (int i = 0; i < count; ++i)
        {
            AddProcesses(ProcessSystem.GetOrganelleProcesses(organelles[i]), speedModifier, group);
        }
    }

    /// <summary>
    ///   Variant of <see cref="AddOrganelles(IReadOnlyList{OrganelleTemplate},float,int)"/> for other collection
    ///   types
    /// </summary>
    public void AddOrganelles(IEnumerable<IReadOnlyOrganelleTemplate> organelles, float speedModifier, int group)
    {
        RegisterGroup(group);

        foreach (var organelle in organelles)
        {
            AddProcesses(ProcessSystem.GetOrganelleProcesses(organelle), speedModifier, group);
        }
    }

    public void AddProcesses(List<TweakedProcess> processes, float speedModifier, int group)
    {
        RegisterGroup(group);

        int count = processes.Count;
        for (int i = 0; i < count; ++i)
        {
            AddProcess(processes[i], speedModifier, group);
        }
    }

    /// <summary>
    ///   Adds a single process to the calculation
    /// </summary>
    /// <param name="process">The process and its rate</param>
    /// <param name="speedModifier">Extra speed modifier for the process</param>
    /// <param name="group">Group (cell type) of the process, must not be negative</param>
    public void AddProcess(TweakedProcess process, float speedModifier, int group)
    {
        RegisterGroup(group);

        var baseSpeed = process.Rate * speedModifier;

        if (entryIndices.TryGetValue((process.Process, group), out var existingIndex))
        {
            // Identical processes use inputs in the same ratios, so they can just be combined
            var existing = entries[existingIndex];
            existing.BaseSpeed += baseSpeed;
            entries[existingIndex] = existing;
            return;
        }

        var entry = new ProcessEntry
        {
            Process = process.Process,
            Group = group,
            BaseSpeed = baseSpeed,
            InputStart = entryInputs.Count,
        };

        foreach (var input in process.Process.Inputs)
        {
            var compound = input.Key.ID;

            // ATP is handled by the energy balance and not here
            if (compound == Compound.ATP)
                continue;

            if (IsAvailableInBiome(compound))
                continue;

            var poolGroup = input.Key.CanBeDistributed ? SHARED_POOL_GROUP : group;

            if (!poolIndices.TryGetValue((compound, poolGroup), out var poolIndex))
            {
                poolIndex = pools.Count;
                pools.Add(new CompoundPool
                {
                    Compound = compound,
                    Group = poolGroup,
                });

                poolIndices[(compound, poolGroup)] = poolIndex;
            }

            entryInputs.Add(new PoolUse(poolIndex, input.Value));
        }

        entry.InputCount = entryInputs.Count - entry.InputStart;

        entryIndices[(process.Process, group)] = entries.Count;
        entries.Add(entry);
    }

    /// <summary>
    ///   Adds extra supply of a compound from storage. This is used to take into account that the organism can store
    ///   compounds made during the day to be used during the night.
    /// </summary>
    /// <param name="compound">The compound the buffer is for</param>
    /// <param name="ratePerSecond">
    ///   How much of the compound can be taken from storage per second. Infinity is allowed and means that the
    ///   compound is assumed to be always available (as long as the organism has it stored).
    /// </param>
    /// <remarks>
    ///   <para>
    ///     Storage buffers only apply to compounds shared by the whole organism. Currently, there are no processes
    ///     outputting non-shared compounds (other than ATP), so this is not a problem.
    ///   </para>
    /// </remarks>
    public void AddStorageBuffer(Compound compound, float ratePerSecond)
    {
        if (ratePerSecond <= 0)
            return;

        storageBuffers.TryGetValue(compound, out var existing);
        storageBuffers[compound] = existing + ratePerSecond;
    }

    /// <summary>
    ///   Removes all storage buffers added so far. Storage buffers otherwise apply to all following solves.
    /// </summary>
    public void ClearStorageBuffers()
    {
        storageBuffers.Clear();
    }

    /// <summary>
    ///   Adds storage buffers based on how much the organism can store during the day. The stored amount is limited
    ///   by the organism's storage capacity and the surplus production during the day. The stored amount is then
    ///   spread over the night.
    /// </summary>
    /// <param name="daySupply">
    ///   Results of a solve done with <see cref="CompoundAmountType.Biome"/> amounts (and no storage buffers)
    /// </param>
    /// <param name="dayEquilibriumBalances">
    ///   If not null, the daytime compound balances at ATP equilibrium (from
    ///   <see cref="ProcessSystem.ComputeCompoundBalanceAtEquilibrium"/> calculated with the
    ///   <paramref name="daySupply"/> limits). These are used for the surplus as an organism making more ATP than
    ///   it needs uses less of its self-made compounds than the full speed demand in <paramref name="daySupply"/>.
    /// </param>
    /// <param name="specificCapacities">
    ///   Organism's extra compound specific storage capacities (on top of the nominal capacity, like what
    ///   <see cref="MicrobeInternalCalculations.AddSpecificCapacity"/> calculates)
    /// </param>
    /// <param name="nominalCapacity">Organism's storage capacity for all compounds</param>
    /// <param name="worldSettings">Settings to get the day length from</param>
    /// <param name="currentSupply">
    ///   If not null, results of a solve at the time the buffers are for (without storage buffers). Stored
    ///   compounds only make up for production that is missing compared to the day, so the buffer is limited by
    ///   that (and is zero during the day).
    /// </param>
    /// <remarks>
    ///   <para>
    ///     This slightly overestimates the stored amount as the day amounts are used for the whole day even though
    ///     there is a gradual change between day and night.
    ///   </para>
    /// </remarks>
    public void AddStorageBuffersFromDaySurplus(SelfSupplyLimits daySupply,
        Dictionary<Compound, CompoundBalance>? dayEquilibriumBalances, Dictionary<Compound, float> specificCapacities,
        float nominalCapacity, WorldGenerationSettings worldSettings, SelfSupplyLimits? currentSupply = null)
    {
        if (!worldSettings.DayNightCycleEnabled)
            return;

        var daySeconds = worldSettings.DayLength * worldSettings.DaytimeFraction;
        var nightSeconds = worldSettings.DayLength * (1 - worldSettings.DaytimeFraction);

        if (nightSeconds <= 0 || daySeconds <= 0)
            return;

        foreach (var entry in daySupply.CompoundSupplies)
        {
            var supply = entry.Value;
            if (!supply.Shared)
                continue;

            // Supply fractions use the full speed demand, but the stored amount is what is actually left over
            float surplus;
            if (dayEquilibriumBalances != null && dayEquilibriumBalances.TryGetValue(entry.Key, out var dayBalance))
            {
                surplus = dayBalance.Balance;
            }
            else
            {
                surplus = supply.Production - supply.Demand;
            }

            if (surplus <= 0)
                continue;

            // Specialized storage is in addition to the normal storage, the same way as in CompoundBag
            var capacity = nominalCapacity + specificCapacities.GetValueOrDefault(entry.Key);

            var stored = MathF.Min(capacity, surplus * daySeconds);

            var bufferRate = stored / nightSeconds;

            // Stored compounds can't make the organism use more than what it can make during the day
            if (currentSupply != null)
            {
                currentSupply.TryGetCompoundSupply(entry.Key, out var current);
                bufferRate = MathF.Min(bufferRate, supply.Production - current.Production);
            }

            AddStorageBuffer(entry.Key, bufferRate);
        }
    }

    /// <summary>
    ///   Assumes compounds the organism produces in <paramref name="daySupply"/> are always available from storage.
    ///   This is used to calculate how fast stored compounds are drained when the organism can't produce them (for
    ///   example during the night).
    /// </summary>
    /// <param name="daySupply">Results of a solve done with daytime compound amounts</param>
    public void AddUnlimitedStorageForProducedCompounds(SelfSupplyLimits daySupply)
    {
        foreach (var entry in daySupply.CompoundSupplies)
        {
            if (!entry.Value.Shared || entry.Value.Production <= 0)
                continue;

            AddStorageBuffer(entry.Key, float.PositiveInfinity);
        }
    }

    /// <summary>
    ///   Solves the daytime limits (with <see cref="CompoundAmountType.Biome"/> amounts) and the limits to use for
    ///   calculating how fast stored compounds are drained during the night (with
    ///   <see cref="CompoundAmountType.Minimum"/> amounts and assuming compounds made during the day are stored).
    /// </summary>
    /// <param name="dayResult">Receives the daytime limits</param>
    /// <param name="nightDrainResult">Receives the night limits</param>
    /// <remarks>
    ///   <para>
    ///     The night limits are not meant for showing whether the organism has enough of something during the night
    ///     as they assume an unlimited storage. Instead, those are used to calculate how much the organism uses
    ///     stored compounds. If the processes using self-made compounds were limited during the night, the night
    ///     balance would claim that stored compounds don't get used at all. Any storage buffers are cleared by this
    ///     method.
    ///   </para>
    /// </remarks>
    public void SolveDayAndNightDrain(SelfSupplyLimits dayResult, SelfSupplyLimits nightDrainResult)
    {
        ClearStorageBuffers();
        Solve(CompoundAmountType.Biome, dayResult);

        AddUnlimitedStorageForProducedCompounds(dayResult);
        Solve(CompoundAmountType.Minimum, nightDrainResult);

        ClearStorageBuffers();
    }

    /// <summary>
    ///   Solves the limits for the current time of day taking into account that the organism can store compounds
    ///   it makes during the day to use during the night (limited by the storage capacity). Stored compounds are
    ///   only used to make up for the production missing compared to the day.
    /// </summary>
    /// <param name="daySupply">Daytime limits, for example from <see cref="SolveDayAndNightDrain"/></param>
    /// <param name="dayEquilibriumBalances">
    ///   Optional daytime balances at ATP equilibrium, see <see cref="AddStorageBuffersFromDaySurplus"/>
    /// </param>
    /// <param name="specificCapacities">
    ///   Organism's extra compound specific storage capacities (on top of the nominal capacity, like what
    ///   <see cref="MicrobeInternalCalculations.AddSpecificCapacity"/> calculates)
    /// </param>
    /// <param name="nominalCapacity">Organism's storage capacity for all compounds</param>
    /// <param name="worldSettings">Settings for the day length</param>
    /// <param name="result">Receives the limits</param>
    public void SolveCurrentWithStorage(SelfSupplyLimits daySupply,
        Dictionary<Compound, CompoundBalance>? dayEquilibriumBalances, Dictionary<Compound, float> specificCapacities,
        float nominalCapacity, WorldGenerationSettings worldSettings, SelfSupplyLimits result)
    {
        // First calculate without storage to know how much production is missing compared to the day
        ClearStorageBuffers();
        Solve(CompoundAmountType.Current, result);

        AddStorageBuffersFromDaySurplus(daySupply, dayEquilibriumBalances, specificCapacities, nominalCapacity,
            worldSettings, result);
        Solve(CompoundAmountType.Current, result);

        ClearStorageBuffers();
    }

    /// <summary>
    ///   Calculates the limits and writes them to <paramref name="result"/>. Can be called multiple times with
    ///   different amount types (and storage buffers) without needing to add the processes again.
    /// </summary>
    /// <param name="amountType">
    ///   How changes in the environment during a day are handled. Should match what the process speeds are later
    ///   calculated with.
    /// </param>
    /// <param name="result">Where to put the results, any previous data in it is cleared</param>
    public void Solve(CompoundAmountType amountType, SelfSupplyLimits result)
    {
        if (biome == null)
            throw new InvalidOperationException("Begin needs to be called first");

        UpdateEntrySpeeds(amountType);
        ResolveOutputsAndDemands();

        int entryCount = entries.Count;
        int poolCount = pools.Count;

        // Processes not needing self-supplied compounds always run at full speed. Others start at zero and are
        // increased step by step. This makes sure that a closed loop of processes with no outside source of the
        // compounds doesn't sustain itself.
        for (int i = 0; i < entryCount; ++i)
        {
            var entry = entries[i];
            entry.Limit = entry.InputCount > 0 ? 0 : 1;
            entry.LimitingCompound = Compound.Invalid;
            entries[i] = entry;
        }

        if (poolCount > 0)
        {
            for (int iteration = 0; iteration < MAX_ITERATIONS; ++iteration)
            {
                UpdatePoolSupply();

                if (UpdateEntryLimits() < CONVERGENCE_THRESHOLD)
                    break;
            }

            // Make sure the reported supply matches the final limits
            UpdatePoolSupply();
        }

        WriteResults(amountType, result);
    }

    private static float CalculateSupplyFraction(float production, float storageBuffer, float demand)
    {
        if (demand <= 0)
            return 1;

        // Infinite storage buffer results in infinity here, which is then clamped to 1
        return MathF.Min(1, (production + storageBuffer) / demand);
    }

    /// <summary>
    ///   Makes sure the group has results even if it ends up having no processes
    /// </summary>
    private void RegisterGroup(int group)
    {
        if (biome == null)
            throw new InvalidOperationException("Begin needs to be called first");

        if (group < 0)
            throw new ArgumentException("Group must not be negative", nameof(group));

        if (group >= groupCount)
            groupCount = group + 1;
    }

    private bool IsAvailableInBiome(Compound compound)
    {
        if (compoundAvailableInBiome.TryGetValue(compound, out var available))
            return available;

        available = ProcessSystem.IsInputCompoundAvailableInBiome(compound, biome!);
        compoundAvailableInBiome[compound] = available;
        return available;
    }

    private void UpdateEntrySpeeds(CompoundAmountType amountType)
    {
        int entryCount = entries.Count;
        for (int i = 0; i < entryCount; ++i)
        {
            var entry = entries[i];
            entry.Speed = entry.BaseSpeed *
                ProcessSystem.CalculateEnvironmentalSpeedFactor(entry.Process, biome!, amountType);
            entries[i] = entry;
        }
    }

    private void ResolveOutputsAndDemands()
    {
        entryOutputs.Clear();

        int poolCount = pools.Count;
        for (int i = 0; i < poolCount; ++i)
        {
            var pool = pools[i];
            pool.Demand = 0;
            pool.Production = 0;
            pool.StorageBuffer = 0;

            if (pool.Group == SHARED_POOL_GROUP)
                pool.StorageBuffer = storageBuffers.GetValueOrDefault(pool.Compound);

            pools[i] = pool;
        }

        if (poolCount < 1)
            return;

        int entryCount = entries.Count;
        for (int i = 0; i < entryCount; ++i)
        {
            var entry = entries[i];

            entry.OutputStart = entryOutputs.Count;

            foreach (var output in entry.Process.Outputs)
            {
                var poolGroup = output.Key.CanBeDistributed ? SHARED_POOL_GROUP : entry.Group;

                if (poolIndices.TryGetValue((output.Key.ID, poolGroup), out var poolIndex))
                    entryOutputs.Add(new PoolUse(poolIndex, output.Value));
            }

            entry.OutputCount = entryOutputs.Count - entry.OutputStart;
            entries[i] = entry;

            for (int j = 0; j < entry.InputCount; ++j)
            {
                var input = entryInputs[entry.InputStart + j];

                var pool = pools[input.PoolIndex];
                pool.Demand += input.Amount * entry.Speed;
                pools[input.PoolIndex] = pool;
            }
        }
    }

    private void UpdatePoolSupply()
    {
        int poolCount = pools.Count;
        for (int i = 0; i < poolCount; ++i)
        {
            var pool = pools[i];
            pool.Production = 0;
            pools[i] = pool;
        }

        int entryCount = entries.Count;
        for (int i = 0; i < entryCount; ++i)
        {
            var entry = entries[i];

            if (entry.Limit <= 0 || entry.Speed <= 0)
                continue;

            for (int j = 0; j < entry.OutputCount; ++j)
            {
                var output = entryOutputs[entry.OutputStart + j];

                var pool = pools[output.PoolIndex];
                pool.Production += output.Amount * entry.Speed * entry.Limit;
                pools[output.PoolIndex] = pool;
            }
        }

        for (int i = 0; i < poolCount; ++i)
        {
            var pool = pools[i];
            pool.SupplyFraction = CalculateSupplyFraction(pool.Production, pool.StorageBuffer, pool.Demand);
            pools[i] = pool;
        }
    }

    /// <summary>
    ///   Updates the limits of processes based on the current pool supply
    /// </summary>
    /// <returns>The biggest change in any limit</returns>
    private float UpdateEntryLimits()
    {
        float maxChange = 0;

        int entryCount = entries.Count;
        for (int i = 0; i < entryCount; ++i)
        {
            var entry = entries[i];

            if (entry.InputCount < 1)
                continue;

            // The input with the worst supply limits the process
            float limit = 1;
            var limitingCompound = Compound.Invalid;

            for (int j = 0; j < entry.InputCount; ++j)
            {
                var pool = pools[entryInputs[entry.InputStart + j].PoolIndex];

                if (pool.SupplyFraction < limit)
                {
                    limit = pool.SupplyFraction;
                    limitingCompound = pool.Compound;
                }
            }

            maxChange = MathF.Max(maxChange, MathF.Abs(limit - entry.Limit));

            entry.Limit = limit;
            entry.LimitingCompound = limitingCompound;
            entries[i] = entry;
        }

        return maxChange;
    }

    private void WriteResults(CompoundAmountType amountType, SelfSupplyLimits result)
    {
        result.Reset(amountType, groupCount);

        organismProcessSums.Clear();
        organismGroupSupplySums.Clear();

        int entryCount = entries.Count;
        for (int i = 0; i < entryCount; ++i)
        {
            var entry = entries[i];

            var limit = new SelfSupplyLimits.ProcessLimit(entry.Limit, entry.LimitingCompound);
            result.GetGroupLimits(entry.Group).SetProcessLimit(entry.Process, limit);

            // The organism level limit is a speed weighted average of the groups as the same process may run at a
            // different speed in different cell types if they have different non-shared compounds limiting them
            organismProcessSums.TryGetValue(entry.Process, out var sum);

            sum.WeightedLimit += entry.Limit * entry.Speed;
            sum.Speed += entry.Speed;

            if (sum.Count == 0 || entry.Limit < sum.MinLimit)
            {
                sum.MinLimit = entry.Limit;
                sum.LimitingCompound = entry.LimitingCompound;
            }

            ++sum.Count;

            organismProcessSums[entry.Process] = sum;
        }

        foreach (var entry in organismProcessSums)
        {
            var sum = entry.Value;

            var limit = sum.Speed > 0 ? sum.WeightedLimit / sum.Speed : sum.MinLimit;

            result.SetProcessLimit(entry.Key, new SelfSupplyLimits.ProcessLimit(limit, sum.LimitingCompound));
        }

        int poolCount = pools.Count;
        for (int i = 0; i < poolCount; ++i)
        {
            var pool = pools[i];

            var supply = new SelfSupplyLimits.CompoundSupply(pool.Production, pool.Demand, pool.StorageBuffer,
                pool.Group == SHARED_POOL_GROUP);

            if (pool.Group == SHARED_POOL_GROUP)
            {
                result.SetCompoundSupply(pool.Compound, supply);

                for (int group = 0; group < groupCount; ++group)
                    result.GetGroupLimits(group).SetCompoundSupply(pool.Compound, supply);
            }
            else
            {
                result.GetGroupLimits(pool.Group).SetCompoundSupply(pool.Compound, supply);

                // Sum up the per-group values for the organism level information
                organismGroupSupplySums.TryGetValue(pool.Compound, out var sum);

                organismGroupSupplySums[pool.Compound] = sum with
                {
                    Production = sum.Production + supply.Production,
                    Demand = sum.Demand + supply.Demand,
                    StorageBuffer = sum.StorageBuffer + supply.StorageBuffer,
                };
            }
        }

        foreach (var entry in organismGroupSupplySums)
        {
            result.SetCompoundSupply(entry.Key, entry.Value);
        }
    }

    private readonly record struct PoolUse(int PoolIndex, float Amount);

#pragma warning disable S3898 // private working memory that is never compared
    private struct ProcessEntry
#pragma warning restore S3898
    {
        public BioProcess Process;
        public int Group;

        /// <summary>
        ///   Speed without the effect of environmental inputs
        /// </summary>
        public float BaseSpeed;

        /// <summary>
        ///   Speed with environmental inputs taken into account
        /// </summary>
        public float Speed;

        public float Limit;
        public Compound LimitingCompound;

        public int InputStart;
        public int InputCount;
        public int OutputStart;
        public int OutputCount;
    }

#pragma warning disable S3898 // private working memory that is never compared
    private struct CompoundPool
#pragma warning restore S3898
    {
        public Compound Compound;
        public int Group;
        public float Demand;
        public float Production;
        public float StorageBuffer;
        public float SupplyFraction;
    }

#pragma warning disable S3898 // private working memory that is never compared
    private struct OrganismProcessSum
#pragma warning restore S3898
    {
        public float WeightedLimit;
        public float Speed;
        public float MinLimit;
        public Compound LimitingCompound;
        public int Count;
    }
}
