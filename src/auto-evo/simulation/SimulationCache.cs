// Tradeoff between safety and faster score lookups

#define USE_HASHED_SCORE_KEYS

// Some extra debug stuff that should be disabled in most cases
// #define VERIFY_PROCESS_SPEED_CACHE_RETURNS

// If set, enables checking GetHashCode is likely not causing serious duplicate cache value sharing problems
// This uses a ton of extra memory and time to verify things, so only use when debugging that
// #define CHECK_HASH_CODE_REUSED_INSTANCES

// Turning this off has false positives due to OnEdited being called after first caching, so the visual hash will change
// due to re-centering of the cell layout
#define CHECK_CACHE_STORE_INSTANCES

namespace AutoEvo;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Components;
using Godot;
using Systems;

/// <summary>
///   Caches some information in auto-evo runs to speed them up
/// </summary>
/// <remarks>
///   <para>
///     Some information will get outdated when data that the auto-evo relies on changes. If in the future
///     caching is moved to a higher level in the auto-evo, that needs to be considered.
///   </para>
/// </remarks>
/// <remarks>
///   <para>
///     TODO: would be better to reuse instances of this class after clearing them for next use (there's now a Clear
///     method for this future use case). See: https://github.com/Revolutionary-Games/Thrive/issues/6664
///   </para>
/// </remarks>
public class SimulationCache
{
    private readonly CompoundDefinition oxytoxy = SimulationParameters.GetCompound(Compound.Oxytoxy);
    private readonly CompoundDefinition mucilage = SimulationParameters.GetCompound(Compound.Mucilage);

    private readonly WorldGenerationSettings worldSettings;

#if USE_HASHED_SCORE_KEYS
    private readonly Dictionary<ulong, float> cachedPressureScores = new();

    private readonly Dictionary<ulong, EnergyBalanceInfoSimple> cachedSimpleEnergyBalances = [];
#else
    private readonly Dictionary<(int, SelectionPressure, Patch), float> cachedPressureScores = new();

    private readonly Dictionary<(int, IBiomeConditions), EnergyBalanceInfoSimple>
        cachedSimpleEnergyBalances = [];
#endif

    private readonly Dictionary<int, float> cachedBaseSpeeds = new();
    private readonly Dictionary<int, float> cachedBaseHexSizes = new();

    private readonly Dictionary<(int, int, IBiomeConditions), float> predationScores = new();

    private readonly Dictionary<ulong, ProcessSpeedInformation> cachedProcessSpeeds = new();

    private readonly Dictionary<int, PredationToolsRawScores>
        cachedPredationToolsRawScores = new();

    private readonly Dictionary<int, List<TweakedProcess>> cachedProcessLists = new();

    private readonly Dictionary<(int, BiomeConditions), bool> cachedUsesVaryingCompounds = new();

    /// <summary>
    ///   Self-supply limits of species. Null values mean that the species doesn't need to supply itself with
    ///   anything.
    /// </summary>
    private readonly Dictionary<(int, BiomeConditions), SelfSupplyLimits?> cachedSupplyLimits = new();

    private readonly SelfSupplySolver supplySolver = new();

    private readonly Dictionary<OrganelleDefinition, int> workMemory1 = new();

#if CHECK_HASH_CODE_REUSED_INSTANCES
    /// <summary>
    ///   Used to check if GetHashCode returns the same value that the species is likely the same. If not, then this can
    ///   eventually catch duplicate hash problems.
    /// </summary>
#if CHECK_CACHE_STORE_INSTANCES
    private readonly Dictionary<int, MicrobeSpecies> microbeHashCheckValues = new();
#else
    private readonly Dictionary<int, ulong> microbeHashCheckValues = new();
#endif
#endif

    private IReadOnlyDictionary<Species, Species>? speciesReplacements;

    public SimulationCache(WorldGenerationSettings worldSettings)
    {
        this.worldSettings = worldSettings;
    }

    internal WorldGenerationSettings WorldSettings => worldSettings;

    /// <summary>
    ///   Applies simulation replacements to indirect species reads as well as the species being scored.
    ///   Changing the replacement context invalidates cached fitness values.
    /// </summary>
    public void SetSpeciesReplacements(IReadOnlyDictionary<Species, Species> replacements)
    {
        if (ReferenceEquals(speciesReplacements, replacements))
            return;

        Clear();
        speciesReplacements = replacements;
    }

    public Species ResolveSpecies(Species species)
    {
        // This line is a bit hard to read, but seems faster than (most) alternatives
        return speciesReplacements != null && speciesReplacements.TryGetValue(species, out var replacement) ?
            replacement :
            species;

        // TODO: test if collection marshal is faster
        /*var value = CollectionsMarshal.GetValueRefOrNullRef<Species, Species>(replacements, species);
        if (Unsafe.IsNullRef(ref value))
            return species;*/
    }

    /// <summary>
    ///   Reads the original patch population for a replacement without modifying the patch's species collection.
    /// </summary>
    public long GetSpeciesPopulation(Patch patch, Species species)
    {
        if (speciesReplacements != null)
        {
            foreach (var entry in speciesReplacements)
            {
                if (ReferenceEquals(entry.Value, species))
                    return patch.SpeciesInPatch.GetValueOrDefault(entry.Key);
            }
        }

        return patch.SpeciesInPatch.GetValueOrDefault(species);
    }

    public float GetPressureScore(SelectionPressure pressure, Patch patch, Species species)
    {
        species = ResolveSpecies(species);

#if USE_HASHED_SCORE_KEYS

        // TODO: even better would be if pressure scores had unique IDs and we could use the species ID +
        // some modification marker as the hash input here
        var key = (ulong)(uint)pressure.GetHashCode() << 32 | (uint)GetSpeciesCacheKey(species);

        // Use a big prime to shuffle the hash to hopefully avoid collisions
        key *= 11265003396083139817;

        key += (ulong)patch.ID;

        key *= 13900709095051265681;
#else
        var key = (GetSpeciesCacheKey(species), pressure, patch);
#endif

        ref var score = ref CollectionsMarshal.GetValueRefOrNullRef(cachedPressureScores, key);
        if (!Unsafe.IsNullRef(ref score))
        {
            return score;
        }

        var cached = pressure.Score(species, patch, this);

        cachedPressureScores.Add(key, cached);
        return cached;
    }

    /// <summary>
    ///   Calculates the full energy balance for the given species in the given biome conditions.
    ///   Only accepts Microbe and Multicellular Species
    /// </summary>
    public EnergyBalanceInfoSimple GetEnergyBalanceForSpecies(Species species,
        BiomeConditions biomeConditions)
    {
        // TODO: this gets called an absolute ton with the new auto-evo so a more efficient caching method (to allow
        // different species but with same organelles to be able to use the same cache value) would be nice here

#if USE_HASHED_SCORE_KEYS
        var key = (ulong)(uint)biomeConditions.GetHashCode() << 32 | (uint)GetSpeciesCacheKey(species);
#else
        var key = (GetSpeciesCacheKey(species), biomeConditions);
#endif
        ref var balance = ref CollectionsMarshal.GetValueRefOrNullRef(cachedSimpleEnergyBalances, key);
        if (!Unsafe.IsNullRef(ref balance))
        {
            return balance;
        }

        var cached = new EnergyBalanceInfoSimple();

        var environmentalTolerances = GetEnvironmentalTolerances(species, biomeConditions);
        if (species is MicrobeSpecies microbeSpecies)
        {
            var maximumMovementDirection =
                MicrobeInternalCalculations.MaximumSpeedDirection(microbeSpecies.Organelles);
            var totalSpecializationBonus = microbeSpecies.CellTypeSpecializationBonus;

            // Auto-evo uses the average values of compound during the course of a simulated day
            ProcessSystem.ComputeEnergyBalanceSimple(microbeSpecies.Organelles, biomeConditions,
                environmentalTolerances, totalSpecializationBonus, microbeSpecies.MembraneType,
                maximumMovementDirection, true, species.PlayerSpecies, worldSettings,
                CompoundAmountType.Average, GetSelfSupplyLimits(species, biomeConditions), this, cached);
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            // Currently, ComputeEnergyBalanceSimple is not set up to safely add onto existing energy balances,
            // so we need to add up from a temporary balance per cell.
            var cellBalance = new EnergyBalanceInfoSimple();

            var sizePenalty = multicellularSpecies.CalculateSizePenaltyMultiplier();

            var supplyLimits = GetSelfSupplyLimits(species, biomeConditions);

            var cellTypes = multicellularSpecies.CellTypes;
            for (var i = 0; i < cellTypes.Count; ++i)
            {
                var cellType = cellTypes[i];

                // Shared compounds are made by the whole organism, so the limits come from the organism-wide solve.
                // Cell types not in the body plan (spores and gametes) may not have a group, but they also have no
                // cells to calculate below.
                var cellTypeSupplyLimits = supplyLimits != null && i < supplyLimits.GroupCount ?
                    supplyLimits.GetGroupLimits(i) :
                    null;

                // Perhaps this should instead take a MaximumSpeedDirection of the organism as a whole?
                var maximumMovementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(cellType.Organelles);

                var cellTypeSpecializationBonus = cellType.CellTypeSpecializationBonus;

                foreach (var hex in multicellularSpecies.EditorCells)
                {
                    if (hex.Data == null)
                        throw new ArgumentException("editor cell does not have celltemplate set");

                    var cell = hex.Data;

                    if (!ReferenceEquals(cell.CellType, cellType))
                        continue;

                    cellBalance.Clear();

                    var totalSpecializationBonus =
                        CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell,
                            cellTypeSpecializationBonus, multicellularSpecies.EditorCells, sizePenalty);

                    // Auto-evo uses the average values of compound during the course of a simulated day
                    ProcessSystem.ComputeEnergyBalanceSimple(cellType.Organelles, biomeConditions,
                        environmentalTolerances, totalSpecializationBonus, cellType.MembraneType,
                        maximumMovementDirection, true, species.PlayerSpecies, worldSettings,
                        CompoundAmountType.Average, cellTypeSupplyLimits, this, cellBalance);

                    cached.Add(cellBalance);
                }
            }
        }
        else
        {
            throw new ArgumentException("Incompatible species type given");
        }

        cachedSimpleEnergyBalances.Add(key, cached);
        return cached;
    }

    public EnergyBalanceInfoSimple GetEnergyBalanceForCellType(IReadOnlyCellTypeDefinition celltype,
        MulticellularSpecies species, BiomeConditions biomeConditions)
    {
        var maximumMovementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(celltype.Organelles);

        // TODO: check if caching instances of these objects would be better than always recreating
        var cached = new EnergyBalanceInfoSimple();

        // Adjacency is ignored as this is per type, but the organism size penalty applies to all cells (except the
        // reproductive types) so that is included
        var totalSpecializationBonus = celltype.CellTypeSpecializationBonus;
        if (!species.IsReproductiveCellType(celltype))
            totalSpecializationBonus *= species.CalculateSizePenaltyMultiplier();

        SelfSupplyLimits? cellTypeSupplyLimits;
        var cellTypeIndex = GetPlacedCellTypeIndex(species, celltype);

        if (cellTypeIndex >= 0)
        {
            // Shared compounds are made by the whole organism, so the limits come from the organism-wide solve
            cellTypeSupplyLimits = GetSelfSupplyLimits(species, biomeConditions)?.GetGroupLimits(cellTypeIndex);
        }
        else
        {
            // Cell types not in the body plan (spores and gametes) live on their own, so they can only use what they
            // make themselves
            supplySolver.Begin(biomeConditions);
            supplySolver.AddOrganelles(celltype.Organelles,
                GetEnvironmentalTolerances(species, biomeConditions).ProcessSpeedModifier * totalSpecializationBonus,
                0);

            var result = new SelfSupplyLimits();
            supplySolver.Solve(CompoundAmountType.Average, result);
            cellTypeSupplyLimits = result.HasSelfSuppliedCompounds ? result : null;
        }

        // Auto-evo uses the average values of compound during the course of a simulated day
        ProcessSystem.ComputeEnergyBalanceSimple(celltype.Organelles, biomeConditions,
            GetEnvironmentalTolerances(species, biomeConditions), totalSpecializationBonus, celltype.MembraneType,
            maximumMovementDirection, true, species.PlayerSpecies, worldSettings, CompoundAmountType.Average,
            cellTypeSupplyLimits, this, cached);

        return cached;
    }

    // TODO: Both of these seem like something that could easily be stored on the species with OnEdited
    // And also *not* caching them at all is much slower (so if not cached in species, they must be cached here)
    public float GetSpeedForSpecies(Species species)
    {
#if CHECK_HASH_CODE_REUSED_INSTANCES
        CheckSpecies(species);
#endif

        var key = GetSpeciesCacheKey(species);

        ref var speed = ref CollectionsMarshal.GetValueRefOrNullRef(cachedBaseSpeeds, key);
        if (!Unsafe.IsNullRef(ref speed))
        {
            return speed;
        }

        float cached;
        if (species is MicrobeSpecies microbeSpecies)
        {
            cached = MicrobeInternalCalculations.CalculateSpeed(microbeSpecies, true);
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            cached = CellBodyPlanInternalCalculations.CalculateSpeed(multicellularSpecies.ModifiableEditorCells,
                true, multicellularSpecies.CellTypes.Count);
        }
        else
        {
            throw new ArgumentException("Incompatible species type given");
        }

        cachedBaseSpeeds.Add(key, cached);
        return cached;
    }

    public float GetBaseHexSizeForSpecies(Species species)
    {
#if CHECK_HASH_CODE_REUSED_INSTANCES
        CheckSpecies(species);
#endif

        var key = GetSpeciesCacheKey(species);

        ref var size = ref CollectionsMarshal.GetValueRefOrNullRef(cachedBaseHexSizes, key);
        if (!Unsafe.IsNullRef(ref size))
        {
            return size;
        }

        float cached;
        if (species is MicrobeSpecies microbeSpecies)
        {
            cached = microbeSpecies.BaseHexSize;
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            cached = multicellularSpecies.BaseHexSize;
        }
        else
        {
            throw new ArgumentException("Incompatible species type given");
        }

        cachedBaseHexSizes.Add(key, cached);
        return cached;
    }

    public float GetBaseHexSizeForCellType(IReadOnlyCellTypeDefinition cellType)
    {
        // Not yet profiled to decide whether this should be cached or not

        return cellType.BaseHexSize;
    }

    public float GetRotationSpeedForSpecies(Species species)
    {
        // TODO: this might be useful to cache though this is just used from a single place (though targeted
        // prey species by multiple predators might benefit ever so slightly, but it seems kind of unlikely).
        // A more useful thing would be to cache this directly in the species when calculating other movement cached
        // properties.
        if (species is MicrobeSpecies microbeSpecies)
        {
            var organelles = microbeSpecies.Organelles;

            // For MicrobeSpecies, Cell Type Specialization = Total Specialization Bonus
            var totalSpecializationBonus = microbeSpecies.CellTypeSpecializationBonus;

            return MicrobeInternalCalculations.CalculateRotationSpeed(organelles.Organelles, totalSpecializationBonus);
        }

        if (species is MulticellularSpecies multicellularSpecies)
        {
            return CellBodyPlanInternalCalculations.CalculateRotationSpeed(multicellularSpecies.ModifiableEditorCells);
        }

        throw new ArgumentException("Incompatible species type given");
    }

    public float GetCompoundConversionScoreForSpecies(CompoundDefinition fromCompound, CompoundDefinition toCompound,
        Species species)
    {
        // This method was faster (for MicrobeSpecies) when not using caching (not tested for MulticellularSpecies)
        // With cache: 3 925 ms for 1,470 million calls
        // Without caching: 2 284 ms for 1,291 million calls

        var compoundIn = 0.0f;
        var compoundOut = 0.0f;
        var activeProcessList = GetActiveProcessList(species);

        // For maximum efficiency, as this is called an absolute ton, the following approach is used
        foreach (var process in activeProcessList)
        {
            if (process.Process.Inputs.TryGetValue(fromCompound, out var inputAmount))
            {
                if (process.Process.Outputs.TryGetValue(toCompound, out var outputAmount))
                {
                    // We don't multiply by speed here as it is about pure efficiency
                    compoundIn += inputAmount;
                    compoundOut += outputAmount;
                }
            }
        }

        float cached;
        if (compoundIn <= 0)
        {
            cached = 0;
        }
        else
        {
            cached = compoundOut / compoundIn;
        }

        return cached;
    }

    public float GetCompoundGeneratedFrom(CompoundDefinition fromCompound, CompoundDefinition toCompound,
        Species species, BiomeConditions biomeConditions)
    {
        // This method was faster for microbe species when not using caching
        // With cache: 2 408 ms for 776 344 calls
        // Without caching: 1 257 ms for 680 411 calls

        var cached = 0.0f;

        var activeProcessList = GetActiveProcessList(species);

        var tolerances = GetEnvironmentalTolerances(species, biomeConditions);
        var supplyLimits = GetSelfSupplyLimits(species, biomeConditions);

        foreach (var process in activeProcessList)
        {
            if (process.Process.Inputs.ContainsKey(fromCompound))
            {
                if (process.Process.Outputs.TryGetValue(toCompound, out var outputAmount))
                {
                    var processSpeed =
                        GetProcessMaximumSpeed(process, tolerances.ProcessSpeedModifier, biomeConditions,
                            supplyLimits).CurrentSpeed;

                    cached += outputAmount * processSpeed;
                }
            }
        }

        return cached;
    }

    /// <summary>
    ///   Calculates a maximum speed for a process that can happen given the environmental. Environmental compounds
    ///   are always used at the average amount in auto-evo.
    /// </summary>
    /// <param name="process">The process to calculate the speed for</param>
    /// <param name="speedModifier">
    ///   Process speed modifier from <see cref="ResolvedMicrobeTolerances.ProcessSpeedModifier"/>
    /// </param>
    /// <param name="biomeConditions">The biome conditions to use</param>
    /// <param name="supplyLimits">
    ///   Limits for processes using compounds the species makes itself (from <see cref="GetSelfSupplyLimits"/>).
    ///   If null, all process inputs need to be present in the biome.
    /// </param>
    /// <returns>The speed information for the process</returns>
    /// <remarks>
    ///   <para>
    ///     This is important to cache as it is called very many times, but the speed modifier slightly reduces
    ///     the cache usefulness.
    ///   </para>
    /// </remarks>
    public ProcessSpeedInformation GetProcessMaximumSpeed(TweakedProcess process, float speedModifier,
        IBiomeConditions biomeConditions, SelfSupplyLimits? supplyLimits)
    {
        bool requireInputs = true;

        // Process speed is linear in relation to the speed modifier, so a supply limit can be applied through it.
        // This then replaces the check for the process inputs being in the biome.
        if (supplyLimits != null && supplyLimits.TryGetProcessLimit(process.Process, out var limit))
        {
            speedModifier *= limit.Limit;
            requireInputs = false;
        }

        // For caching resolve some data already to have better cache hits
        var effectiveMultiplier = process.Rate * speedModifier;

        // 16 low bits of the key (as process amounts are limited, we save bits on them)
        ulong key = process.Process.ProcessId;

        // The highest bit of the process ID is used to separate the results not requiring inputs being present.
        // There are nowhere near enough processes for the bit to be used by the process ID.
        if (!requireInputs)
            key |= 1UL << 15;

        // These slightly overlap, but hopefully this doesn't lead to collisions (the most significant effect would be
        // just a process or two running at the wrong speed)
        // The overlap is 16 bits of the upper end of the float
        key |= (ulong)(uint)BitConverter.SingleToInt32Bits(effectiveMultiplier) << 16;
        key ^= (ulong)(uint)biomeConditions.GetHashCode() << 32;

        // Shuffle key bits with a prime number (we could do a double shuffle above, but processes are needed so much
        // that we do not want the extra work)
        key *= 9853659385249210933;

        ref var speed = ref CollectionsMarshal.GetValueRefOrNullRef(cachedProcessSpeeds, key);
        if (!Unsafe.IsNullRef(ref speed))
        {
#if VERIFY_PROCESS_SPEED_CACHE_RETURNS
            if (speed.Process != process.Process)
                throw new Exception("Cached process speed does not match requested process");
#endif

            return speed;
        }

        // TODO: cache process speed information objects?
        var cached = ProcessSystem.CalculateProcessMaximumSpeed(process, speedModifier, biomeConditions,
            CompoundAmountType.Average, requireInputs);

        cachedProcessSpeeds.Add(key, cached);
        return cached;
    }

    /// <summary>
    ///   Gets the limits for processes of a species that use compounds the species makes itself (as the compounds
    ///   are not present in the biome). Calculated with average compound amounts.
    /// </summary>
    /// <returns>
    ///   The limits or null if the species doesn't need to supply itself with anything (in which case all processes
    ///   can run with just the biome compounds). For multicellular species the groups are the indexes in
    ///   <see cref="MulticellularSpecies.CellTypes"/>.
    /// </returns>
    public SelfSupplyLimits? GetSelfSupplyLimits(Species species, BiomeConditions biomeConditions)
    {
        var key = (GetSpeciesCacheKey(species), biomeConditions);

        if (cachedSupplyLimits.TryGetValue(key, out var cached))
            return cached;

        var speedModifier = GetEnvironmentalTolerances(species, biomeConditions).ProcessSpeedModifier;

        supplySolver.Begin(biomeConditions);

        if (species is MicrobeSpecies)
        {
            // Specialization is already applied to the cached process list
            supplySolver.AddProcesses(GetActiveProcessList(species), speedModifier, 0);
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            var cells = multicellularSpecies.EditorCells;
            var cellTypes = multicellularSpecies.CellTypes;
            var sizePenalty = multicellularSpecies.CalculateSizePenaltyMultiplier();

            // This allocates an enumerator, but that's hard to avoid here.
            foreach (var hex in cells)
            {
                var cell = hex.Data ?? throw new ArgumentException("editor cell does not have cell template set");

                int group = -1;
                for (int i = 0; i < cellTypes.Count; ++i)
                {
                    if (ReferenceEquals(cellTypes[i], cell.CellType))
                    {
                        group = i;
                        break;
                    }
                }

                if (group < 0)
                    throw new ArgumentException($"editor cell has a cell type not in the {nameof(species)}");

                var specialization = CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell,
                    cell.CellType.CellTypeSpecializationBonus, cells, sizePenalty);

                supplySolver.AddOrganelles(cell.CellType.Organelles, speedModifier * specialization, group);
            }
        }
        else
        {
            throw new ArgumentException("Incompatible species type given");
        }

        var result = new SelfSupplyLimits();
        supplySolver.Solve(CompoundAmountType.Average, result);

        // When nothing needs to be self-supplied, the limits would just be the same as checking the biome, so null
        // is returned to skip the extra work
        cached = result.HasSelfSuppliedCompounds ? result : null;

        cachedSupplyLimits.Add(key, cached);
        return cached;
    }

    public float GetPredationScore(Species predatorSpecies, Species preySpecies, BiomeConditions biomeConditions)
    {
        predatorSpecies = ResolveSpecies(predatorSpecies);
        preySpecies = ResolveSpecies(preySpecies);

        if (predatorSpecies is not MicrobeSpecies and not MulticellularSpecies ||
            preySpecies is not MicrobeSpecies and not MulticellularSpecies)
        {
            throw new ArgumentException("Wrong type of Species passed to Microbe/Multicellular Species miche tree");
        }

        // No cannibalism
        if (predatorSpecies == preySpecies)
            return 0.0f;

#if CHECK_HASH_CODE_REUSED_INSTANCES
        CheckSpecies(predatorSpecies);
        CheckSpecies(preySpecies);
#endif

        var key = (MicrobeSpecies: GetSpeciesCacheKey(predatorSpecies), GetSpeciesCacheKey(preySpecies),
            biomeConditions);

        ref var score = ref CollectionsMarshal.GetValueRefOrNullRef(predationScores, key);
        if (!Unsafe.IsNullRef(ref score))
            return score;

        var calculatedScore = CalculatePredationScore(predatorSpecies, preySpecies, biomeConditions);
        predationScores.Add(key, calculatedScore);
        return calculatedScore;
    }

    public bool GetUsesVaryingCompoundsForSpecies(Species species, BiomeConditions biomeConditions)
    {
#if CHECK_HASH_CODE_REUSED_INSTANCES
        CheckSpecies(species);
#endif

        // Disabling this cache makes this ever so slightly slower
        var key = (GetSpeciesCacheKey(species), biomeConditions);

        ref var usesVarying = ref CollectionsMarshal.GetValueRefOrNullRef(cachedUsesVaryingCompounds, key);
        if (!Unsafe.IsNullRef(ref usesVarying))
        {
            return usesVarying;
        }

        var cached = false;
        if (species is MicrobeSpecies microbeSpecies)
        {
            cached = MicrobeInternalCalculations.UsesDayVaryingCompounds(microbeSpecies.Organelles, biomeConditions,
                null);
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            foreach (var hex in multicellularSpecies.EditorCells)
            {
                var cell = hex.Data;
                if (cell != null)
                {
                    if (cached)
                        break;

                    cached = MicrobeInternalCalculations.UsesDayVaryingCompounds(cell.Organelles,
                        biomeConditions, null);
                }
            }
        }
        else
        {
            throw new ArgumentException("Incompatible species type given");
        }

        cachedUsesVaryingCompounds.Add(key, cached);
        return cached;
    }

    public float GetChemoreceptorCloudScore(Species species, CompoundDefinition compound,
        BiomeConditions biomeConditions)
    {
        // This method was for microbe species faster when not using caching
        // Measurement for microbe species only:
        // With cache: 2 192 ms for 1,245 million calls
        // Without caching: 762 ms for 1,096 million calls

        var cached = 0.0f;

        // Need to have chemoreceptor to be able to "smell" clouds
        var hasChemoreceptor = false;
        if (species is MicrobeSpecies microbeSpecies)
        {
            var organelles = microbeSpecies.Organelles.Organelles;
            for (var i = 0; i < organelles.Count; ++i)
            {
                var organelle = organelles[i];

                var organelleTargetCompound = organelle.GetActiveTargetCompound();
                if (organelleTargetCompound == Compound.Invalid)
                    continue;

                if (organelleTargetCompound == compound.ID)
                    hasChemoreceptor = true;
            }
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            foreach (var hex in multicellularSpecies.EditorCells)
            {
                if (hasChemoreceptor)
                    break;

                var cell = hex.Data;
                if (cell != null)
                {
                    foreach (var organelle in cell.CellType.Organelles)
                    {
                        var organelleTargetCompound = organelle.GetActiveTargetCompound();
                        if (organelleTargetCompound == Compound.Invalid)
                            continue;

                        if (organelleTargetCompound == compound.ID)
                        {
                            hasChemoreceptor = true;
                            break;
                        }
                    }
                }
            }
        }
        else
        {
            throw new ArgumentException("Incompatible species type given");
        }

        if (hasChemoreceptor)
        {
            if (biomeConditions.AverageCompounds.TryGetValue(compound.ID, out var compoundData) &&
                compoundData.Density > 0)
            {
                cached = Constants.AUTO_EVO_CHEMORECEPTOR_BASE_SCORE
                    + Constants.AUTO_EVO_CHEMORECEPTOR_VARIABLE_CLOUD_SCORE
                    / (compoundData.Density * compoundData.Amount);
            }
        }

        return cached;
    }

    public float GetChemoreceptorChunkScore(Species species, ChunkConfiguration chunk,
        CompoundDefinition compound)
    {
        // This method is faster when not using caching
        // With cache: 3 977 ms for 2,005 million calls
        // Without caching: 916 ms for 1,285 million calls

        var cached = 0.0f;

        // If the chunk doesn't spawn, it doesn't give any of its compound
        if (chunk.Density <= 0)
            return cached;

        // Need to have chemoreceptor to be able to "smell" chunks
        var hasChemoreceptor = false;
        if (species is MicrobeSpecies microbeSpecies)
        {
            var organelles = microbeSpecies.Organelles.Organelles;
            for (var i = 0; i < organelles.Count; ++i)
            {
                var organelle = organelles[i];

                var organelleTargetCompound = organelle.GetActiveTargetCompound();
                if (organelleTargetCompound == Compound.Invalid)
                    continue;

                if (organelleTargetCompound == compound.ID)
                    hasChemoreceptor = true;
            }
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            foreach (var hex in multicellularSpecies.EditorCells)
            {
                if (hasChemoreceptor)
                    break;

                var cell = hex.Data;
                if (cell != null)
                {
                    foreach (var organelle in cell.CellType.Organelles)
                    {
                        var organelleTargetCompound = organelle.GetActiveTargetCompound();
                        if (organelleTargetCompound == Compound.Invalid)
                            continue;

                        if (organelleTargetCompound == compound.ID)
                        {
                            hasChemoreceptor = true;
                            break;
                        }
                    }
                }
            }
        }
        else
        {
            throw new ArgumentException("Incompatible species type given");
        }

        // If the chunk doesn't spawn, it doesn't give any of its compound
        if (hasChemoreceptor && chunk.Density > 0)
        {
            // We use null suppression here
            // as this method is only meant to be called on chunks that are known to contain the given compound
            if (!chunk.Compounds!.TryGetValue(compound.ID, out var compoundAmount))
                throw new ArgumentException("Chunk does not contain compound");

            cached = Constants.AUTO_EVO_CHEMORECEPTOR_BASE_SCORE
                + Constants.AUTO_EVO_CHEMORECEPTOR_VARIABLE_CHUNK_SCORE
                / (chunk.Density * MathF.Pow(compoundAmount.Amount, Constants.AUTO_EVO_CHUNK_AMOUNT_NERF));
        }

        return cached;
    }

    public bool MatchesSettings(WorldGenerationSettings checkAgainst)
    {
        return worldSettings.Equals(checkAgainst);
    }

    /// <summary>
    ///   Clears all data in this cache. Can be used to re-use a cache object *but should not be called* while anything
    ///   might still be using this cache currently!
    /// </summary>
    public void Clear()
    {
        cachedPressureScores.Clear();
        cachedSimpleEnergyBalances.Clear();
        cachedBaseSpeeds.Clear();
        cachedBaseHexSizes.Clear();
        predationScores.Clear();
        cachedProcessSpeeds.Clear();
        cachedPredationToolsRawScores.Clear();
        cachedUsesVaryingCompounds.Clear();
        cachedProcessLists.Clear();
        cachedSupplyLimits.Clear();
    }

    /// <summary>
    ///   Gets aggregate process capacities including cell specialisation. Callers should only apply
    ///   environmental tolerance and process conditions to these rates.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     The returned list belongs to this cache and must only be read, not reused for process aggregation or
    ///     rebuilding. Internal aggregation marks are left as-is because readers do not use them and invalidating
    ///     the cache discards the list.
    ///   </para>
    /// </remarks>
    public List<TweakedProcess> GetActiveProcessList(Species species)
    {
#if CHECK_HASH_CODE_REUSED_INSTANCES
        CheckSpecies(species);
#endif

        var key = GetSpeciesCacheKey(species);
        if (cachedProcessLists.TryGetValue(key, out var cached))
        {
            return cached;
        }

        // TODO: a buffer of process lists (to make small list allocations rarer) (as cached is null here if not found)
        if (species is MicrobeSpecies microbeSpecies)
        {
            ProcessSystem.ComputeActiveProcessList(microbeSpecies.Organelles, ref cached);
            ApplySpecializationToProcessRates(cached, microbeSpecies.CellTypeSpecializationBonus);
        }
        else if (species is MulticellularSpecies multicellularSpecies)
        {
            cached = new List<TweakedProcess>();
            List<TweakedProcess>? cellProcesses = null;
            var cellOrganelles = new List<IReadOnlyOrganelleTemplate>();
            var cells = multicellularSpecies.EditorCells;
            var sizePenalty = multicellularSpecies.CalculateSizePenaltyMultiplier();

            foreach (var hex in cells)
            {
                var cell = hex.Data ?? throw new ArgumentException("editor cell does not have cell template set");
                cellProcesses?.Clear();
                cellOrganelles.Clear();
                cellOrganelles.AddRange(cell.CellType.Organelles);
                ProcessSystem.ComputeActiveProcessList(cellOrganelles, ref cellProcesses);
                var specialization =
                    CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell,
                        cell.CellType.CellTypeSpecializationBonus, cells, sizePenalty);
                ApplySpecializationToProcessRates(cellProcesses, specialization);
                ProcessSystem.MergeProcessLists(cached, cellProcesses);
            }
        }
        else
        {
            throw new ArgumentException("Incompatible species type given");
        }

        cachedProcessLists.Add(key, cached);
        return cached;
    }

    public float GetEnzymesScore(MulticellularSpecies multicellularSpecies, string dissolverEnzyme, float preyHexSize,
        float enzymesScore)
    {
        var sizePenalty = multicellularSpecies.CalculateSizePenaltyMultiplier();

        // Needs to be modifiable type for now to be able to use the enzyme get function.
        // TODO: refactor this in the future to work with readonly data
        var cellTypes = multicellularSpecies.ModifiableCellTypes;
        for (var i = 0; i < cellTypes.Count; ++i)
        {
            var cellType = cellTypes[i];
            if (!cellType.MembraneType.CanEngulf)
                continue;

            var cellTypeHexSize = GetBaseHexSizeForCellType(cellType);
            if (cellTypeHexSize < preyHexSize * Constants.ENGULF_SIZE_RATIO_REQ)
                continue;

            var cellTypeSpecializationBonus = cellType.CellTypeSpecializationBonus;
            var cells = multicellularSpecies.EditorCells;

            foreach (var hex in cells)
            {
                var cell = hex.Data;
                if (cell != null && ReferenceEquals(cell.CellType, cellType))
                {
                    var cellEnzymesScore = GetEnzymesScore(cellType, dissolverEnzyme,
                        CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell,
                            cellTypeSpecializationBonus, cells, sizePenalty));
                    if (cellEnzymesScore > enzymesScore)
                        enzymesScore = cellEnzymesScore;
                }
            }
        }

        return enzymesScore;
    }

    public ResolvedMicrobeTolerances GetEnvironmentalTolerances(Species species,
        BiomeConditions biomeConditions)
    {
        // This method is faster when not using caching
        // With cache: 1 692 ms for 1,882 million calls
        // Without caching: 132 ms for 2,095 million calls
        // Not yet known whether this is faster with or without caching for MulticellularSpecies

        if (species is MicrobeSpecies microbeSpecies)
        {
            var tolerances =
                MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(microbeSpecies, biomeConditions);

            return MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);
        }

        if (species is MulticellularSpecies multicellularSpecies)
        {
            var tolerances =
                MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(multicellularSpecies, biomeConditions);

            return MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);
        }

        throw new ArgumentException("Incompatible species type given");
    }

    public PredationToolsRawScores GetPredationToolsRawScores(MicrobeSpecies microbeSpecies)
    {
        // Seems like this takes twice the amount of time from the predation score calculation if this is not cached,
        // so this should definitely use caching.
        var key = GetSpeciesCacheKey(microbeSpecies);
        ref var score = ref CollectionsMarshal.GetValueRefOrNullRef(cachedPredationToolsRawScores, key);
        if (!Unsafe.IsNullRef(ref score))
        {
            return score;
        }

        var predationToolsRawScores = CalculateMicrobePredationToolsRawScores(microbeSpecies);

        cachedPredationToolsRawScores.Add(key, predationToolsRawScores);
        return predationToolsRawScores;
    }

    public PredationToolsRawScores GetPredationToolsRawScores(MulticellularSpecies multicellularSpecies)
    {
        // Seems like this takes twice the amount of time from the predation score calculation if this is not cached,
        // so this should definitely use caching.
        var key = GetSpeciesCacheKey(multicellularSpecies);
        ref var score = ref CollectionsMarshal.GetValueRefOrNullRef(cachedPredationToolsRawScores, key);
        if (!Unsafe.IsNullRef(ref score))
        {
            return score;
        }

        var predationToolsRawScores =
            CalculateMulticellularPredationToolsRawScores(multicellularSpecies);

        cachedPredationToolsRawScores.Add(key, predationToolsRawScores);
        return predationToolsRawScores;
    }

    /// <summary>
    ///   Gets the index of a cell type in <see cref="MulticellularSpecies.CellTypes"/> if there are cells of that type
    ///   in the body plan
    /// </summary>
    /// <returns>The index or -1 if the type is not in the body plan</returns>
    private static int GetPlacedCellTypeIndex(MulticellularSpecies species, IReadOnlyCellTypeDefinition cellType)
    {
        bool placed = false;
        foreach (var hex in species.EditorCells)
        {
            if (ReferenceEquals(hex.Data?.CellType, cellType))
            {
                placed = true;
                break;
            }
        }

        if (!placed)
            return -1;

        var cellTypes = species.CellTypes;
        for (int i = 0; i < cellTypes.Count; ++i)
        {
            if (ReferenceEquals(cellTypes[i], cellType))
                return i;
        }

        return -1;
    }

    /// <summary>
    ///   Scales copies of the aggregated rates, leaving shared organelle definitions unchanged.
    /// </summary>
    private static void ApplySpecializationToProcessRates(List<TweakedProcess> processes, float specialization)
    {
        for (int i = 0; i < processes.Count; ++i)
        {
            var process = processes[i];
            process.Rate *= specialization;
            processes[i] = process;
        }
    }

    private static ToxinToolScores CalculateToxinToolScores(float averageToxicity, float scorePerToxinType,
        in ToxinProcessAccumulator toxinAccumulator)
    {
        var oxytoxyScore = 0.0f;
        var cytotoxinScore = 0.0f;
        var macrolideScore = 0.0f;
        var channelInhibitorScore = 0.0f;
        var oxygenMetabolismInhibitorScore = 0.0f;

        if (toxinAccumulator.HasType(ToxinType.Oxytoxy))
        {
            oxytoxyScore = scorePerToxinType * (Constants.OXYTOXY_DAMAGE / Constants.CYTOTOXIN_DAMAGE) *
                MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(averageToxicity, ToxinType.Oxytoxy);
        }

        if (toxinAccumulator.HasType(ToxinType.Cytotoxin))
        {
            cytotoxinScore = scorePerToxinType *
                MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(averageToxicity, ToxinType.Cytotoxin);
        }

        if (toxinAccumulator.HasType(ToxinType.Macrolide))
            macrolideScore = scorePerToxinType;
        if (toxinAccumulator.HasType(ToxinType.ChannelInhibitor))
            channelInhibitorScore = scorePerToxinType;
        if (toxinAccumulator.HasType(ToxinType.OxygenMetabolismInhibitor))
        {
            oxygenMetabolismInhibitorScore = scorePerToxinType *
                (Constants.OXYGEN_INHIBITOR_DAMAGE / Constants.CYTOTOXIN_DAMAGE) *
                MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(averageToxicity,
                    ToxinType.OxygenMetabolismInhibitor);
        }

        return new ToxinToolScores(oxytoxyScore, cytotoxinScore, macrolideScore, channelInhibitorScore,
            oxygenMetabolismInhibitorScore);
    }

    private static PredationToolsRawScores CreatePredationToolsRawScores(in PilusToolScores pilusScores,
        float averageToxicity, in ToxinToolScores toxins, float slimeJetScore, float mucocystsScore,
        float pullingCiliaModifier)
    {
        // Give upgrades a bonus because auto-evo rarely selects them otherwise.
        var injectisomeScore = pilusScores.Injectisome * Constants.AUTO_EVO_ARTIFICIAL_UPGRADE_BONUS_SMALL;
        var toxinScores = toxins.WithUpgradeBonus();
        return new PredationToolsRawScores(pilusScores.Pilus, injectisomeScore, pilusScores.DefensivePilus,
            pilusScores.DefensiveInjectisome, averageToxicity, toxinScores.Oxytoxy, toxinScores.Cytotoxin,
            toxinScores.Macrolide, toxinScores.ChannelInhibitor, toxinScores.OxygenMetabolismInhibitor,
            slimeJetScore, mucocystsScore, pullingCiliaModifier);
    }

    private static PilusToolScores CalculatePilusToolScores(in PilusToolCounts counts)
    {
        var pilusScore = Constants.AUTO_EVO_PILUS_PREDATION_SCORE;
        var injectisomeScore = Constants.AUTO_EVO_PILUS_PREDATION_SCORE;
        var defensivePilusScore = Constants.AUTO_EVO_PILUS_DEFENSE_SCORE;
        var defensiveInjectisomeScore = Constants.AUTO_EVO_PILUS_DEFENSE_SCORE;

        if (counts.Pilus != 0 || counts.Injectisome != 0)
        {
            var pilusScale = MathF.Sqrt(counts.Pilus + counts.Injectisome) / (counts.Pilus + counts.Injectisome);
            pilusScore *= counts.Pilus * pilusScale;
            injectisomeScore *= counts.Injectisome * pilusScale;
        }
        else
        {
            pilusScore *= counts.Pilus;
            injectisomeScore *= counts.Injectisome;
        }

        if (counts.DefensivePilus != 0 || counts.DefensiveInjectisome != 0)
        {
            var pilusScale = MathF.Sqrt(counts.DefensivePilus + counts.DefensiveInjectisome) /
                (counts.DefensivePilus + counts.DefensiveInjectisome);
            defensivePilusScore *= counts.DefensivePilus * pilusScale;
            defensiveInjectisomeScore *= counts.DefensiveInjectisome * pilusScale;
        }
        else
        {
            defensivePilusScore *= counts.DefensivePilus;
            defensiveInjectisomeScore *= counts.DefensiveInjectisome;
        }

        return new PilusToolScores(pilusScore, injectisomeScore, defensivePilusScore, defensiveInjectisomeScore);
    }

    private static float CalculateChannelInhibitorMovementFactor(float inhibitedEnergyProduction,
        float stationaryEnergyCost, float movementEnergyCost)
    {
        if (movementEnergyCost <= 0)
            return 1;

        return Math.Clamp((inhibitedEnergyProduction - stationaryEnergyCost) / movementEnergyCost, 0, 1);
    }

    private static float CalculateSpeedAdvantage(float fasterSpeed, float slowerSpeed)
    {
        if (fasterSpeed > slowerSpeed)
        {
            // Sigmoidal calculation to avoid divisions by zero
            return (fasterSpeed + 0.001f) / (slowerSpeed + 0.0001f);
        }

        return 0.0f;
    }

    private static float GetEnzymesScore(MicrobeSpecies species, string dissolverEnzyme, float specializationBonus)
    {
        var organelles = species.Organelles.Organelles;
        return GetEnzymesScore(organelles, dissolverEnzyme, specializationBonus);
    }

    private static float GetEnzymesScore(CellType cellType, string dissolverEnzyme, float specializationBonus)
    {
        var organelles = cellType.ModifiableOrganelles.Organelles;
        return GetEnzymesScore(organelles, dissolverEnzyme, specializationBonus);
    }

    private static float GetEnzymesScore(IReadOnlyList<OrganelleTemplate> organelles, string dissolverEnzyme,
        float specializationBonus)
    {
        // This is not cached as it is not useful at the present time (as this is only called from places that cache
        // stuff)
        var score = new EnzymeScoreAccumulator(dissolverEnzyme);
        var count = organelles.Count;
        for (var i = 0; i < count; ++i)
            score.Add(organelles[i].GetActiveTargetEnzyme(dissolverEnzyme));

        return score.GetScore(specializationBonus);
    }

    private PredationToolsRawScores CalculateMicrobePredationToolsRawScores(MicrobeSpecies species)
    {
        ToxinProcessAccumulator toxinAccumulator = default;
        var totalToxinScore = 0.0f;
        var slimeJetScore = Constants.AUTO_EVO_SLIME_JET_SCORE;
        var mucocystsScore = Constants.AUTO_EVO_MUCOCYST_SCORE;
        var pullingCiliaModifier = 1.0f;

        var organelles = species.Organelles.Organelles;
        var organelleCount = organelles.Count;
        var pilusCount = 0.0f;
        var injectisomeCount = 0.0f;
        var defensivePilusCount = 0.0f;
        var defensiveInjectisomeCount = 0.0f;
        var slimeJetsCount = 0;
        var mucocystsCount = 0;
        var pullingCiliasCount = 0;
        var slimeJetsMultiplier = 1.0f;

        for (int i = 0; i < organelleCount; ++i)
        {
            var organelle = organelles[i];

            var organelleDefinition = organelle.Definition;
            if (organelleDefinition.HasPilusComponent)
            {
                // Make sure that pili are positioned at the front of the cell for offensive action,
                // and the back of the cell for defensive action
                var piliValue = CalculateAngleMultiplier(organelle, true);
                var defensivePiliValue = CalculateAngleMultiplier(organelle, false);
                if (organelle.Upgrades.HasInjectisomeUpgrade())
                {
                    injectisomeCount += piliValue;
                    defensiveInjectisomeCount += defensivePiliValue;
                    continue;
                }

                pilusCount += piliValue;
                defensivePilusCount += defensivePiliValue;
                continue;
            }

            if (organelleDefinition.HasSlimeJetComponent)
            {
                if (organelle.Upgrades?.UnlockedFeatures.Contains(SlimeJetComponent.MUCOCYST_UPGRADE_NAME) == true)
                {
                    ++mucocystsCount;
                    continue;
                }

                ++slimeJetsCount;

                // Make sure that slime jets are positioned at the back of the cell, because otherwise they will
                // push the cell backwards (into the predator or away from the prey) or to the side
                slimeJetsMultiplier *= CalculateAngleMultiplier(organelle, false);
                continue;
            }

            if (organelleDefinition.HasCiliaComponent)
            {
                if (organelle.Upgrades != null &&
                    organelle.Upgrades.UnlockedFeatures.Contains(CiliaComponent.CILIA_PULL_UPGRADE_NAME))
                {
                    ++pullingCiliasCount;
                    continue;
                }
            }

            foreach (var process in organelleDefinition.RunnableProcesses)
            {
                if (process.Process.Outputs.TryGetValue(oxytoxy, out var toxinAmount))
                {
                    toxinAccumulator.Record(organelle);
                    totalToxinScore += toxinAmount * Constants.AUTO_EVO_TOXIN_PREDATION_SCORE;
                }
            }
        }

        // Pooled production is distributed equally among the available toxin types (firing in sequence).
        var typeCount = toxinAccumulator.TypeCount;
        var scorePerToxinType = typeCount > 0 ? totalToxinScore / typeCount : 0;
        var averageToxicity = toxinAccumulator.AverageToxicity;
        var toxinScores = CalculateToxinToolScores(averageToxicity, scorePerToxinType, in toxinAccumulator);

        // Having lots of mucocysts and pulling cilias doesn't really help much
        mucocystsScore *= MathF.Sqrt(mucocystsCount);
        pullingCiliaModifier *= 1 + MathF.Sqrt(pullingCiliasCount) * Constants.AUTO_EVO_PULL_CILIA_MODIFIER;

        // Having lots of extra pili also does not help, even if they are two different types
        var pilusCounts = new PilusToolCounts(pilusCount, injectisomeCount, defensivePilusCount,
            defensiveInjectisomeCount);
        var pilusScores = CalculatePilusToolScores(in pilusCounts);

        slimeJetScore *= slimeJetsCount;
        slimeJetScore *= slimeJetsMultiplier;

        // application of specializationBonus to appropriate scores (microbe, so only CellTypeSpecializationBonus)
        var specializationBonus = species.CellTypeSpecializationBonus;

        toxinScores = toxinScores.WithSpecialization(specializationBonus);
        slimeJetScore *= specializationBonus;
        if (pullingCiliasCount > 0)
        {
            pullingCiliaModifier *= specializationBonus;
        }

        return CreatePredationToolsRawScores(in pilusScores, averageToxicity, in toxinScores, slimeJetScore,
            mucocystsScore, pullingCiliaModifier);
    }

    private PredationToolsRawScores CalculateMulticellularPredationToolsRawScores(MulticellularSpecies species)
    {
        var averageToxicity = 0.0f;
        var totalToxicity = 0.0f;
        ToxinToolScores toxinScores = default;
        var slimeJetScore = Constants.AUTO_EVO_SLIME_JET_SCORE;
        var mucocystsScore = Constants.AUTO_EVO_MUCOCYST_SCORE;
        var pullingCiliaModifier = 1.0f;

        var toxinProcessCount = 0;
        var pilusCount = 0.0f;
        var injectisomeCount = 0.0f;
        var defensivePilusCount = 0.0f;
        var defensiveInjectisomeCount = 0.0f;
        var slimeJetsCount = 0.0f;
        var mucocystsCount = 0;
        var pullingCiliasCount = 0.0f;

        var sizePenalty = species.CalculateSizePenaltyMultiplier();

        var cellTypes = species.CellTypes;
        for (var i = 0; i < cellTypes.Count; ++i)
        {
            var cellType = cellTypes[i];
            var cells = species.EditorCells;
            var cellTypeUsed = false;

            foreach (var cellData in cells)
            {
                var cell = cellData.Data;
                if (cell != null && ReferenceEquals(cell.CellType, cellType))
                {
                    cellTypeUsed = true;
                    break;
                }
            }

            if (!cellTypeUsed)
                continue;

            var cellTypeToxinAmount = 0.0f;
            ToxinProcessAccumulator cellTypeToxinAccumulator = default;
            var cellTypePilusCount = 0.0f;
            var cellTypeInjectisomeCount = 0.0f;
            var cellTypeDefensivePilusCount = 0.0f;
            var cellTypeDefensiveInjectisomeCount = 0.0f;
            var cellTypeSlimeJetsCount = 0;
            var cellTypeMucocystsCount = 0;
            var cellTypePullingCiliasCount = 0;
            var cellTypeSlimeJetsMultiplier = 1.0f;

            var organelles = cellType.Organelles;
            foreach (var organelle in organelles)
            {
                var organelleDefinition = organelle.Definition;
                if (organelleDefinition.HasPilusComponent)
                {
                    // Make sure that pili are positioned at the front of the cell for offensive action,
                    // and the back of the cell for defensive action
                    var piliValue = CalculateAngleMultiplier(organelle, true);
                    var defensivePiliValue = CalculateAngleMultiplier(organelle, false);
                    if (organelle.Upgrades.HasInjectisomeUpgrade())
                    {
                        cellTypeInjectisomeCount += piliValue;
                        cellTypeDefensiveInjectisomeCount += defensivePiliValue;
                        continue;
                    }

                    cellTypePilusCount += piliValue;
                    cellTypeDefensivePilusCount += defensivePiliValue;
                    continue;
                }

                if (organelleDefinition.HasSlimeJetComponent)
                {
                    if (organelle.Upgrades?.UnlockedFeatures.Contains(SlimeJetComponent.MUCOCYST_UPGRADE_NAME) == true)
                    {
                        ++cellTypeMucocystsCount;
                        continue;
                    }

                    ++cellTypeSlimeJetsCount;

                    // Make sure that slime jets are positioned at the back of the cell, because otherwise they will
                    // push the cell backwards (into the predator or away from the prey) or to the side
                    cellTypeSlimeJetsMultiplier *= CalculateAngleMultiplier(organelle, false);
                    continue;
                }

                if (organelleDefinition.HasCiliaComponent)
                {
                    if (organelle.Upgrades != null &&
                        organelle.Upgrades.UnlockedFeatures.Contains(CiliaComponent.CILIA_PULL_UPGRADE_NAME))
                    {
                        ++cellTypePullingCiliasCount;
                        continue;
                    }
                }

                foreach (var process in organelleDefinition.RunnableProcesses)
                {
                    if (process.Process.Outputs.TryGetValue(oxytoxy, out var toxinAmount))
                    {
                        cellTypeToxinAccumulator.Record(organelle);
                        cellTypeToxinAmount += toxinAmount;
                    }
                }
            }

            var cellTypeAverageToxicity = cellTypeToxinAccumulator.AverageToxicity;
            var cellTypeToxinTypesCount = cellTypeToxinAccumulator.TypeCount;

            foreach (var hex in cells)
            {
                var cell = hex.Data;
                if (cell != null && ReferenceEquals(cell.CellType, cellType))
                {
                    toxinProcessCount += cellTypeToxinAccumulator.ProcessCount;
                    totalToxicity += cellTypeToxinAccumulator.TotalToxicity;
                    pilusCount += cellTypePilusCount;
                    injectisomeCount += cellTypeInjectisomeCount;
                    defensivePilusCount += cellTypeDefensivePilusCount;
                    defensiveInjectisomeCount += cellTypeDefensiveInjectisomeCount;
                    mucocystsCount += cellTypeMucocystsCount;

                    // application of specializationBonus to appropriate scores
                    var specializationBonus =
                        CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell,
                            cellType.CellTypeSpecializationBonus, cells, sizePenalty);

                    if (cellTypeToxinTypesCount > 0)
                    {
                        var cellToxinScore = cellTypeToxinAmount * specializationBonus *
                            Constants.AUTO_EVO_TOXIN_PREDATION_SCORE / cellTypeToxinTypesCount;

                        // Each cell cycles through its own toxin types using its own average toxicity.
                        toxinScores = toxinScores.Add(CalculateToxinToolScores(cellTypeAverageToxicity,
                            cellToxinScore, in cellTypeToxinAccumulator));
                    }

                    slimeJetsCount += cellTypeSlimeJetsCount * specializationBonus * cellTypeSlimeJetsMultiplier;
                    pullingCiliasCount += cellTypePullingCiliasCount * specializationBonus;
                }
            }
        }

        // Keep the species-wide average for downstream hit-rate and status-effect approximations.
        if (toxinProcessCount != 0)
            averageToxicity = totalToxicity / toxinProcessCount;

        // Having lots of mucocysts and pulling cilias doesn't really help much
        mucocystsScore *= MathF.Sqrt(mucocystsCount);
        pullingCiliaModifier *= 1 + MathF.Sqrt(pullingCiliasCount) * Constants.AUTO_EVO_PULL_CILIA_MODIFIER;

        // Having lots of extra pili also does not help, even if they are two different types
        var pilusCounts = new PilusToolCounts(pilusCount, injectisomeCount, defensivePilusCount,
            defensiveInjectisomeCount);
        var pilusScores = CalculatePilusToolScores(in pilusCounts);

        slimeJetScore *= slimeJetsCount;

        return CreatePredationToolsRawScores(in pilusScores, averageToxicity, in toxinScores, slimeJetScore,
            mucocystsScore, pullingCiliaModifier);
    }

    private float CalculatePredationScore(Species predatorSpecies, Species preySpecies, BiomeConditions biomeConditions)
    {
        var noPredationScore = 0.0f;

        if (!TryGetPredatorCapabilities(predatorSpecies, out var predatorCapabilities))
            return 0;

        var predatorToolScores = predatorCapabilities.ToolScores;
        var canEngulf = predatorCapabilities.CanEngulf;

        var pilusScore = predatorToolScores.PilusScore;
        var injectisomeScore = predatorToolScores.InjectisomeScore;
        var oxytoxyScore = predatorToolScores.OxytoxyScore;
        var cytotoxinScore = predatorToolScores.CytotoxinScore;
        var oxygenMetabolismInhibitorScore = predatorToolScores.OxygenMetabolismInhibitorScore;
        var channelInhibitorScore = predatorToolScores.ChannelInhibitorScore;

        // Don't bother with the rest if the predator cannot predate
        var engulfOnly = false;

        if (pilusScore == 0 &&
            injectisomeScore == 0 &&
            oxytoxyScore == 0 &&
            cytotoxinScore == 0 &&
            oxygenMetabolismInhibitorScore == 0 &&
            channelInhibitorScore == 0)
        {
            if (canEngulf)
            {
                engulfOnly = true;
            }
            else
            {
                return noPredationScore;
            }
        }

        // Constants
        const float sprintMultiplier = Constants.SPRINTING_FORCE_MULTIPLIER;
        const float sprintingStrain = Constants.SPRINTING_STRAIN_INCREASE_PER_SECOND / 5;
        const float strainPerHex = Constants.SPRINTING_STRAIN_INCREASE_PER_HEX / 5;

        const float membraneRigidityHitpointsModifier = Constants.MEMBRANE_RIGIDITY_HITPOINTS_MODIFIER;

        const float sizeAffectedProjectileMissFactor = Constants.AUTO_EVO_SIZE_AFFECTED_PROJECTILE_MISS_FACTOR;
        const float toxicityHitModifier = Constants.AUTO_EVO_TOXICITY_HIT_MODIFIER;
        const float oxytoxyDebuffPerOrganelle = Constants.OXYTOXY_DAMAGE_DEBUFF_PER_ORGANELLE;
        const float oxytoxyDebuffMax = Constants.OXYTOXY_DAMAGE_DEBUFF_MAX;
        const float oxygenInhibitorBuffPerOrganelle = Constants.OXYGEN_INHIBITOR_DAMAGE_BUFF_PER_ORGANELLE;
        const float oxygenInhibitorBuffMax = Constants.OXYGEN_INHIBITOR_DAMAGE_BUFF_MAX;
        const float oxytoxyDamage = Constants.OXYTOXY_DAMAGE;
        const float channelInhibitorATPDebuff = Constants.CHANNEL_INHIBITOR_ATP_DEBUFF;

        const float signallingBonus = Constants.AUTO_EVO_SIGNALLING_BONUS;

        // full calculation of values for PredationScore follows
        if (!TryCollectPreyPredationData(preySpecies, membraneRigidityHitpointsModifier, out var preyData))
            return 0;

        if (!TryCollectPredatorPredationData(predatorSpecies, preySpecies, membraneRigidityHitpointsModifier,
                canEngulf, in preyData, out var predatorData))
        {
            return 0;
        }

        var preyToolScores = preyData.ToolScores;
        var preyHexSize = preyData.HexSize;

        var predatorHexSize = predatorData.HexSize;
        var hasChemoreceptor = predatorData.HasChemoreceptor;
        var enzymesScore = predatorData.EnzymesScore;

        var canDigestPrey = enzymesScore > 0.0f;

        if (engulfOnly && !canDigestPrey)
        {
            noPredationScore = 0;
            return noPredationScore;
        }

        // We want prey defensive measures to only reduce predation score, not eliminate it.
        // (Predation Score is reduced to 0 anyway if the "prey" has a higher predation score to the predator)
        const float defenseScoreModifier = Constants.AUTO_EVO_PREDATION_DEFENSE_SCORE_MODIFIER;

        var predatorSpeed = GetSpeedForSpecies(predatorSpecies);
        var predatorRotationSpeed = GetRotationSpeedForSpecies(predatorSpecies);
        var predatorEnergyBalance = GetEnergyBalanceForSpecies(predatorSpecies, biomeConditions);
        var predatorOsmoregulationCost = predatorEnergyBalance.Osmoregulation;

        var preySpeed = GetSpeedForSpecies(preySpecies);
        var preyRotationSpeed = GetRotationSpeedForSpecies(preySpecies);
        var preyEnergyBalance = GetEnergyBalanceForSpecies(preySpecies, biomeConditions);
        var preyOsmoregulationCost = preyEnergyBalance.Osmoregulation;
        var preyIndividualCost = MichePopulation.CalculateIndividualCost(preySpecies, biomeConditions, this);

        var toxicity = predatorToolScores.AverageToxicity;
        var macrolideScore = predatorToolScores.MacrolideScore;
        var predatorSlimeJetScore = predatorToolScores.SlimeJetScore;

        var preySlimeJetScore = preyToolScores.SlimeJetScore;
        var preyMucocystsScore = preyToolScores.MucocystsScore;
        var preyToxicity = preyToolScores.AverageToxicity;
        var preyOxytoxyScore = preyToolScores.OxytoxyScore;
        var preyCytotoxinScore = preyToolScores.CytotoxinScore;
        var preyChannelInhibitorScore = preyToolScores.ChannelInhibitorScore;
        var preyOxygenMetabolismInhibitorScore = preyToolScores.OxygenMetabolismInhibitorScore;

        // Not an ideal solution, but accounts for the fact that the oxytoxy and cyanide processes require oxygen to run
        biomeConditions.Compounds.TryGetValue(Compound.Oxygen, out var oxygen);
        if (oxygen.Ambient == 0)
        {
            oxytoxyScore = 0;
            preyOxytoxyScore = 0;
            oxygenMetabolismInhibitorScore = 0;
            preyOxygenMetabolismInhibitorScore = 0;
        }

        var aggressionScore = predatorSpecies.Behaviour.Aggression / Constants.MAX_SPECIES_AGGRESSION;
        var activityScore = MathF.Pow(predatorSpecies.Behaviour.Activity / Constants.MAX_SPECIES_ACTIVITY, 0.5f);
        var opportunismScore = predatorSpecies.Behaviour.Opportunism / Constants.MAX_SPECIES_OPPORTUNISM;
        var focusScore = predatorSpecies.Behaviour.Focus / Constants.MAX_SPECIES_FOCUS;

        var preyFearScore = preySpecies.Behaviour.Fear / Constants.MAX_SPECIES_FEAR;
        var preyAggressionScore = preySpecies.Behaviour.Aggression / Constants.MAX_SPECIES_AGGRESSION;
        var preyOpportunismScore = preySpecies.Behaviour.Opportunism / Constants.MAX_SPECIES_OPPORTUNISM;
        var preyFocusScore = preySpecies.Behaviour.Focus / Constants.MAX_SPECIES_FOCUS;

        // prey's effectiveness at running away depends on how quickly they choose to run away
        preySpeed *= preyFearScore * (1 - preyAggressionScore);
        var slowedPreySpeed = preySpeed;

        // Sprinting calculations
        var predatorSprintSpeed = predatorSpeed * sprintMultiplier;
        var predatorSprintConsumption = sprintingStrain + predatorHexSize * strainPerHex;
        var predatorSprintTime = MathF.Max(predatorEnergyBalance.FinalBalance / predatorSprintConsumption, 0.0f);

        var preySprintSpeed = preySpeed * sprintMultiplier;
        var slowedPreySprintSpeed = preySprintSpeed;
        var preySprintConsumption = sprintingStrain + preyHexSize * strainPerHex;
        var preySprintTime = MathF.Max(preyEnergyBalance.FinalBalance / preySprintConsumption, 0.0f);

        // This makes rotation "speed" not matter until the editor shows ~300,
        // which is where it also becomes noticeable in-game.
        // The mechanical microbe rotation speed value is reverse to intuitive: higher value means slower turning.
        // (The editor reverses this to make it intuitive to the player)
        var predatorRotationModifier = float.Min(1.0f, 1.5f - predatorRotationSpeed * 1.45f);
        var preyRotationModifier = float.Min(1.0f, 1.5f - preyRotationSpeed * 1.45f);

        // Simple estimation of slime jet propulsion.
        var predatorSlimeSpeed = predatorSpeed + predatorSlimeJetScore / (predatorHexSize * 11);
        var preySlimeSpeed = preySpeed + preySlimeJetScore / (preyHexSize * 11);

        // Calculating "hit chance" modifier from prey size and predator toxicity
        var sizeHitFactor = sizeAffectedProjectileMissFactor / float.Sqrt(preyHexSize);
        var toxicityHitFactor = toxicity / toxicityHitModifier;
        var hitProportion = 1 - sizeHitFactor - toxicityHitFactor;

        // Calculating prey energy production altered by channel inhibitor
        var preyInhibitedPreyEnergyProduction = preyEnergyBalance.TotalProduction;
        if (channelInhibitorScore > 0)
        {
            preyInhibitedPreyEnergyProduction *= 1 - channelInhibitorATPDebuff *
                MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(toxicity, ToxinType.ChannelInhibitor);

            // If inhibited energy production affects movement,
            // add (part of) the inhibitor score to macrolide score
            if (preyInhibitedPreyEnergyProduction < preyEnergyBalance.TotalConsumption)
            {
                var channelInhibitorMovementFactor = CalculateChannelInhibitorMovementFactor(
                    preyInhibitedPreyEnergyProduction, preyEnergyBalance.TotalConsumptionStationary,
                    preyEnergyBalance.TotalMovement);
                macrolideScore += channelInhibitorScore * (1 - channelInhibitorMovementFactor);
                slowedPreySpeed *= channelInhibitorMovementFactor;
                slowedPreySprintSpeed *= channelInhibitorMovementFactor;
            }
        }

        // Calculating predator energy production altered by channel inhibitor
        var predatorInhibitedPreyEnergyProduction = predatorEnergyBalance.TotalProduction;
        if (preyChannelInhibitorScore > 0)
        {
            predatorInhibitedPreyEnergyProduction *= 1 - channelInhibitorATPDebuff *
                MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(preyToxicity, ToxinType.ChannelInhibitor);
        }

        // Calculating how much prey is slowed down by macrolide, and how frequently they are succesfully slowed down
        var slowedProportion = 0.0f;
        if (macrolideScore > 0)
        {
            slowedPreySpeed *= 1 - Constants.MACROLIDE_BASE_MOVEMENT_DEBUFF *
                MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(toxicity, ToxinType.Macrolide);
            slowedProportion = 1.0f - MathF.Exp(-Constants.AUTO_EVO_TOXIN_AFFECTED_PROPORTION_SCALING *
                macrolideScore * hitProportion);
        }

        var catchScore = CalculateCatchScores(canDigestPrey, in predatorToolScores, predatorSpeed, preySpeed,
            slowedProportion, slowedPreySpeed, predatorSprintSpeed, predatorSprintTime, preySprintSpeed,
            slowedPreySprintSpeed, preySprintTime, predatorSlimeSpeed, preySlimeSpeed, predatorRotationModifier,
            hasChemoreceptor, preyIndividualCost, activityScore, focusScore, preyRotationModifier,
            preyOpportunismScore, preyFocusScore, out var accidentalCatchScore);

        pilusScore = CalculatePhysicalPredationScores(in predatorData, in preyData, in predatorToolScores,
            preyOxytoxyScore, preyOxygenMetabolismInhibitorScore, preyRotationModifier, preyFearScore,
            preyAggressionScore, preyOpportunismScore, catchScore, accidentalCatchScore, defenseScoreModifier,
            signallingBonus, canDigestPrey, out var preyPilusScore, out var engulfmentScore);

        // Damaging toxin section

        var predatorToxins = (Oxytoxy: oxytoxyScore, Cytotoxin: cytotoxinScore,
            OxygenMetabolismInhibitor: oxygenMetabolismInhibitorScore, ChannelInhibitor: channelInhibitorScore);
        var preyToxins = (Oxytoxy: preyOxytoxyScore, Cytotoxin: preyCytotoxinScore,
            OxygenMetabolismInhibitor: preyOxygenMetabolismInhibitorScore,
            ChannelInhibitor: preyChannelInhibitorScore, Toxicity: preyToxicity);
        var inhibitedEnergy = (PreyProduction: preyInhibitedPreyEnergyProduction,
            PreyOsmoregulationCost: preyOsmoregulationCost,
            PredatorProduction: predatorInhibitedPreyEnergyProduction,
            PredatorOsmoregulationCost: predatorOsmoregulationCost);
        var preyToxinBehaviour = (Fear: preyFearScore, Aggression: preyAggressionScore,
            Opportunism: preyOpportunismScore);
        var predatorToxinBehaviour = (Activity: activityScore, Focus: focusScore);
        var toxinEncounter = (HitProportion: hitProportion, PredatorRotationModifier: predatorRotationModifier,
            PreyRotationModifier: preyRotationModifier, PreyIndividualCost: preyIndividualCost);
        var toxinConstants = (OxytoxyDebuffPerOrganelle: oxytoxyDebuffPerOrganelle,
            OxytoxyDebuffMax: oxytoxyDebuffMax,
            OxygenInhibitorBuffPerOrganelle: oxygenInhibitorBuffPerOrganelle,
            OxygenInhibitorBuffMax: oxygenInhibitorBuffMax, OxytoxyDamage: oxytoxyDamage,
            SizeAffectedProjectileMissFactor: sizeAffectedProjectileMissFactor,
            ToxicityHitModifier: toxicityHitModifier);
        var toxinModifiers = (SignallingBonus: signallingBonus, DefenseScoreModifier: defenseScoreModifier);

        var (damagingToxinScore, preyDamagingToxinScore) = CalculateToxinScores(predatorSpecies,
            in predatorData, in preyData, in predatorToxins, in preyToxins, in inhibitedEnergy,
            in preyToxinBehaviour, in predatorToxinBehaviour, in toxinEncounter, in toxinConstants,
            in toxinModifiers);

        var predatorScores = (Pilus: pilusScore, Engulfment: engulfmentScore,
            DamagingToxin: damagingToxinScore);
        var preyDefenseScores = (SlimeJet: preySlimeJetScore, Mucocysts: preyMucocystsScore,
            Pilus: preyPilusScore, DamagingToxin: preyDamagingToxinScore);

        return CombinePredationScores(canEngulf, predatorSlimeJetScore, aggressionScore, opportunismScore,
            in predatorScores, in preyDefenseScores);
    }

    private float CombinePredationScores(bool canEngulf, float predatorSlimeJetScore, float aggressionScore,
        float opportunismScore, in (float Pilus, float Engulfment, float DamagingToxin) predatorScores,
        in (float SlimeJet, float Mucocysts, float Pilus, float DamagingToxin) preyDefenseScores)
    {
        var scoreMultiplier = 1.0f;

        if (!canEngulf)
        {
            // If you can't engulf, you just get energy from the chunks leaking.
            scoreMultiplier *= Constants.AUTO_EVO_CHUNK_LEAK_MULTIPLIER;
        }

        // predators that have slime jets themselves ignore the immobilising effect of prey slimejets
        var preySlimeJetScore = MathF.Sqrt(preyDefenseScores.SlimeJet);
        if (predatorSlimeJetScore > 0)
            preySlimeJetScore = 0;

        var combinedScore = scoreMultiplier * MathF.Pow(aggressionScore, 0.5f) *
            (1 + MathF.Pow(opportunismScore, 0.5f * Constants.AUTO_EVO_MAX_OPPORTUNISM_BONUS)) *
            ((predatorScores.Pilus + predatorScores.Engulfment + predatorScores.DamagingToxin) /
                Math.Max(1, preySlimeJetScore + preyDefenseScores.Mucocysts + preyDefenseScores.Pilus +
                    preyDefenseScores.DamagingToxin));
        if (combinedScore < 0)
            combinedScore = 0;

        return combinedScore;
    }

    private (float Predator, float Prey) CalculateToxinScores(Species predatorSpecies,
        in PredatorPredationData predatorData, in PreyPredationData preyData,
        in (float Oxytoxy, float Cytotoxin, float OxygenMetabolismInhibitor, float ChannelInhibitor) predatorToxins,
        in (float Oxytoxy, float Cytotoxin, float OxygenMetabolismInhibitor, float ChannelInhibitor,
            float Toxicity) preyToxins,
        in (float PreyProduction, float PreyOsmoregulationCost, float PredatorProduction,
            float PredatorOsmoregulationCost) inhibitedEnergy,
        in (float Fear, float Aggression, float Opportunism) preyBehaviour,
        in (float Activity, float Focus) predatorBehaviour,
        in (float HitProportion, float PredatorRotationModifier, float PreyRotationModifier,
            float PreyIndividualCost) encounter,
        in (float OxytoxyDebuffPerOrganelle, float OxytoxyDebuffMax, float OxygenInhibitorBuffPerOrganelle,
            float OxygenInhibitorBuffMax, float OxytoxyDamage, float SizeAffectedProjectileMissFactor,
            float ToxicityHitModifier) toxinConstants,
        in (float SignallingBonus, float DefenseScoreModifier) modifiers)
    {
        var oxytoxyScore = predatorToxins.Oxytoxy;
        oxytoxyScore *= 1 - Math.Min(preyData.OxygenUsingOrganellesCount *
            toxinConstants.OxytoxyDebuffPerOrganelle, toxinConstants.OxytoxyDebuffMax);
        var oxygenMetabolismInhibitorScore = predatorToxins.OxygenMetabolismInhibitor;
        oxygenMetabolismInhibitorScore *= 1 + Math.Min(preyData.OxygenUsingOrganellesCount *
            toxinConstants.OxygenInhibitorBuffPerOrganelle, toxinConstants.OxygenInhibitorBuffMax);
        var damagingToxinScore = oxytoxyScore + predatorToxins.Cytotoxin + oxygenMetabolismInhibitorScore;

        var preyOxytoxyScore = preyToxins.Oxytoxy;
        preyOxytoxyScore *= 1 - Math.Min(predatorData.OxygenUsingOrganellesCount *
            toxinConstants.OxytoxyDebuffPerOrganelle, toxinConstants.OxytoxyDebuffMax);
        var preyOxygenMetabolismInhibitorScore = preyToxins.OxygenMetabolismInhibitor;
        preyOxygenMetabolismInhibitorScore *= 1 + Math.Min(
            predatorData.OxygenUsingOrganellesCount * toxinConstants.OxygenInhibitorBuffPerOrganelle,
            toxinConstants.OxygenInhibitorBuffMax);
        var preyDamagingToxinScore = preyOxytoxyScore + preyToxins.Cytotoxin +
            preyOxygenMetabolismInhibitorScore;

        // If toxin-inhibited energy production is lower than osmoregulation cost, channel inhibitor is a damaging toxin
        if (inhibitedEnergy.PreyProduction < inhibitedEnergy.PreyOsmoregulationCost)
            damagingToxinScore += predatorToxins.ChannelInhibitor;
        if (inhibitedEnergy.PredatorProduction < inhibitedEnergy.PredatorOsmoregulationCost)
            preyDamagingToxinScore += preyToxins.ChannelInhibitor;

        // MicrobeAISystem makes prey not fire toxins against predators under this condition
        if (preyBehaviour.Fear >= preyBehaviour.Aggression)
            preyDamagingToxinScore = 0;

        if (damagingToxinScore > 0)
        {
            // Applying projectile hit chance to damaging toxins
            damagingToxinScore *= encounter.HitProportion;

            // Predators are less likely to use toxin against larger prey, unless they are opportunistic
            if (preyData.HexSize > predatorData.HexSize)
            {
                damagingToxinScore *= predatorSpecies.Behaviour.Opportunism / Constants.MAX_SPECIES_OPPORTUNISM;
            }

            // If you can store enough to kill the prey, producing more isn't as important
            var storageToKillRatio = predatorData.StorageNominal * toxinConstants.OxytoxyDamage /
                (preyData.Hitpoints * preyData.ToxinResistance);
            storageToKillRatio = Math.Min(storageToKillRatio, 1);

            damagingToxinScore = MathF.Pow(damagingToxinScore, storageToKillRatio * 0.8f);

            // Targets that resist toxin are of course less vulnerable to being damaged with it
            damagingToxinScore /= preyData.Hitpoints * preyData.ToxinResistance;

            // Toxins also require facing and tracking the target
            damagingToxinScore *= encounter.PredatorRotationModifier;

            // Calling for allies helps with combat.
            if (predatorData.HasSignallingAgent)
                damagingToxinScore *= modifiers.SignallingBonus;

            // If you have a chemoreceptor, active hunting types are more effective
            if (predatorData.HasChemoreceptor)
            {
                damagingToxinScore *= Constants.AUTO_EVO_CHEMORECEPTOR_PREDATION_BASE_MODIFIER;
                damagingToxinScore *= 1 + Constants.AUTO_EVO_CHEMORECEPTOR_PREDATION_VARIABLE_MODIFIER
                    * float.Sqrt(encounter.PreyIndividualCost);
            }

            // Active hunting is more effective for active species
            damagingToxinScore *= predatorBehaviour.Activity;
            damagingToxinScore *= 1 + predatorBehaviour.Focus;
        }

        if (preyDamagingToxinScore > 0)
        {
            // Calculating "hit chance" modifier from predator size and prey toxicity
            var predatorSizeHitFactor = toxinConstants.SizeAffectedProjectileMissFactor /
                float.Sqrt(predatorData.HexSize);
            var preyToxicityHitFactor = preyToxins.Toxicity / toxinConstants.ToxicityHitModifier;
            var preyHitProportion = 1 - predatorSizeHitFactor - preyToxicityHitFactor;

            // Applying projectile hit chance to damaging toxins
            preyDamagingToxinScore *= preyHitProportion;

            // Prey are less likely to use toxin against larger predators, unless they are opportunistic
            if (predatorData.HexSize > preyData.HexSize)
            {
                preyDamagingToxinScore *= preyBehaviour.Opportunism;
            }

            // If you can store enough to kill the predator, producing more isn't as important
            var preyStorageToKillRatio = preyData.StorageNominal * toxinConstants.OxytoxyDamage /
                (predatorData.Hitpoints * predatorData.ToxinResistance);
            preyStorageToKillRatio = Math.Min(preyStorageToKillRatio, 1);

            preyDamagingToxinScore = MathF.Pow(preyDamagingToxinScore, preyStorageToKillRatio * 0.8f);

            // Targets that resist toxin are of course less vulnerable to being damaged with it
            preyDamagingToxinScore /= predatorData.Hitpoints * predatorData.ToxinResistance;

            // Toxins also require facing and tracking the target
            preyDamagingToxinScore *= encounter.PreyRotationModifier;

            // Calling for allies helps with combat.
            if (preyData.HasSignallingAgent)
                preyDamagingToxinScore *= modifiers.SignallingBonus;

            // Prey can use toxins for defense, but only if they have the right behaviour
            preyDamagingToxinScore *= encounter.PreyRotationModifier * modifiers.DefenseScoreModifier *
                preyBehaviour.Aggression * (1 - preyBehaviour.Fear);
        }

        return (damagingToxinScore, preyDamagingToxinScore);
    }

    private float CalculatePhysicalPredationScores(in PredatorPredationData predatorData,
        in PreyPredationData preyData, in PredationToolsRawScores predatorToolScores, float preyOxytoxyScore,
        float preyOxygenMetabolismInhibitorScore, float preyRotationModifier, float preyFearScore,
        float preyAggressionScore, float preyOpportunismScore, float catchScore, float accidentalCatchScore,
        float defenseScoreModifier, float signallingBonus, bool canDigestPrey, out float preyPilusScore,
        out float engulfmentScore)
    {
        var preyToolScores = preyData.ToolScores;

        var pilusScore = predatorToolScores.PilusScore;
        var injectisomeScore = predatorToolScores.InjectisomeScore;
        preyPilusScore = preyToolScores.PilusScore;
        var preyInjectisomeScore = preyToolScores.InjectisomeScore;
        var defensivePilusScore = preyToolScores.DefensivePilusScore;
        var defensiveInjectisomeScore = preyToolScores.DefensiveInjectisomeScore;

        var preyHP = preyData.Hitpoints;
        var preyToxinResistance = preyData.ToxinResistance;
        var preyPhysicalResistance = preyData.PhysicalResistance;
        var preyCytotoxinScore = preyToolScores.CytotoxinScore;
        var preyMacrolideScore = preyToolScores.MacrolideScore;
        var preyChannelInhibitorScore = preyToolScores.ChannelInhibitorScore;
        var preyHasSignallingAgent = preyData.HasSignallingAgent;
        var preyHexSize = preyData.HexSize;

        var predatorHP = predatorData.Hitpoints;
        var predatorToxinResistance = predatorData.ToxinResistance;
        var predatorPhysicalResistance = predatorData.PhysicalResistance;
        var predatorHexSize = predatorData.HexSize;
        var hasSignallingAgent = predatorData.HasSignallingAgent;
        var enzymesScore = predatorData.EnzymesScore;

        engulfmentScore = 0.0f;

        // targets that resist physical damage are of course less vulnerable to it
        pilusScore /= preyHP * preyPhysicalResistance;
        preyPilusScore /= predatorHP * predatorPhysicalResistance;
        defensivePilusScore /= predatorHP * predatorPhysicalResistance;

        // But targets that resist toxin damage are less vulnerable to the injectisome
        injectisomeScore /= preyHP * preyToxinResistance;
        preyInjectisomeScore /= predatorHP * predatorToxinResistance;
        defensiveInjectisomeScore /= predatorHP * predatorToxinResistance;

        // Combine pili for further calculations
        pilusScore += injectisomeScore;
        preyPilusScore += preyInjectisomeScore;
        defensivePilusScore += defensiveInjectisomeScore;

        // defensive pili need to be turned directly away from the predator to work
        defensivePilusScore *= preyRotationModifier * preyFearScore * (1 - preyAggressionScore);

        // Calling for allies helps with combat.
        if (hasSignallingAgent)
            pilusScore *= signallingBonus;
        if (preyHasSignallingAgent)
            preyPilusScore *= signallingBonus;

        // Use catch score for Pili
        pilusScore /= Math.Max(1, defensivePilusScore);
        pilusScore *= catchScore + accidentalCatchScore;

        // Prey can use offensive pili for defense in these encounters, but only if they have the right behavior
        preyPilusScore *= (catchScore + accidentalCatchScore) * preyRotationModifier * defenseScoreModifier *
            preyAggressionScore * (1 - preyFearScore);

        if (canDigestPrey)
        {
            // total prey toxin amount for anti-engulfment purposes
            // Toxin content is higher if the toxin are not being shot for offense
            var totalPreyToxinContent = preyOxytoxyScore + preyCytotoxinScore + preyMacrolideScore +
                preyChannelInhibitorScore + preyOxygenMetabolismInhibitorScore;
            totalPreyToxinContent *= (1 - preyAggressionScore) + preyAggressionScore;
            if (predatorHexSize > preyHexSize)
            {
                totalPreyToxinContent *= 1 - preyOpportunismScore * preyAggressionScore * (1 - preyFearScore);
            }
            else
            {
                totalPreyToxinContent *= 1 - preyAggressionScore * (1 - preyFearScore);
            }

            totalPreyToxinContent *= Constants.AUTO_EVO_TOXIN_ENGULFMENT_DEFENSE_MODIFIER;
            totalPreyToxinContent /= predatorHP * predatorToxinResistance;

            // Final engulfment score calculation
            // Engulfing prey by luck is especially easy if you are huge.
            // This is also used to incentivize size in microbe species.
            engulfmentScore = (catchScore + accidentalCatchScore * predatorHexSize) *
                (Constants.AUTO_EVO_ENGULF_PREDATION_SCORE / Math.Max(1, defensivePilusScore + totalPreyToxinContent));
            engulfmentScore *= enzymesScore;
        }

        return pilusScore;
    }

    private float CalculateCatchScores(bool canDigestPrey, in PredationToolsRawScores predatorToolScores,
        float predatorSpeed, float preySpeed, float slowedProportion, float slowedPreySpeed, float predatorSprintSpeed,
        float predatorSprintTime, float preySprintSpeed, float slowedPreySprintSpeed, float preySprintTime,
        float predatorSlimeSpeed, float preySlimeSpeed, float predatorRotationModifier, bool hasChemoreceptor,
        float preyIndividualCost, float activityScore, float focusScore, float preyRotationModifier,
        float preyOpportunismScore, float preyFocusScore, out float accidentalCatchScore)
    {
        var pilusScore = predatorToolScores.PilusScore;
        var injectisomeScore = predatorToolScores.InjectisomeScore;
        var pullingCiliaModifier = predatorToolScores.PullingCiliaModifier;
        var strongPullingCiliaModifier = pullingCiliaModifier * pullingCiliaModifier;

        // Catch scores grossly accounts for how many preys you catch in melee in a run;
        var catchScore = 0.0f;
        accidentalCatchScore = 0.0f;

        // Only calculate catch score if one can actually engulf (and digest) or use pili
        if (canDigestPrey || pilusScore > 0.0f || injectisomeScore > 0.0f)
        {
            // First, you may hunt individual preys, but only if you are fast enough...
            // You catch more preys if you are fast, and if they are slow.
            // This incentivizes engulfment strategies in these cases.
            catchScore += CalculateSpeedAdvantage(predatorSpeed, preySpeed) * (1 - slowedProportion);

            // If you can slow the target, some proportion of prey are easier to catch
            catchScore += CalculateSpeedAdvantage(predatorSpeed, slowedPreySpeed) * slowedProportion;

            // Sprinting can help catch prey.
            catchScore += CalculateSpeedAdvantage(predatorSprintSpeed, preySpeed) * (1 - slowedProportion) *
                predatorSprintTime;
            catchScore += CalculateSpeedAdvantage(predatorSprintSpeed, slowedPreySpeed) * slowedProportion *
                predatorSprintTime;

            // Sprinting can also help prey escape.
            catchScore -= CalculateSpeedAdvantage(preySprintSpeed, predatorSpeed) * preySprintTime *
                (1 - slowedProportion);
            catchScore -= CalculateSpeedAdvantage(slowedPreySprintSpeed, predatorSpeed) * preySprintTime *
                slowedProportion;

            // If you have Slime Jets, this can help you catch targets.
            catchScore += CalculateSpeedAdvantage(predatorSlimeSpeed, preySpeed) * (1 - slowedProportion);
            catchScore += CalculateSpeedAdvantage(predatorSlimeSpeed, slowedPreySpeed) * slowedProportion;

            // Having Slime Jets can also help prey escape.
            catchScore -= CalculateSpeedAdvantage(preySlimeSpeed, predatorSpeed);

            // prevent potential negative catchScore.
            catchScore = MathF.Max(catchScore, 0);

            // But prey may escape if they move away before you can turn to chase them
            catchScore *= predatorRotationModifier;

            // Pulling Cilia help with catching
            catchScore *= pullingCiliaModifier;

            // If you have a chemoreceptor, active hunting types are more effective
            if (hasChemoreceptor)
            {
                catchScore *= Constants.AUTO_EVO_CHEMORECEPTOR_PREDATION_BASE_MODIFIER;

                // Uses crude estimate of population density assuming same energy capture
                catchScore *= 1 + Constants.AUTO_EVO_CHEMORECEPTOR_PREDATION_VARIABLE_MODIFIER
                    * float.Sqrt(preyIndividualCost);
            }

            // Active hunting is more effective for active species
            catchScore *= activityScore;
            catchScore *= 1 + focusScore;

            // ... but you may also catch them by luck (e.g. when they run into you),
            // Prey that can't turn away fast enough are more likely to get caught.
            accidentalCatchScore = Constants.AUTO_EVO_ENGULF_LUCKY_CATCH_PROBABILITY *
                strongPullingCiliaModifier * preyRotationModifier;

            // Less cautious and more focused prey are slightly more likely to get into a dangerous situation
            var opportunismPenalty = MathF.Pow(preyOpportunismScore, 1.5f)
                * Constants.AUTO_EVO_MAX_OPPORTUNISM_PENALTY;
            var focusPenalty = MathF.Pow(preyFocusScore, 1.5f)
                * Constants.AUTO_EVO_MAX_FOCUS_PENALTY;
            catchScore *= 1 + opportunismPenalty * (1 + focusPenalty);
            accidentalCatchScore *= 1 + opportunismPenalty * (1 + focusPenalty);
        }

        return catchScore;
    }

    private bool TryGetPredatorCapabilities(Species predatorSpecies, out PredatorCapabilities capabilities)
    {
        // First values necessary to check whether predation is possible at all
        PredationToolsRawScores predatorToolScores;
        var canEngulf = false;

        if (predatorSpecies is MicrobeSpecies microbeSpecies)
        {
            predatorToolScores = GetPredationToolsRawScores(microbeSpecies);
            canEngulf = microbeSpecies.CanEngulf;
        }
        else if (predatorSpecies is MulticellularSpecies multicellularSpecies)
        {
            predatorToolScores = GetPredationToolsRawScores(multicellularSpecies);
            var cellTypes = multicellularSpecies.CellTypes;
            for (var i = 0; i < cellTypes.Count; ++i)
            {
                var cellType = cellTypes[i];
                if (canEngulf)
                    break;

                if (cellType.MembraneType.CanEngulf)
                {
                    foreach (var hex in multicellularSpecies.EditorCells)
                    {
                        var cell = hex.Data;
                        if (cell != null && ReferenceEquals(cell.CellType, cellType))
                        {
                            canEngulf = true;
                            break;
                        }
                    }
                }
            }
        }
        else
        {
            capabilities = default;
            return false;
        }

        capabilities = new PredatorCapabilities(predatorToolScores, canEngulf);
        return true;
    }

    private bool TryCollectPreyPredationData(Species preySpecies, float membraneRigidityHitpointsModifier,
        out PreyPredationData data)
    {
        float smallestPreyHexSize;
        var dissolverEnzyme = Constants.LIPASE_ENZYME;

        var preyHP = 0.0f;
        float preyToxinResistance;
        float preyPhysicalResistance;
        float preyStorageNominal;

        PredationToolsRawScores preyToolScores;
        var preyHasSignallingAgent = false;
        var preyOxygenUsingOrganellesCount = 0.0f;

        var preyHexSize = GetBaseHexSizeForSpecies(preySpecies);
        if (preySpecies is MicrobeSpecies microbePrey)
        {
            preyToolScores = GetPredationToolsRawScores(microbePrey);
            smallestPreyHexSize = preyHexSize;
            dissolverEnzyme = microbePrey.MembraneType.DissolverEnzyme;
            preyStorageNominal = microbePrey.NominalStorageCapacity;

            // uses an HP estimate without taking into account environmental tolerance effect
            preyHP = microbePrey.MembraneType.Hitpoints + microbePrey.MembraneRigidity *
                membraneRigidityHitpointsModifier;

            // Give damage resistance if you have a nucleus (50 % general damage resistance)
            if (!microbePrey.IsBacteria)
                preyHP *= 2;
            preyToxinResistance = microbePrey.MembraneType.ToxinResistance;
            preyPhysicalResistance = microbePrey.MembraneType.PhysicalResistance;

            var preyOrganelles = microbePrey.Organelles.Organelles;
            var preyOrganellesCount = preyOrganelles.Count;
            for (int i = 0; i < preyOrganellesCount; ++i)
            {
                var organelle = preyOrganelles[i];
                if (organelle.Definition.HasSignalingFeature)
                    preyHasSignallingAgent = true;
                if (preyOrganelles[i].Definition.IsOxygenMetabolism)
                    ++preyOxygenUsingOrganellesCount;
            }
        }
        else if (preySpecies is MulticellularSpecies multicellularPrey)
        {
            preyToolScores = GetPredationToolsRawScores(multicellularPrey);
            smallestPreyHexSize = preyHexSize;
            var hasSelectedSmallestPreyCell = false;
            preyStorageNominal = multicellularPrey.StorageCapacities.Nominal;

            var totalToxinResistance = 0.0f;
            var totalPhysicalResistance = 0.0f;
            var cells = multicellularPrey.EditorCells;
            var totalCellCount = cells.Count;

            var cellTypes = multicellularPrey.CellTypes;
            for (var i = 0; i < cellTypes.Count; ++i)
            {
                var cellType = cellTypes[i];

                var cellCount = 0;
                foreach (var hex in multicellularPrey.EditorCells)
                {
                    var cell = hex.Data;
                    if (cell != null && ReferenceEquals(cell.CellType, cellType))
                    {
                        ++cellCount;
                    }
                }

                if (cellCount == 0)
                    continue;

                var cellTypeHP = cellType.MembraneType.Hitpoints + cellType.MembraneRigidity *
                    membraneRigidityHitpointsModifier;
                if (!cellType.IsBacteria)
                    cellTypeHP *= 2;

                preyHP += cellCount * cellTypeHP;

                // for simplicity's sake we are for now taking the smallest size cell in the body
                var cellTypeSize = GetBaseHexSizeForCellType(cellType);
                if (!hasSelectedSmallestPreyCell || cellTypeSize < smallestPreyHexSize)
                {
                    hasSelectedSmallestPreyCell = true;
                    smallestPreyHexSize = cellTypeSize;
                    dissolverEnzyme = cellType.MembraneType.DissolverEnzyme;
                }

                totalToxinResistance += cellCount * cellType.MembraneType.ToxinResistance;
                totalPhysicalResistance += cellCount * cellType.MembraneType.PhysicalResistance;

                var cellTypeOxygenUsingOrganellesCount = 0;
                foreach (var organelle in cellType.Organelles)
                {
                    if (organelle.Definition.HasSignalingFeature)
                        preyHasSignallingAgent = true;
                    if (organelle.Definition.IsOxygenMetabolism)
                        ++cellTypeOxygenUsingOrganellesCount;
                }

                preyOxygenUsingOrganellesCount += cellTypeOxygenUsingOrganellesCount * cellCount;
            }

            preyToxinResistance = totalToxinResistance / totalCellCount;
            preyPhysicalResistance = totalPhysicalResistance / totalCellCount;

            preyOxygenUsingOrganellesCount /= totalCellCount;
        }
        else
        {
            data = default;
            return false;
        }

        data = new PreyPredationData(preyToolScores, preyHexSize, smallestPreyHexSize, dissolverEnzyme, preyHP,
            preyToxinResistance, preyPhysicalResistance, preyStorageNominal, preyHasSignallingAgent,
            preyOxygenUsingOrganellesCount);
        return true;
    }

    private bool TryCollectPredatorPredationData(Species predatorSpecies, Species preySpecies,
        float membraneRigidityHitpointsModifier, bool canEngulf, in PreyPredationData preyData,
        out PredatorPredationData data)
    {
        var predatorHP = 0.0f;
        float predatorToxinResistance;
        float predatorPhysicalResistance;
        float predatorStorageNominal;

        var hasChemoreceptor = false;
        var hasSignallingAgent = false;
        var predatorOxygenUsingOrganellesCount = 0.0f;
        var enzymesScore = 0.0f;

        var predatorHexSize = GetBaseHexSizeForSpecies(predatorSpecies);
        if (predatorSpecies is MicrobeSpecies microbePredator)
        {
            // TODO: If these two methods were combined it might result in better performance with needing just
            // one dictionary lookup
            predatorHP = microbePredator.MembraneType.Hitpoints + microbePredator.MembraneRigidity *
                membraneRigidityHitpointsModifier;

            // Give damage resistance if you have a nucleus (50 % general damage resistance)
            if (!microbePredator.IsBacteria)
                predatorHP *= 2;
            predatorToxinResistance = microbePredator.MembraneType.ToxinResistance;
            predatorPhysicalResistance = microbePredator.MembraneType.PhysicalResistance;

            predatorStorageNominal = microbePredator.NominalStorageCapacity;

            var organelles = microbePredator.Organelles.Organelles;
            int count = organelles.Count;
            for (int i = 0; i < count; ++i)
            {
                var organelle = organelles[i];
                if (organelle.Definition.HasChemoreceptorComponent &&
                    organelle.GetActiveTargetSpecies() is { } targetSpecies &&
                    ResolveSpecies(targetSpecies).ID == preySpecies.ID)
                {
                    hasChemoreceptor = true;
                }

                if (organelle.Definition.HasSignalingFeature)
                    hasSignallingAgent = true;
                if (organelles[i].Definition.IsOxygenMetabolism)
                    ++predatorOxygenUsingOrganellesCount;
            }

            if (canEngulf && predatorHexSize >= preyData.SmallestHexSize * Constants.ENGULF_SIZE_RATIO_REQ)
            {
                enzymesScore = GetEnzymesScore(microbePredator, preyData.DissolverEnzyme,
                    microbePredator.CellTypeSpecializationBonus);
            }
        }
        else if (predatorSpecies is MulticellularSpecies multicellularPredator)
        {
            predatorStorageNominal = multicellularPredator.StorageCapacities.Nominal;

            var totalToxinResistance = 0.0f;
            var totalPhysicalResistance = 0.0f;
            var cells = multicellularPredator.EditorCells;
            var totalCellCount = cells.Count;
            var sizePenalty = multicellularPredator.CalculateSizePenaltyMultiplier();

            // TODO: using modifiable cell types here for enzyme calculations
            var cellTypes = multicellularPredator.ModifiableCellTypes;
            for (var i = 0; i < cellTypes.Count; ++i)
            {
                var cellType = cellTypes[i];

                var cellCount = 0;
                var cellTypeHexSize = GetBaseHexSizeForCellType(cellType);

                var cellTypeSpecializationBonus = cellType.CellTypeSpecializationBonus;

                foreach (var hex in cells)
                {
                    var cell = hex.Data;
                    if (cell != null && ReferenceEquals(cell.CellType, cellType))
                    {
                        ++cellCount;
                        if (cellType.MembraneType.CanEngulf &&
                            cellTypeHexSize >= preyData.SmallestHexSize * Constants.ENGULF_SIZE_RATIO_REQ)
                        {
                            var cellEnzymesScore = GetEnzymesScore(cellType, preyData.DissolverEnzyme,
                                CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell,
                                    cellTypeSpecializationBonus, cells, sizePenalty));
                            enzymesScore = Math.Max(cellEnzymesScore, enzymesScore);
                        }
                    }
                }

                if (cellCount == 0)
                    continue;

                var cellTypeHP = cellType.MembraneType.Hitpoints + cellType.MembraneRigidity *
                    membraneRigidityHitpointsModifier;
                if (!cellType.IsBacteria)
                    cellTypeHP *= 2;

                predatorHP += cellCount * cellTypeHP;
                totalToxinResistance += cellCount * cellType.MembraneType.ToxinResistance;
                totalPhysicalResistance += cellCount * cellType.MembraneType.PhysicalResistance;

                var cellTypeOxygenUsingOrganellesCount = 0;
                foreach (var organelle in cellType.Organelles)
                {
                    if (organelle.Definition.HasChemoreceptorComponent &&
                        organelle.GetActiveTargetSpecies() is { } targetSpecies &&
                        ResolveSpecies(targetSpecies).ID == preySpecies.ID)
                    {
                        hasChemoreceptor = true;
                    }

                    if (organelle.Definition.HasSignalingFeature)
                        hasSignallingAgent = true;
                    if (organelle.Definition.IsOxygenMetabolism)
                        ++cellTypeOxygenUsingOrganellesCount;
                }

                predatorOxygenUsingOrganellesCount += cellTypeOxygenUsingOrganellesCount * cellCount;
            }

            predatorToxinResistance = totalToxinResistance / totalCellCount;
            predatorPhysicalResistance = totalPhysicalResistance / totalCellCount;

            predatorOxygenUsingOrganellesCount /= totalCellCount;
        }
        else
        {
            data = default;
            return false;
        }

        data = new PredatorPredationData(predatorHexSize, predatorHP, predatorToxinResistance,
            predatorPhysicalResistance, predatorStorageNominal, hasChemoreceptor, hasSignallingAgent,
            predatorOxygenUsingOrganellesCount, enzymesScore);
        return true;
    }

    /// <summary>
    ///   Calculates cos of the angle between the organelle and vertical axis
    /// </summary>
    private float CalculateAngleMultiplier(IReadOnlyOrganelleTemplate organelle, bool front)
    {
        // The direction the organelle points outwards from the cell, this also handles organelles at the cell origin
        // by using their rotation
        var outwardDirection = -CellPropertiesHelpers
            .CalculateExternalOrganelleDirectionToMiddle(organelle.Position, organelle.Orientation).Normalized();

        Vector3 downVector = front ? new Vector3(0, 0, -1) : new Vector3(0, 0, 1);
        float angleCos = outwardDirection.Dot(downVector);

        // If degrees are higher than 40, then return 0
        return angleCos >= 0.75 ? angleCos : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetSpeciesCacheKey(Species species)
    {
        // Apparently, rather than a custom implementation of a hash combine, just using the one cache-method that
        // is present is better
        var knownCache = species.AutoEvoAttemptCache;

        if (knownCache != 0)
            return knownCache;

        // Assume everything that doesn't have a key set will be a long-lived object with a persistent hash code
        // return species.GetHashCode();
        // return RuntimeHelpers.GetHashCode(species);

        // Apparently the above is still quite bad for conflicts when not keeping the instances, so we need to do some
        // stuff here
        unchecked
        {
            var hash = RuntimeHelpers.GetHashCode(species);
            hash = HashCode.Combine(hash, species.Epithet.GetHashCode() * 6686041);

            if (hash < 40000 && hash >= 0)
                GD.Print("Got a low hash: " + hash + $"\t {species}");
            return hash;
        }

        // This is the variant that still causes cache conflicts
        /*unchecked
        {
            var rawHash = species.GetHashCode();
            rawHash *= 6686041;
            rawHash += species.AutoEvoAttemptCache;

            rawHash = int.RotateLeft(rawHash, 7);

            rawHash += species.ID.GetHashCode();
            rawHash *= 8144639;
            return rawHash;
        }*/
    }

#if CHECK_HASH_CODE_REUSED_INSTANCES
    private void CheckSpecies(MicrobeSpecies species)
    {
        var visual = species.GetVisualHashCode();

        var key = GetSpeciesCacheKey(species);

        if (!microbeHashCheckValues.TryGetValue(key, out var existing))
        {
#if CHECK_CACHE_STORE_INSTANCES
            microbeHashCheckValues[key] = species;
#else
            microbeHashCheckValues[key] = visual;
#endif
            return;
        }

        // Species has been modified, which is not optimal but technically not a fault of the cache
#if CHECK_CACHE_STORE_INSTANCES
        if (species == existing)
            return;
#endif

#if CHECK_CACHE_STORE_INSTANCES
        var visualHash = existing.GetVisualHashCode();
        var oldKey = GetSpeciesCacheKey(existing);

        if (visualHash != visual)
#else
        if (existing != visual)
#endif
        {
            GD.PrintErr($"Hash code reused for different species. Key: {key}, Visual: {visual}, Existing: {existing}");
        }

#if CHECK_CACHE_STORE_INSTANCES
        if (oldKey == key)
        {
            GD.PrintErr($"Hash code reused for different species. Key: {key}, Existing: {existing}");
        }

        microbeHashCheckValues[key] = species;
#else
        microbeHashCheckValues[key] = visual;
#endif
    }
#endif

    // helper for GetPredationToolsRawScores
    public readonly record struct PredationToolsRawScores(float PilusScore,
        float InjectisomeScore,
        float DefensivePilusScore,
        float DefensiveInjectisomeScore,
        float AverageToxicity,
        float OxytoxyScore,
        float CytotoxinScore,
        float MacrolideScore,
        float ChannelInhibitorScore,
        float OxygenMetabolismInhibitorScore,
        float SlimeJetScore,
        float MucocystsScore,
        float PullingCiliaModifier);

    private readonly record struct ToxinToolScores(float Oxytoxy,
        float Cytotoxin,
        float Macrolide,
        float ChannelInhibitor,
        float OxygenMetabolismInhibitor)
    {
        public ToxinToolScores Add(in ToxinToolScores other)
        {
            return new ToxinToolScores(Oxytoxy + other.Oxytoxy, Cytotoxin + other.Cytotoxin,
                Macrolide + other.Macrolide, ChannelInhibitor + other.ChannelInhibitor,
                OxygenMetabolismInhibitor + other.OxygenMetabolismInhibitor);
        }

        public ToxinToolScores WithSpecialization(float specialization)
        {
            return new ToxinToolScores(Oxytoxy * specialization, Cytotoxin * specialization, Macrolide * specialization,
                ChannelInhibitor * specialization, OxygenMetabolismInhibitor * specialization);
        }

        public ToxinToolScores WithUpgradeBonus()
        {
            const float bonus = Constants.AUTO_EVO_ARTIFICIAL_UPGRADE_BONUS;
            return new ToxinToolScores(Oxytoxy * bonus, Cytotoxin, Macrolide * bonus, ChannelInhibitor * bonus,
                OxygenMetabolismInhibitor * bonus);
        }
    }

    private readonly record struct PilusToolCounts(float Pilus,
        float Injectisome,
        float DefensivePilus,
        float DefensiveInjectisome);

    private readonly record struct PilusToolScores(float Pilus,
        float Injectisome,
        float DefensivePilus,
        float DefensiveInjectisome);

    private readonly record struct PredatorCapabilities(PredationToolsRawScores ToolScores, bool CanEngulf);

    private readonly record struct PreyPredationData(PredationToolsRawScores ToolScores,
        float HexSize,
        float SmallestHexSize,
        string DissolverEnzyme,
        float Hitpoints,
        float ToxinResistance,
        float PhysicalResistance,
        float StorageNominal,
        bool HasSignallingAgent,
        float OxygenUsingOrganellesCount);

    private readonly record struct PredatorPredationData(float HexSize,
        float Hitpoints,
        float ToxinResistance,
        float PhysicalResistance,
        float StorageNominal,
        bool HasChemoreceptor,
        bool HasSignallingAgent,
        float OxygenUsingOrganellesCount,
        float EnzymesScore);

    private record struct ToxinProcessAccumulator
    {
        private int typeMask;

        public int ProcessCount { get; private set; }
        public float TotalToxicity { get; private set; }

        public readonly int TypeCount => int.PopCount(typeMask);

        /// <summary>
        ///   Auto-Evo averages by toxin-producing process to approximate the toxin vacuole average used when firing.
        /// </summary>
        public readonly float AverageToxicity => ProcessCount > 0 ? TotalToxicity / ProcessCount : 0;

        public void Record(IReadOnlyOrganelleTemplate organelle)
        {
            var type = organelle.GetActiveToxin();
            if ((uint)type <= (uint)ToxinType.OxygenMetabolismInhibitor)
                typeMask |= 1 << (int)type;

            TotalToxicity += organelle.GetActiveToxicity();
            ++ProcessCount;
        }

        public readonly bool HasType(ToxinType type)
        {
            return (typeMask & (1 << (int)type)) != 0;
        }
    }

    /// <summary>
    ///   Accumulates the digestion score for one cell.
    /// </summary>
    private record struct EnzymeScoreAccumulator
    {
#if DEBUG
        private readonly string dissolverEnzyme;
#endif

        private bool isMembraneDigestible;
        private float score;

        public EnzymeScoreAccumulator(string dissolverEnzyme)
        {
#if DEBUG
            this.dissolverEnzyme = dissolverEnzyme;
#endif

            // Lipase provides base digestion even without any organelles.
            isMembraneDigestible = dissolverEnzyme == Constants.LIPASE_ENZYME;
            score = isMembraneDigestible ? Constants.AUTO_EVO_BASE_DIGESTION_SCORE : 0.0f;
        }

        /// <summary>
        ///   Adds the digestion score contributed by one organelle.
        /// </summary>
        /// <param name="enzyme">
        ///   The active enzyme must match the dissolver enzyme name supplied to the constructor.
        ///   Pass null if the organelle has no matching active enzyme.
        /// </param>
        public void Add(Enzyme? enzyme)
        {
            if (enzyme == null)
                return;

#if DEBUG
            if (enzyme.InternalName != dissolverEnzyme)
            {
                throw new ArgumentException($"Expected '{dissolverEnzyme}' but received '{enzyme.InternalName}'",
                    nameof(enzyme));
            }
#endif

            isMembraneDigestible = true;

            // A missing score would silently disable the enzyme in auto-evo.
            ref var individualScore =
                ref CollectionsMarshal.GetValueRefOrNullRef(Constants.AutoEvoLysosomeEnzymesScores,
                    enzyme.InternalName);
            if (Unsafe.IsNullRef(ref individualScore))
                throw new InvalidOperationException($"Missing {nameof(enzyme)} score for: {enzyme.InternalName}");

            score += individualScore;
        }

        public readonly float GetScore(float specializationBonus)
        {
            return isMembraneDigestible ? score * specializationBonus : 0.0f;
        }
    }
}
