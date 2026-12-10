#if DEBUG
#define CHECK_USED_STATISTICS
#endif

namespace Systems;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Arch.Core;
using Arch.Core.Extensions;
using Arch.System;
using AutoEvo;
using Components;
using Godot;
using World = Arch.Core.World;

/// <summary>
///   Runs biological processes on entities
/// </summary>
/// <remarks>
///   <para>
///     This is marked as writing to the processes due to <see cref="BioProcesses.ProcessStatistics"/>
///   </para>
/// </remarks>
/// <remarks>
///   <para>
///     Marked as being on the main thread as that's a limitation of Arch ECS parallel processing.
///   </para>
/// </remarks>
[RunsAfter(typeof(CompoundAbsorptionSystem))]
[RunsBefore(typeof(OsmoregulationAndHealingSystem))]
[RunsBefore(typeof(MicrobeMovementSystem))]
[ReadsComponent(typeof(MicrobeEnvironmentalEffects))]
[RunsOnMainThread]
[RuntimeCost(26)]
public partial class ProcessSystem : BaseSystem<World, float>
{
#if CHECK_USED_STATISTICS
    private readonly List<ProcessStatistics> usedStatistics = new();
#endif

    private BiomeConditions? biome;

    public ProcessSystem(World world) : base(world)
    {
    }

    /// <summary>
    ///   Creates a process list to send to <see cref="BioProcesses"/> from a given list of existing organelles
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This takes in an existing list to avoid allocations as much as possible. It is more efficient to clear the
    ///     list if it is used for unrelated cells before calling this method.
    ///   </para>
    /// </remarks>
    public static void ComputeActiveProcessList(IReadOnlyList<IReadOnlyPositionedOrganelle> organelles,
        [NotNull] ref List<TweakedProcess>? result)
    {
        result ??= new List<TweakedProcess>();

        int count = organelles.Count;
        for (int i = 0; i < count; ++i)
        {
            MergeProcessLists(result, GetOrganelleProcesses(organelles[i]));
        }

        // Remove unmarked processes so that old processes aren't kept around
        // Also unmarks marked processes
        int writeIndex = 0;

        for (int readIndex = 0; readIndex < result.Count; ++readIndex)
        {
            if (result[readIndex].Marked)
            {
                var process = result[readIndex];
                process.Marked = false;
                result[writeIndex++] = process;
            }
        }

        // This if is not strictly necessary as RemoveRange works with also 0 items
        if (writeIndex < result.Count)
            result.RemoveRange(writeIndex, result.Count - writeIndex);
    }

    /// <summary>
    ///   Gets the processes an organelle runs. Organelle upgrades can change the processes of an organelle, so this
    ///   should be used instead of directly accessing <see cref="OrganelleDefinition.RunnableProcesses"/> when the
    ///   organelle's upgrades are known.
    /// </summary>
    /// <returns>The processes, the returned list must not be modified</returns>
    public static List<TweakedProcess> GetOrganelleProcesses(IReadOnlyPositionedOrganelle organelle)
    {
        if (organelle.Upgrades != null)
        {
            var upgraded = organelle.Definition.GetUpgradeProcesses(organelle.Upgrades);
            if (upgraded != null)
                return upgraded;
        }

        return organelle.Definition.RunnableProcesses;
    }

    /// <summary>
    ///   Merges <paramref name="toAdd"/> into <paramref name="result"/>. <paramref name="toAdd"/> is unaffected.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Does a linear scan for duplicate processes (merging them).
    ///     Might need to be updated to use a map provided by a parameter if the current algorithm is too slow.
    ///   </para>
    /// </remarks>
    public static void MergeProcessLists(List<TweakedProcess> result, List<TweakedProcess> toAdd)
    {
        // Pre-allocate size
        if (result.Capacity - result.Count < toAdd.Count)
            result.Capacity += toAdd.Count;

        int processCount = toAdd.Count;

        // TODO: auto-evo spends quite a bit of time combining data here, so some smarter algorithm would be nice
        for (int i = 0; i < processCount; ++i)
        {
            var process = toAdd[i];
            var processKey = process.Process;

            bool added = false;

            // Try to add to an existing result first
            int resultCount = result.Count;
            for (int j = 0; j < resultCount; ++j)
            {
                if (result[j].Process == processKey)
                {
                    var replacedEntry = result[j];

                    if (!replacedEntry.Marked)
                    {
                        // Added to an entry that is kept for keeping a consistent speed multiplier but isn't yet
                        // considered to be a real result entry.
                        // To keep consistent ordering no matter what the old data is, we need to move the current
                        // item to be in place of the first non-marked item
                        for (int l = 0; l < j; ++l)
                        {
                            if (!result[l].Marked)
                            {
                                // Swap positions of the data, as we will write to the k index (that is updated),
                                // we need to only write the moving away data to perform the swap
                                result[j] = result[l];
                                j = l;
                                break;
                            }
                        }

                        // Add without copying the base rate as that is outdated data we don't want to add to
                        result[j] = new TweakedProcess(processKey, process.Rate)
                        {
                            SpeedMultiplier = replacedEntry.SpeedMultiplier,
                            Marked = true,
                        };
                    }
                    else
                    {
                        // Add to the existing rate. As TweakedProcess is a struct, this doesn't allocate memory
                        result[j] = new TweakedProcess(processKey, process.Rate + replacedEntry.Rate)
                        {
                            SpeedMultiplier = replacedEntry.SpeedMultiplier,
                            Marked = true,
                        };
                    }

                    added = true;
                    break;
                }
            }

            if (added)
                continue;

            // If not found, then create a new result
            result.Add(new TweakedProcess(processKey, process.Rate)
            {
                Marked = true,
            });
        }
    }

    /// <summary>
    ///   Computes the process efficiency numbers for given organelles given the active biome data.
    ///   <see cref="amountType"/> specifies how changes during an in-game day are taken into account.
    /// </summary>
    public static Dictionary<string, OrganelleEfficiency> ComputeOrganelleProcessEfficiencies(
        IEnumerable<OrganelleDefinition> organelles, BiomeConditions biome,
        ResolvedMicrobeTolerances environmentTolerances, float specializationFactor, CompoundAmountType amountType)
    {
        if (specializationFactor <= 0)
            throw new ArgumentException("Specialization factor must be positive", nameof(specializationFactor));

        var result = new Dictionary<string, OrganelleEfficiency>();

        var speedModifier = environmentTolerances.ProcessSpeedModifier * specializationFactor;

        foreach (var organelle in organelles)
        {
            var info = new OrganelleEfficiency(organelle);

            foreach (var process in organelle.RunnableProcesses)
            {
                info.Processes.Add(CalculateProcessMaximumSpeed(process, speedModifier, biome, amountType, false));
            }

            result[organelle.InternalName] = info;
        }

        return result;
    }

    /// <summary>
    ///   Computes the simple energy balance for the given organelles in biome.
    ///   This version is currently used for Microbe Species.
    /// </summary>
    /// <param name="organelles">The organelles to compute the balance with</param>
    /// <param name="biome">The conditions the organelles are simulated in</param>
    /// <param name="environmentTolerances">Environmental tolerances that affect the processes</param>
    /// <param name="totalSpecializationBonus">
    ///   Cell type specialization factor (1 is default). This should include any adjacency bonuses when relevant.
    ///   (cells in a multicellular species)
    /// </param>
    /// <param name="membrane">The membrane type to adjust the energy balance with</param>
    /// <param name="onlyMovementInDirection">
    ///   Only movement organelles that can move in this (cell origin relative) direction are calculated. Other
    ///   movement organelles are assumed to be inactive in the balance calculation.
    /// </param>
    /// <param name="includeMovementCost">
    ///   Only when true are movement-related energy costs included in the calculation. When false base movement data
    ///   is provided, but it is not taken into account in the sums, but total movement cost is not calculated. If that
    ///   is required, then include movement cost parameter should be set to true, and from the result the variables
    ///   giving balance without movement should be used as an alternative to setting this false.
    /// </param>
    /// <param name="isPlayerSpecies">Whether this microbe is a member of the player's species</param>
    /// <param name="worldSettings">The world generation settings for this game</param>
    /// <param name="amountType">Specifies how changes during an in-game day are taken into account</param>
    /// <param name="supplyLimits">
    ///   Limits for processes using compounds the organism produces itself. Should be calculated with the same
    ///   <paramref name="amountType"/>. If null all process inputs need to be present in the biome.
    /// </param>
    /// <param name="cache">Auto-Evo Cache for speeding up the function</param>
    /// <param name="result">
    ///   The resulting energy balance.
    /// </param>
    public static void ComputeEnergyBalanceSimple(IReadOnlyList<OrganelleTemplate> organelles,
        IBiomeConditions biome, in ResolvedMicrobeTolerances environmentTolerances, float totalSpecializationBonus,
        MembraneType membrane, Vector3 onlyMovementInDirection,
        bool includeMovementCost, bool isPlayerSpecies, WorldGenerationSettings worldSettings,
        CompoundAmountType amountType, SelfSupplyLimits? supplyLimits, SimulationCache? cache,
        EnergyBalanceInfoSimple result)
    {
#if DEBUG
        if (result is EnergyBalanceInfoFull)
        {
            if (Debugger.IsAttached)
                Debugger.Break();

            throw new ArgumentException("Call the full result variant when you have a full result object " +
                "(otherwise it won't be filled correctly)");
        }
#endif

        CalculateSimplePartOfEnergyBalance(organelles, biome, environmentTolerances, totalSpecializationBonus, membrane,
            onlyMovementInDirection, includeMovementCost, isPlayerSpecies, worldSettings, amountType, supplyLimits,
            cache, result);
    }

    /// <summary>
    ///   Computes the simple energy balance for the given organelles in biome.
    ///   This version is currently used for cell types in a multicellular species.
    /// </summary>
    /// <param name="organelles">The organelles to compute the balance with</param>
    /// <param name="biome">The conditions the organelles are simulated in</param>
    /// <param name="environmentTolerances">Environmental tolerances that affect the processes</param>
    /// <param name="totalSpecializationBonus">
    ///   Cell type specialization factor (1 is default). This should include any adjacency bonuses when relevant.
    ///   (cells in a multicellular species)
    /// </param>
    /// <param name="membrane">The membrane type to adjust the energy balance with</param>
    /// <param name="onlyMovementInDirection">
    ///   Only movement organelles that can move in this (cell origin relative) direction are calculated. Other
    ///   movement organelles are assumed to be inactive in the balance calculation.
    /// </param>
    /// <param name="includeMovementCost">
    ///   Only when true are movement-related energy costs included in the calculation. When false base movement data
    ///   is provided, but it is not taken into account in the sums, but total movement cost is not calculated. If that
    ///   is required, then include movement cost parameter should be set to true, and from the result the variables
    ///   giving balance without movement should be used as an alternative to setting this false.
    /// </param>
    /// <param name="isPlayerSpecies">Whether this microbe is a member of the player's species</param>
    /// <param name="worldSettings">The world generation settings for this game</param>
    /// <param name="amountType">Specifies how changes during an in-game day are taken into account</param>
    /// <param name="supplyLimits">
    ///   Limits for processes using compounds the organism produces itself. Should be calculated with the same
    ///   <paramref name="amountType"/>. If null all process inputs need to be present in the biome.
    /// </param>
    /// <param name="cache">Auto-Evo Cache for speeding up the function</param>
    /// <param name="result">
    ///   The resulting energy balance.
    /// </param>
    public static void ComputeEnergyBalanceSimple(IReadOnlyCollection<IReadOnlyOrganelleTemplate> organelles,
        IBiomeConditions biome, in ResolvedMicrobeTolerances environmentTolerances, float totalSpecializationBonus,
        MembraneType membrane, Vector3 onlyMovementInDirection,
        bool includeMovementCost, bool isPlayerSpecies, WorldGenerationSettings worldSettings,
        CompoundAmountType amountType, SelfSupplyLimits? supplyLimits, SimulationCache? cache,
        EnergyBalanceInfoSimple result)
    {
#if DEBUG
        if (result is EnergyBalanceInfoFull)
        {
            if (Debugger.IsAttached)
                Debugger.Break();

            throw new ArgumentException("Call the full result variant when you have a full result object " +
                "(otherwise it won't be filled correctly)");
        }
#endif

        CalculateSimplePartOfEnergyBalance(organelles, biome, environmentTolerances, totalSpecializationBonus, membrane,
            onlyMovementInDirection, includeMovementCost, isPlayerSpecies, worldSettings, amountType, supplyLimits,
            cache, result);
    }

    /// <summary>
    ///   Computes the full energy balance for the given organelles in biome
    /// </summary>
    /// <param name="organelles">The organelles to compute the balance with</param>
    /// <param name="biome">The conditions the organelles are simulated in</param>
    /// <param name="environmentTolerances">Environmental tolerances that affect this</param>
    /// <param name="specializationFactor">Cell type specialization factor (1 is default)</param>
    /// <param name="membrane">The membrane type to adjust the energy balance with</param>
    /// <param name="onlyMovementInDirection">
    ///   Only movement organelles that can move in this (cell origin relative) direction are calculated. Other
    ///   movement organelles are assumed to be inactive in the balance calculation.
    /// </param>
    /// <param name="includeMovementCost">
    ///   Only when true are movement-related energy costs included in the calculation. When false base movement data
    ///   is provided, but it is not taken into account in the sums, but total movement cost is not calculated. If that
    ///   is required, then include movement cost parameter should be set to true, and from the result, the variables
    ///   giving balance without movement should be used as an alternative to setting this false.
    /// </param>
    /// <param name="isPlayerSpecies">Whether this microbe is a member of the player's species</param>
    /// <param name="worldSettings">The world generation settings for this game</param>
    /// <param name="amountType">Specifies how changes during an in-game day are taken into account</param>
    /// <param name="supplyLimits">
    ///   Limits for processes using compounds the organism produces itself. Should be calculated with the same
    ///   <paramref name="amountType"/>. If null all process inputs need to be present in the biome.
    /// </param>
    /// <param name="cache">Auto-Evo Cache for speeding up the function</param>
    /// <param name="result">The resulting energy balance.</param>
    public static void ComputeEnergyBalanceFull(IReadOnlyList<OrganelleTemplate> organelles,
        IBiomeConditions biome, ResolvedMicrobeTolerances environmentTolerances, float specializationFactor,
        MembraneType membrane, Vector3 onlyMovementInDirection,
        bool includeMovementCost, bool isPlayerSpecies, WorldGenerationSettings worldSettings,
        CompoundAmountType amountType, SelfSupplyLimits? supplyLimits, SimulationCache? cache,
        EnergyBalanceInfoFull result)
    {
        CalculateSimplePartOfEnergyBalance(organelles, biome, environmentTolerances, specializationFactor, membrane,
            onlyMovementInDirection, includeMovementCost, isPlayerSpecies, worldSettings, amountType, supplyLimits,
            cache, result);

        var energyCostMultiplier = 1.0f;
        if (isPlayerSpecies)
            energyCostMultiplier = worldSettings.EnergyCostMultiplier;

        // Once simple balance is calculated, we add the extra info on top, this approach loops the organelles twice
        // but reduces code duplication

        int organelleCount = organelles.Count;
        for (int i = 0; i < organelleCount; ++i)
        {
            var organelle = organelles[i];

            AddOrganelleATPTracking(organelle, biome, environmentTolerances, specializationFactor, amountType,
                supplyLimits, cache, result);

            // Take special cell components that take energy into account
            if (TryGetMovementCostForOrganelle(includeMovementCost, organelle, onlyMovementInDirection,
                    out var flagellumCost, out var actomyosinCost, out var axonCost))
            {
                result.AddConsumption(organelle.Definition.InternalName, (flagellumCost + actomyosinCost +
                    axonCost) * energyCostMultiplier);
            }

            if (includeMovementCost && organelle.Definition.HasCiliaComponent)
            {
                var amount = Constants.CILIA_ENERGY_COST;
                result.AddConsumption(organelle.Definition.InternalName, amount * energyCostMultiplier);
            }
        }

        // Movement and osmoregulation are calculated as totals already, so these aren't added up,
        // but rather they replace any previously added value.
        // The movement and osmoregulation values are copied into the consumption breakdown here.
        // These don't use the usual add method as these values are already included in the totals,
        // so using that would lead to double counting.
        if (includeMovementCost)
        {
            result.Consumption["baseMovement"] = result.BaseMovement;
        }

        result.Consumption["osmoregulation"] = result.Osmoregulation;

        result.SpecializationFactor = specializationFactor;
    }

    /// <summary>
    ///   Computes the compound balances for the given organelle list in a patch and at a given time during the day (or
    ///   using longer timespan values)
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Assumes that all processes run at maximum speed but only if input compounds are present in
    ///     <see cref="biome"/> when <see cref="requireInputCompoundsInBiome"/> is true. If false processes can be
    ///     assumed to run at normal speed even without the input compounds being present in the given biome.
    ///     When required input compounds are checked, <paramref name="supplyLimits"/> (if not null) allows processes
    ///     to run with inputs the organism produces itself.
    ///   </para>
    /// </remarks>
    public static void ComputeCompoundBalance(IEnumerable<IReadOnlyPositionedOrganelle> organelles,
        IBiomeConditions biome, ResolvedMicrobeTolerances environmentTolerances, float specializationFactor,
        CompoundAmountType amountType, bool requireInputCompoundsInBiome, SelfSupplyLimits? supplyLimits,
        Dictionary<Compound, CompoundBalance> result)
    {
        if (specializationFactor <= 0)
            throw new ArgumentException("Specialization factor must be positive", nameof(specializationFactor));

        void MakeSureResultExists(Compound compound)
        {
            if (!result.ContainsKey(compound))
            {
                result[compound] = new CompoundBalance();
            }
        }

        float speedModifier = environmentTolerances.ProcessSpeedModifier * specializationFactor;

        foreach (var organelle in organelles)
        {
            var organelleName = organelle.Definition.InternalName;

            foreach (var process in GetOrganelleProcesses(organelle))
            {
                var speedAdjusted = requireInputCompoundsInBiome ?
                    CalculateProcessMaximumSpeed(process, speedModifier, biome, amountType, supplyLimits) :
                    CalculateProcessMaximumSpeed(process, speedModifier, biome, amountType, false);

                foreach (var input in speedAdjusted.Inputs)
                {
                    MakeSureResultExists(input.Key);
                    result[input.Key].AddConsumption(organelleName, input.Value);
                }

                foreach (var output in speedAdjusted.Outputs)
                {
                    MakeSureResultExists(output.Key);
                    result[output.Key].AddProduction(organelleName, output.Value);
                }
            }
        }
    }

    /// <summary>
    ///   Calculates what input compounds are needed for each output compound. The key in the result is the output
    ///   compound. This does not clear the result before running to allow chaining!
    /// </summary>
    public static void CalculateInputCompoundsNeededForOutputs(IReadOnlyList<OrganelleTemplate> organelles,
        IBiomeConditions biome, ResolvedMicrobeTolerances environmentTolerances, float specializationFactor,
        CompoundAmountType amountType, bool requireInputCompoundsInBiome, SelfSupplyLimits? supplyLimits,
        Dictionary<Compound, List<Compound>> result)
    {
        if (specializationFactor <= 0)
            throw new ArgumentException("Specialization factor must be positive", nameof(specializationFactor));

        float speedModifier = environmentTolerances.ProcessSpeedModifier * specializationFactor;

        var count = organelles.Count;
        for (int i = 0; i < count; ++i)
        {
            foreach (var process in GetOrganelleProcesses(organelles[i]))
            {
                var speedAdjusted = requireInputCompoundsInBiome ?
                    CalculateProcessMaximumSpeed(process, speedModifier, biome, amountType, supplyLimits) :
                    CalculateProcessMaximumSpeed(process, speedModifier, biome, amountType, false);

                if (speedAdjusted.CurrentSpeed <= MathUtils.EPSILON)
                    continue;

                foreach (var output in speedAdjusted.Outputs)
                {
                    if (!result.TryGetValue(output.Key, out var list))
                    {
                        list = new List<Compound>();
                        result[output.Key] = list;
                    }

                    foreach (var input in speedAdjusted.Inputs)
                    {
                        if (!list.Contains(input.Key))
                        {
                            list.Add(input.Key);
                        }
                    }

                    // And we also need to add environmental inputs to properly detect varying
                    foreach (var input in speedAdjusted.EnvironmentalInputs)
                    {
                        if (!list.Contains(input.Key))
                        {
                            list.Add(input.Key);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    ///   Computes the compound balances for the given organelle list in a patch and at a given time during the day (or
    ///   using longer timespan values)
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Assumes that the cell produces at most as much ATP as it consumes (but can only run processes that have
    ///     input compounds present in <see cref="biome"/> or that are self-supplied according to
    ///     <paramref name="supplyLimits"/>)
    ///   </para>
    /// </remarks>
    public static void ComputeCompoundBalanceAtEquilibrium(IEnumerable<IReadOnlyPositionedOrganelle> organelles,
        IBiomeConditions biome, ResolvedMicrobeTolerances environmentTolerances, float specializationFactor,
        CompoundAmountType amountType, SelfSupplyLimits? supplyLimits, EnergyBalanceInfoSimple energyBalance,
        Dictionary<Compound, CompoundBalance> result)
    {
        if (specializationFactor <= 0)
            throw new ArgumentException("Specialization factor must be positive", nameof(specializationFactor));

        void MakeSureResultExists(Compound compound)
        {
            if (!result.ContainsKey(compound))
            {
                result[compound] = new CompoundBalance();
            }
        }

        float consumptionProductionRatio = energyBalance.TotalConsumption / energyBalance.TotalProduction;
        float speedModifier = environmentTolerances.ProcessSpeedModifier * specializationFactor;

        foreach (var organelle in organelles)
        {
            var organelleName = organelle.Definition.InternalName;

            foreach (var process in GetOrganelleProcesses(organelle))
            {
                var speedAdjusted =
                    CalculateProcessMaximumSpeed(process, speedModifier, biome, amountType, supplyLimits);

                // If the cell produces more ATP than it needs, its ATP producing processes need to be toned down
                bool useRatio = speedAdjusted.WritableOutputs.ContainsKey(Compound.ATP)
                    && consumptionProductionRatio < 1.0f;

                foreach (var input in speedAdjusted.Inputs)
                {
                    if (input.Key == Compound.ATP)
                        continue;

                    float amount = input.Value;

                    if (useRatio)
                        amount *= consumptionProductionRatio;

                    MakeSureResultExists(input.Key);
                    result[input.Key].AddConsumption(organelleName, amount);
                }

                foreach (var output in speedAdjusted.Outputs)
                {
                    if (output.Key == Compound.ATP)
                        continue;

                    float amount = output.Value;

                    if (useRatio)
                        amount *= consumptionProductionRatio;

                    MakeSureResultExists(output.Key);
                    result[output.Key].AddProduction(organelleName, amount);
                }
            }
        }
    }

    /// <summary>
    ///   Calculates into the balances how long it takes for each compound type to be filled
    /// </summary>
    /// <returns>The value of <see cref="balancesToSupplement"/> supplemented with the fill times</returns>
    public static Dictionary<Compound, CompoundBalance> ComputeCompoundFillTimes(
        Dictionary<Compound, CompoundBalance> balancesToSupplement,
        float nominalCapacity, Dictionary<Compound, float> specificCapacities)
    {
        foreach (var entry in balancesToSupplement)
        {
            // TODO: should this calculate negative balance "drain" times?
            var balance = entry.Value;
            if (balance.Balance <= 0)
                continue;

            var capacity = specificCapacities.GetValueOrDefault(entry.Key, nominalCapacity);

            balance.FillTime = capacity / balance.Balance;
        }

        return balancesToSupplement;
    }

    /// <summary>
    ///   Calculates ATP balance from processes with the given organelle in the given <see cref="biome"/> (so only
    ///   processes with input compounds present in the biome or self-supplied according to
    ///   <paramref name="supplyLimits"/> can run)
    /// </summary>
    public static (float Production, float Consumption) CalculateOrganelleProcessATPBalance(
        IReadOnlyOrganelleTemplate organelle, IBiomeConditions biome, CompoundAmountType amountType,
        float speedModifier, SelfSupplyLimits? supplyLimits, SimulationCache? cache)
    {
        float processATPProduction = 0.0f;
        float processATPConsumption = 0.0f;

        foreach (var process in GetOrganelleProcesses(organelle))
        {
            ProcessSpeedInformation processData;
            if (cache != null && amountType == CompoundAmountType.Average)
            {
                processData = cache.GetProcessMaximumSpeed(process, speedModifier, biome, supplyLimits);
            }
            else
            {
                processData = CalculateProcessMaximumSpeed(process, speedModifier, biome, amountType, supplyLimits);
            }

            var amount = processData.ATPConsumption;
            if (amount > 0)
                processATPConsumption += amount;

            amount = processData.ATPProduction;
            if (amount > 0)
                processATPProduction += amount;
        }

        return (processATPProduction, processATPConsumption);
    }

    /// <summary>
    ///   Adds the ATP balance tracking to the <see cref="EnergyBalanceInfoFull"/> for the given organelle in the given
    ///   <see cref="biome"/> (so only processes with input compounds present in the biome or self-supplied according
    ///   to <paramref name="supplyLimits"/> can run)
    /// </summary>
    public static void AddOrganelleATPTracking(OrganelleTemplate organelle,
        IBiomeConditions biome, ResolvedMicrobeTolerances environmentTolerances, float specializationFactor,
        CompoundAmountType amountType, SelfSupplyLimits? supplyLimits, SimulationCache? cache,
        EnergyBalanceInfoFull result)
    {
        if (specializationFactor <= 0)
            throw new ArgumentException("Specialization factor must be positive", nameof(specializationFactor));

        var speedModifier = environmentTolerances.ProcessSpeedModifier * specializationFactor;

        foreach (var process in GetOrganelleProcesses(organelle))
        {
            ProcessSpeedInformation processData;
            if (cache != null && amountType == CompoundAmountType.Average)
            {
                processData = cache.GetProcessMaximumSpeed(process, speedModifier, biome, supplyLimits);
            }
            else
            {
                processData = CalculateProcessMaximumSpeed(process, speedModifier, biome, amountType, supplyLimits);
            }

            var amount = processData.ATPConsumption;

            if (amount > 0)
                result.AddConsumption(organelle.Definition.InternalName, amount);

            amount = processData.ATPProduction;
            if (amount > 0)
                result.AddProduction(organelle.Definition.InternalName, amount, processData.WritableInputs);
        }
    }

    /// <summary>
    ///   Calculates the maximum speed a process can run at in a biome based on the environmental compounds.
    ///   Can be switched between the average, maximum, etc. conditions that occur in the span of an in-game day.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     If <see cref="requireInputCompoundsInBiome"/> is true then this method checks that the process inputs
    ///     (except ATP) are present in <see cref="biome"/> and if some input is not available, then the process is
    ///     calculated to have <b>0</b> speed.
    ///   </para>
    /// </remarks>
    public static ProcessSpeedInformation CalculateProcessMaximumSpeed(TweakedProcess process,
        float speedModifier, IBiomeConditions biome, CompoundAmountType pointInTimeType,
        bool requireInputCompoundsInBiome)
    {
        var result = new ProcessSpeedInformation(process.Process);

        float speedFactor = 1.0f;
        float efficiency = 1.0f;

        if (requireInputCompoundsInBiome)
        {
            foreach (var input in process.Process.Inputs)
            {
                var inputCompound = input.Key.ID;

                // Compounds the cell produces itself are not considered here. For that see the overload of this
                // method taking SelfSupplyLimits. ATP is always skipped as it is handled by the energy balance.
                if (inputCompound == Compound.ATP)
                    continue;

                if (!IsInputCompoundAvailableInBiome(inputCompound, biome))
                    speedFactor = 0;
            }
        }

        // Environmental inputs need to be processed first
        foreach (var input in process.Process.Inputs)
        {
            if (!input.Key.IsEnvironmental)
                continue;

            var inputCompound = input.Key.ID;

            // Environmental compound that can limit the rate
            var availableInEnvironment = GetAmbientInBiome(inputCompound, biome, pointInTimeType);

            // It is a serious limit if there is none of the compound
            if (availableInEnvironment <= 0)
            {
                result.WritableLimitingCompounds.Add(input.Key.ID);
            }

            var availableRate = CalculateEnvironmentalInputRate(inputCompound, input.Value, availableInEnvironment);

            result.AvailableAmounts[inputCompound] = availableInEnvironment;

            efficiency *= availableInEnvironment;

            // More than needed environment value boosts the effectiveness
            result.AvailableRates[inputCompound] = availableRate;

            speedFactor *= availableRate;

            // Environmental requirements describe baseline levels, independent of process capacity.
            result.WritableFullSpeedRequiredEnvironmentalInputs[inputCompound] = input.Value;
            result.WritableInputs[inputCompound] = input.Value;
        }

        result.Efficiency = efficiency;

        // Apply capacity and speed together so equal products give identical process information.
        speedFactor *= process.Rate * speedModifier;

        // Note that we don't consider storage constraints here, so we don't use spaceConstraintModifier calculations

        // To not claim the output is the limiting factor when no inputs could be taken at all, track if any inputs
        // are added
        bool tookInputs = false;

        // So that the speed factor is available here
        foreach (var entry in process.Process.Inputs)
        {
            if (entry.Key.IsEnvironmental)
                continue;

            // Normal, cloud input

            var inputCompound = entry.Key.ID;

            var adjustedValue = entry.Value * speedFactor;
            result.WritableInputs.Add(inputCompound, adjustedValue);

            if (adjustedValue > 0)
            {
                tookInputs = true;
            }
            else
            {
                // Cannot take any of this input, mark as a problem. This is helpful at least in the editor process
                // panel view.
                // TODO: this kind of unnecessarily marks some stuff red when environmental conditions are the real
                // problem
                result.WritableLimitingCompounds.Add(entry.Key.ID);
            }

            if (inputCompound == Compound.ATP)
                result.ATPConsumption += adjustedValue;
        }

        foreach (var entry in process.Process.Outputs)
        {
            var amount = entry.Value * speedFactor;

            var outputCompound = entry.Key.ID;

            result.WritableOutputs[outputCompound] = amount;

            if (amount <= 0 && tookInputs)
                result.WritableLimitingCompounds.Add(outputCompound);

            if (outputCompound == Compound.ATP)
                result.ATPProduction += amount;
        }

        result.CurrentSpeed = speedFactor;

        return result;
    }

    /// <summary>
    ///   Calculates the maximum speed of a process taking into account the compounds the organism produces itself.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     If <paramref name="supplyLimits"/> knows about the process, its limit is used instead of requiring all
    ///     inputs to be present in the biome. Otherwise, this works the same as the other overload with
    ///     <c>requireInputCompoundsInBiome</c> set to true. <paramref name="supplyLimits"/> should be calculated with
    ///     the same <paramref name="pointInTimeType"/> as given here.
    ///   </para>
    /// </remarks>
    public static ProcessSpeedInformation CalculateProcessMaximumSpeed(TweakedProcess process,
        float speedModifier, IBiomeConditions biome, CompoundAmountType pointInTimeType,
        SelfSupplyLimits? supplyLimits)
    {
#if DEBUG
        if (supplyLimits != null && supplyLimits.AmountType != pointInTimeType)
        {
            throw new ArgumentException(
                $"Supply limits are for {supplyLimits.AmountType} but speed is calculated for {pointInTimeType}",
                nameof(supplyLimits));
        }
#endif

        if (supplyLimits == null || !supplyLimits.TryGetProcessLimit(process.Process, out var limit))
            return CalculateProcessMaximumSpeed(process, speedModifier, biome, pointInTimeType, true);

        // Process speed is linear in relation to the speed modifier, so the limit can be applied through it
        var result = CalculateProcessMaximumSpeed(process, speedModifier * limit.Limit, biome, pointInTimeType,
            false);

        // Mark the compound that the organism doesn't produce enough of as the limiting one to show it in the GUI
        if (limit.Limit < 1 && limit.LimitingCompound != Compound.Invalid &&
            !result.WritableLimitingCompounds.Contains(limit.LimitingCompound))
        {
            result.WritableLimitingCompounds.Add(limit.LimitingCompound);
        }

        return result;
    }

    /// <summary>
    ///   Checks if a process input compound is present in a biome (either as ambient, clouds or in chunks)
    /// </summary>
    public static bool IsInputCompoundAvailableInBiome(Compound compound, IBiomeConditions biome)
    {
        if (biome.TryGetCompound(compound, CompoundAmountType.Average, out var neededCompound))
        {
            if (neededCompound.Ambient > 0 || neededCompound.Amount > 0)
                return true;
        }

        foreach (var chunk in biome.Chunks.Values)
        {
            if (chunk.Density > 0 && chunk.Compounds?.TryGetValue(compound, out var chunkCompound) == true)
            {
                if (chunkCompound.Amount > 0)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///   Calculates how much the environmental inputs of a process affect its speed. This is the same factor that
    ///   <see cref="CalculateProcessMaximumSpeed(TweakedProcess,float,IBiomeConditions,CompoundAmountType,bool)"/>
    ///   applies but without calculating any other process information.
    /// </summary>
    /// <returns>Multiplier to apply to the process rate</returns>
    public static float CalculateEnvironmentalSpeedFactor(BioProcess process, IBiomeConditions biome,
        CompoundAmountType pointInTimeType)
    {
        float speedFactor = 1.0f;

        foreach (var input in process.Inputs)
        {
            if (!input.Key.IsEnvironmental)
                continue;

            var inputCompound = input.Key.ID;

            speedFactor *= CalculateEnvironmentalInputRate(inputCompound, input.Value,
                GetAmbientInBiome(inputCompound, biome, pointInTimeType));
        }

        return speedFactor;
    }

    /// <summary>
    ///   Calculates an active process list for a species for use in <see cref="IWorldEffect"/>. Note that this only
    ///   supports <see cref="MicrobeSpecies"/> currently.
    /// </summary>
    /// <param name="species">The species to calculate for</param>
    /// <param name="processesResult">Receives the active processes of the species</param>
    /// <param name="supplyLimits">
    ///   Working memory for self-supply limits. Afterwards <see cref="WorldEffectSupplyLimits.Biome"/> has the
    ///   limits to pass to <see cref="CalculateEffectiveProcessSpeedForEffect"/>.
    /// </param>
    /// <param name="conditions">The environment the species is in</param>
    /// <param name="environmentTolerances">The species' tolerances in the environment</param>
    /// <param name="specializationFactor">Specialization of the species</param>
    /// <param name="worldGenerationSettings">World settings</param>
    /// <param name="cache">Optional auto-evo cache to speed up calculations</param>
    /// <returns>
    ///   Balance modifier that is to be passed to <see cref="CalculateEffectiveProcessSpeedForEffect"/>
    /// </returns>
    public static float CalculateSpeciesActiveProcessListForEffect(Species species,
        List<TweakedProcess> processesResult, WorldEffectSupplyLimits supplyLimits, IBiomeConditions conditions,
        ResolvedMicrobeTolerances environmentTolerances, float specializationFactor,
        WorldGenerationSettings worldGenerationSettings, SimulationCache? cache = null)
    {
        // Cleared first so that the result list doesn't contain processes from a previously handled species if this
        // species cannot be handled. Also cleared for efficiency (not strictly required before calling
        // ComputeActiveProcessList, but the way this is called time would be wasted on trying to match up processes
        // between different species, which is unlikely to work)
        processesResult.Clear();

        // Only microbial species can currently be handled
        if (species is not MicrobeSpecies microbeSpecies)
            return 0;

        if (specializationFactor <= 0)
            throw new ArgumentException("Specialization factor must be positive", nameof(specializationFactor));

        var speedModifier = environmentTolerances.ProcessSpeedModifier * specializationFactor;

        // Cleared for efficiency (not strictly required before calling ComputeActiveProcessList, but the way this is
        // called time would be wasted on trying to match up processes between different species, which is unlikely to
        // work)
        processesResult.Clear();
        ComputeActiveProcessList(microbeSpecies.Organelles, ref processesResult);

        // The energy balance uses average amounts but the effect process speeds use biome amounts, so limits are
        // needed for both
        var solver = supplyLimits.Solver;
        solver.Begin(conditions);
        solver.AddProcesses(processesResult, speedModifier, 0);
        solver.Solve(CompoundAmountType.Average, supplyLimits.Average);
        solver.Solve(CompoundAmountType.Biome, supplyLimits.Biome);

        var balance = new EnergyBalanceInfoSimple();
        var maximumMovementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(microbeSpecies.Organelles);

        ComputeEnergyBalanceSimple(microbeSpecies.Organelles, conditions, environmentTolerances, specializationFactor,
            microbeSpecies.MembraneType, maximumMovementDirection, false, false, worldGenerationSettings,
            CompoundAmountType.Average, supplyLimits.Average, cache, balance);

        float balanceModifier = 1;

        // Scale processes to not consume more excess oxygen than what is actually needed. Though, see below which
        // actual processes use this modifier.
        if (balance.TotalConsumption < balance.TotalProduction)
            balanceModifier = balance.TotalConsumption / balance.TotalProduction;

        return balanceModifier;
    }

    /// <summary>
    ///   Calculates the effective speed of a process for a world effect
    /// </summary>
    /// <param name="process">The process to calculate</param>
    /// <param name="balanceModifier">
    ///   Modifier from <see cref="CalculateSpeciesActiveProcessListForEffect"/> to apply to metabolism processes
    /// </param>
    /// <param name="conditions">The conditions the process happens in</param>
    /// <param name="environmentalToleranceModifier">Speed modifier from environmental tolerances</param>
    /// <param name="specializationFactor">Specialization of the species</param>
    /// <param name="supplyLimits">
    ///   Limits from <see cref="CalculateSpeciesActiveProcessListForEffect"/> for processes that need compounds the
    ///   species makes itself
    /// </param>
    /// <returns>The effective speed of the process</returns>
    public static float CalculateEffectiveProcessSpeedForEffect(TweakedProcess process, float balanceModifier,
        BiomeConditions conditions, float environmentalToleranceModifier, float specializationFactor,
        SelfSupplyLimits? supplyLimits)
    {
        if (specializationFactor < 0)
            throw new ArgumentException("Specialization factor must be positive", nameof(specializationFactor));

        var rate = CalculateProcessMaximumSpeed(process, environmentalToleranceModifier * specializationFactor,
            conditions, CompoundAmountType.Biome, supplyLimits);

        // Skip checking processes that cannot run
        if (rate.CurrentSpeed <= 0)
            return 0;

        // For metabolic processes the speed is at most to reach ATP equilibrium in order to not
        // unnecessarily consume environmental oxygen
        return (process.Process.IsMetabolismProcess ? balanceModifier : 1) * rate.CurrentSpeed;
    }

    /// <summary>
    ///   Since temperature works differently to other compounds, we use this method to deal with it. Logic here
    ///   is liable to be updated in the future to use alternative effect models.
    /// </summary>
    public static float CalculateTemperatureEffect(float temperature)
    {
        // Assume thermosynthetic processes are most efficient at 100°C and drop off linearly to zero
        var optimal = Constants.OPTIMAL_THERMOPLAST_TEMPERATURE;
        return Math.Clamp(temperature / optimal, 0, 2 - temperature / optimal);
    }

    /// <summary>
    ///   Sets the biome whose environmental values affect processes
    /// </summary>
    public void SetBiome(BiomeConditions newBiome)
    {
        biome = newBiome;
    }

    /// <summary>
    ///   Get the current amount of environmental compound
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     TODO: this takes a lot of time during the process system run so improving this performance would help
    ///     quite a lot to make the process system run faster.
    ///   </para>
    /// </remarks>
    public float GetAmbient(Compound compound, CompoundAmountType amountType)
    {
        if (biome == null)
            throw new InvalidOperationException("Biome needs to be set before getting ambient compounds");

        return GetAmbientInBiome(compound, biome, amountType);
    }

    public override void BeforeUpdate(in float delta)
    {
        if (biome == null)
        {
            GD.PrintErr("ProcessSystem has no biome set");
        }

#if CHECK_USED_STATISTICS
        lock (usedStatistics)
        {
            usedStatistics.Clear();
        }
#endif
    }

    private static void CalculateSimplePartOfEnergyBalance(IReadOnlyList<OrganelleTemplate> organelles,
        IBiomeConditions biome, in ResolvedMicrobeTolerances environmentTolerances, float specializationFactor,
        MembraneType membrane, Vector3 onlyMovementInDirection, bool includeMovementCost, bool isPlayerSpecies,
        WorldGenerationSettings worldSettings, CompoundAmountType amountType, SelfSupplyLimits? supplyLimits,
        SimulationCache? cache, EnergyBalanceInfoSimple result)
    {
        if (specializationFactor <= 0)
            throw new ArgumentException("Uninitialized specialization factor value", nameof(specializationFactor));

        var processATPProduction = 0.0f;
        var processATPConsumption = 0.0f;
        var movementATPConsumption = 0.0f;

        int hexCount = 0;

        var speedModifier = environmentTolerances.ProcessSpeedModifier * specializationFactor;

        int organelleCount = organelles.Count;
        for (int i = 0; i < organelleCount; ++i)
        {
            var organelle = organelles[i];

            AddOrganelleATPBalance(biome, onlyMovementInDirection, includeMovementCost, amountType, supplyLimits,
                cache, result, organelle, speedModifier, ref processATPProduction, ref processATPConsumption,
                ref movementATPConsumption, ref hexCount);
        }

        FinalizeSimplePartOfEnergyBalance(environmentTolerances, membrane, includeMovementCost, isPlayerSpecies,
            worldSettings, result, hexCount, movementATPConsumption, processATPProduction, processATPConsumption);
    }

    private static void CalculateSimplePartOfEnergyBalance(IReadOnlyCollection<IReadOnlyOrganelleTemplate> organelles,
        IBiomeConditions biome, in ResolvedMicrobeTolerances environmentTolerances, float specializationFactor,
        MembraneType membrane, Vector3 onlyMovementInDirection, bool includeMovementCost, bool isPlayerSpecies,
        WorldGenerationSettings worldSettings, CompoundAmountType amountType, SelfSupplyLimits? supplyLimits,
        SimulationCache? cache, EnergyBalanceInfoSimple result)
    {
        if (specializationFactor <= 0)
            throw new ArgumentException("Uninitialized specialization factor value", nameof(specializationFactor));

        var processATPProduction = 0.0f;
        var processATPConsumption = 0.0f;
        var movementATPConsumption = 0.0f;

        int hexCount = 0;

        var speedModifier = environmentTolerances.ProcessSpeedModifier * specializationFactor;

        foreach (var organelle in organelles)
        {
            AddOrganelleATPBalance(biome, onlyMovementInDirection, includeMovementCost, amountType, supplyLimits,
                cache, result, organelle, speedModifier, ref processATPProduction, ref processATPConsumption,
                ref movementATPConsumption, ref hexCount);
        }

        FinalizeSimplePartOfEnergyBalance(environmentTolerances, membrane, includeMovementCost, isPlayerSpecies,
            worldSettings, result, hexCount, movementATPConsumption, processATPProduction, processATPConsumption);
    }

    private static void AddOrganelleATPBalance(IBiomeConditions biome, Vector3 onlyMovementInDirection,
        bool includeMovementCost, CompoundAmountType amountType, SelfSupplyLimits? supplyLimits,
        SimulationCache? cache, EnergyBalanceInfoSimple result,
        IReadOnlyOrganelleTemplate organelle, float speedModifier, ref float processATPProduction,
        ref float processATPConsumption, ref float movementATPConsumption, ref int hexCount)
    {
        var (production, consumption) = CalculateOrganelleProcessATPBalance(organelle, biome, amountType,
            speedModifier, supplyLimits, cache);

        processATPProduction += production;
        processATPConsumption += consumption;

        // Take special cell components that take energy into account
        if (TryGetMovementCostForOrganelle(includeMovementCost, organelle, onlyMovementInDirection,
                out var flagellumCost, out var actomyosinCost, out var axonCost))
        {
            movementATPConsumption += flagellumCost + actomyosinCost + axonCost;
            result.Actomyosin += actomyosinCost;
            result.Flagella += flagellumCost;
            result.Axon += axonCost;
        }

        if (includeMovementCost && organelle.Definition.HasCiliaComponent)
        {
            var amount = Constants.CILIA_ENERGY_COST;

            movementATPConsumption += amount;
            result.Cilia += amount;
        }

        // Store hex count
        hexCount += organelle.Definition.HexCount;
    }

    private static void FinalizeSimplePartOfEnergyBalance(ResolvedMicrobeTolerances environmentTolerances,
        MembraneType membrane, bool includeMovementCost, bool isPlayerSpecies, WorldGenerationSettings worldSettings,
        EnergyBalanceInfoSimple result, int hexCount, float movementATPConsumption, float processATPProduction,
        float processATPConsumption)
    {
        var baseMovement = Constants.BASE_MOVEMENT_ATP_COST * hexCount;
        result.BaseMovement += baseMovement;

        if (includeMovementCost)
        {
            // Add movement consumption together
            result.TotalMovement += movementATPConsumption + baseMovement;
        }
        else
        {
            result.TotalMovement = -1;
        }

        // Calculate the osmoregulation
        var osmoregulation = Constants.ATP_COST_FOR_OSMOREGULATION * hexCount *
            membrane.OsmoregulationFactor;

#if DEBUG
        if (environmentTolerances.OsmoregulationModifier <= 0)
            throw new ArgumentException("Uninitialized environmental tolerances");
#endif

        osmoregulation *= environmentTolerances.OsmoregulationModifier +
            environmentTolerances.SliderOsmoregulationAdditionalModifier;

        // Apply energy cost multiplier from difficulty setting to player species
        if (isPlayerSpecies)
        {
            var energyCostMultiplier = worldSettings.EnergyCostMultiplier;

            osmoregulation *= energyCostMultiplier;
            result.TotalMovement *= energyCostMultiplier;
            result.BaseMovement *= energyCostMultiplier;
            result.Flagella *= energyCostMultiplier;
            result.Actomyosin *= energyCostMultiplier;
            result.Cilia *= energyCostMultiplier;
            result.Axon *= energyCostMultiplier;
        }

        result.Osmoregulation += osmoregulation;

        // Compute totals
        result.TotalProduction += processATPProduction;
        result.TotalConsumptionStationary += processATPConsumption + osmoregulation;

        if (includeMovementCost)
        {
            result.TotalConsumption = result.TotalConsumptionStationary + result.TotalMovement;
        }
        else
        {
            result.TotalConsumption = result.TotalConsumptionStationary;
        }

        result.FinalBalance = result.TotalProduction - result.TotalConsumption;
        result.FinalBalanceStationary = result.TotalProduction - result.TotalConsumptionStationary;
    }

    /// <summary>
    ///   Gets the movement cost of an organelle. Note that for actomyosin and axons this assumes the cell is in a
    ///   colony, otherwise the costs are zero.
    /// </summary>
    /// <returns>True if there's a movement cost</returns>
    private static bool TryGetMovementCostForOrganelle(bool includeMovementCost, IReadOnlyOrganelleTemplate organelle,
        Vector3 onlyMovementInDirection, out float flagellumCost, out float actomyosinCost, out float axonCost)
    {
        if (!includeMovementCost ||
            (!organelle.Definition.HasMovementComponent && !organelle.Definition.HasActomyosinComponent &&
                !organelle.Definition.HasAxonFeature))
        {
            flagellumCost = 0;
            actomyosinCost = 0;
            axonCost = 0;
            return false;
        }

        if (organelle.Definition.HasActomyosinComponent)
        {
            actomyosinCost = Constants.ACTOMYOSIN_ENERGY_COST;
            flagellumCost = 0;
            axonCost = 0;
        }
        else if (organelle.Upgrades?.CustomUpgradeData is FlagellumUpgrades flagellumUpgrades)
        {
            flagellumCost = Constants.FLAGELLA_ENERGY_COST + flagellumUpgrades.LengthFraction
                * Constants.FLAGELLA_MAX_UPGRADE_ATP_USAGE;
            actomyosinCost = 0;
            axonCost = 0;
        }
        else if (organelle.Definition.HasAxonFeature)
        {
            axonCost = Constants.AXON_ENERGY_COST;
            flagellumCost = 0;
            actomyosinCost = 0;
        }
        else
        {
            flagellumCost = Constants.FLAGELLA_ENERGY_COST;
            actomyosinCost = 0;
            axonCost = 0;
        }

        // Actomyosin improves movement in all directions, unlike flagella which only work when aimed at the
        // requested movement direction. The Axon is also always in use when moving.
        if (!organelle.Definition.HasMovementComponent)
            return true;

        var organelleDirection = MicrobeInternalCalculations.GetOrganelleDirection(organelle);
        if (organelleDirection.Dot(onlyMovementInDirection) > 0)
        {
            return true;
        }

        return false;
    }

    private static float CalculateEnvironmentalInputRate(Compound inputCompound, float inputAmount,
        float availableInEnvironment)
    {
        return inputCompound == Compound.Temperature ?
            CalculateTemperatureEffect(availableInEnvironment) :
            availableInEnvironment / inputAmount;
    }

    private static float GetAmbientInBiome(Compound compound, IBiomeConditions biome, CompoundAmountType amountType)
    {
        if (!biome.TryGetCompound(compound, amountType, out var environmentalCompoundProperties))
            return 0;

        return environmentalCompoundProperties.Ambient;
    }

    [Query(Parallel = true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Update([Data] in float delta, in Entity entity, ref CompoundStorage storage,
        ref BioProcesses processes)
    {
        float overallSpeedModifier = 1.0f;

        // TODO: remove this if check if it is decided this system is only to be used for the microbe stage
        if (entity.Has<MicrobeEnvironmentalEffects>())
        {
            var microbeEnvironmentalEffects = entity.Get<MicrobeEnvironmentalEffects>();
            overallSpeedModifier = microbeEnvironmentalEffects.ProcessSpeedModifier;

            // TODO: hopefully in the far future this safety check could be removed
            // https://github.com/Revolutionary-Games/Thrive/issues/5928
            if (float.IsNaN(overallSpeedModifier) || float.IsInfinity(overallSpeedModifier) || overallSpeedModifier < 0)
            {
                GD.PrintErr(
                    $"ProcessSystem: process speed modifier is invalid for entity {entity}: {overallSpeedModifier}");
                overallSpeedModifier = 1.0f;

                // Reset the source data to not keep printing the error when it gets set back
                microbeEnvironmentalEffects.ProcessSpeedModifier = 1.0f;
            }
        }

#if DEBUG
        if (overallSpeedModifier <= 0)
        {
            // This likely causes NaN values, so we need to track down places that would cause this.
            // If desired in the future to be able to disable processing entirely, we might want to fix this case, but
            // for now this should never be allowed to happen.
            GD.PrintErr($"ProcessSystem: process speed modifier is invalid for {entity}: {overallSpeedModifier}");

            if (Debugger.IsAttached)
                Debugger.Break();
        }
#endif

        ProcessNode(ref processes, ref storage, overallSpeedModifier, delta);
    }

    private void ProcessNode(ref BioProcesses processor, ref CompoundStorage storage, float overallSpeedModifier,
        float delta)
    {
        var bag = storage.Compounds;

        // Set all compounds to not be useful, when some compound is used it will be marked useful
        bag.ClearUseful();

        var processStatistics = processor.ProcessStatistics;

        if (processStatistics != null)
        {
#if CHECK_USED_STATISTICS
            lock (usedStatistics)
            {
                if (usedStatistics.Contains(processStatistics))
                    throw new Exception("Re-use of process statistics detected");

                usedStatistics.Add(processStatistics);
            }
#endif

            processStatistics.MarkAllUnused();
        }

        if (processor.ActiveProcesses != null)
        {
            foreach (var process in processor.ActiveProcesses)
            {
                // If rate is 0 don't do it
                // The rate specifies how fast fraction of the specified process numbers this cell can do
                // TODO: would be nice still to report these to process statistics
                if (process.Rate <= 0.0f)
                    continue;

                // TODO: reporting duplicate process types would be nice in debug mode here

                var processData = process.Process;

                var currentProcessStatistics = processStatistics?.GetAndMarkUsed(process);

                if (currentProcessStatistics != null)
                {
                    // For some reason in Godot 4 using the process statistics without locks, freezes up the whole
                    // process (this is not the only problem, but seems to be the fastest problem to trigger and
                    // freeze the game)
                    lock (currentProcessStatistics)
                    {
                        // Apply enabled status as this is not otherwise applied, this is necessary as the data is
                        // a copy of a struct in the speed statistics so it doesn't get the updated value as the
                        // equality comparison doesn't check the speed (because if it did that would break consistent
                        // order between pause/resume of a process in the process panel)
                        currentProcessStatistics.UpdateProcessDataIfNeeded(process);

                        currentProcessStatistics.BeginFrame(delta);
                        RunProcess(delta, processData, bag, process, ref processor, overallSpeedModifier,
                            currentProcessStatistics);
                    }
                }
                else
                {
                    RunProcess(delta, processData, bag, process, ref processor, overallSpeedModifier, null);
                }
            }
        }

        bag.ClampNegativeCompoundAmounts();
        bag.FixNaNCompounds();

        processStatistics?.RemoveUnused();
    }

    private void RunProcess(float delta, BioProcess processData, CompoundBag bag, TweakedProcess process,
        ref BioProcesses processorInfo, float overallSpeedModifier, SingleProcessStatistics? currentProcessStatistics)
    {
        // Bool for can your cell do the process
        bool canDoProcess = true;

        float effectiveRate = process.Rate * overallSpeedModifier;

        float environmentModifier = 1.0f;

        // This modifies the process overall speed to allow really fast processes to run, for example if there are
        // a ton of one organelle it might consume 100 glucose per go, which might be unlikely for the cell to have
        // so if there is *some* but not enough space for results (and also inputs) this can run the process as
        // fraction of the speed to allow the cell to still function well
        float spaceConstraintModifier = 1.0f;

        // First check the environmental compounds so that we can build the right environment modifier for accurate
        // check of normal compound input amounts
        foreach (var entry in processData.Inputs)
        {
            var inputCompound = entry.Key.ID;

            // Set used compounds to be useful, we don't want to purge those
            bag.SetUseful(inputCompound);

            // TODO: would there be a more performant way to check if compound is environmental?
            // Maybe by modifying the process inputs and outputs to use CompoundDefinition rather than plain compound?
            if (!entry.Key.IsEnvironmental)
                continue;

            // Processing runs on the current game time following values
            var ambient = GetAmbient(inputCompound, CompoundAmountType.Current);

            currentProcessStatistics?.AddEnvironmentInput(inputCompound, ambient);

            // do environmental modifier here, and save it for later
            environmentModifier *= inputCompound == Compound.Temperature ?
                CalculateTemperatureEffect(ambient) :
                ambient / entry.Value;

            if (environmentModifier <= MathUtils.EPSILON)
                currentProcessStatistics?.AddLimitingFactor(inputCompound);
        }

        if (environmentModifier <= MathUtils.EPSILON)
            canDoProcess = false;

        if (process.SpeedMultiplier <= 0)
        {
            canDoProcess = false;
        }
        else if (process.SpeedMultiplier > 1)
        {
            process.SpeedMultiplier = 1;
        }

        // Compute spaceConstraintModifier before updating the final use and input amounts
        foreach (var entry in processData.Inputs)
        {
            if (entry.Key.IsEnvironmental)
                continue;

            var inputCompound = entry.Key.ID;

            var inputRemoved = entry.Value * effectiveRate * environmentModifier * process.SpeedMultiplier;

            inputRemoved = inputRemoved * delta * spaceConstraintModifier;

            // If not enough we can't run the process unless we can lower spaceConstraintModifier enough
            var availableAmount = bag.GetCompoundAmount(inputCompound);
            if (availableAmount < inputRemoved)
            {
                bool canRun = false;

                if (availableAmount > MathUtils.EPSILON)
                {
                    // This limit is relative to the demand already reduced by earlier constraints.
                    var neededModifier = spaceConstraintModifier * (availableAmount / inputRemoved);

                    if (neededModifier > Constants.MINIMUM_RUNNABLE_PROCESS_FRACTION)
                    {
                        spaceConstraintModifier = neededModifier;
                        canRun = true;

                        // Due to rounding errors there can be very small disparity here between the amount
                        // available and what we will take with the modifiers. See the comment in outputs for
                        // more details
                    }
                }

                if (!canRun)
                {
                    canDoProcess = false;
                    currentProcessStatistics?.AddLimitingFactor(inputCompound);
                }
            }
        }

        bool isATPProducer = false;

        foreach (var entry in processData.Outputs)
        {
            var outputCompound = entry.Key.ID;

            // For now, lets assume compounds we produce are also useful
            bag.SetUseful(outputCompound);

            var outputAdded = entry.Value * effectiveRate * environmentModifier * process.SpeedMultiplier;

            outputAdded = outputAdded * delta * spaceConstraintModifier;

            // if environmental right now, this isn't released anywhere
            if (entry.Key.IsEnvironmental)
                continue;

            // If no space we can't do the process, if we can't adjust the space constraint modifier enough
            var remainingSpace = bag.GetCapacityForCompound(outputCompound) - bag.GetCompoundAmount(outputCompound);
            if (outputAdded > remainingSpace)
            {
                bool canRun = false;

                if (remainingSpace > MathUtils.EPSILON)
                {
                    var neededModifier = spaceConstraintModifier * (remainingSpace / outputAdded);

                    if (neededModifier > Constants.MINIMUM_RUNNABLE_PROCESS_FRACTION)
                    {
                        spaceConstraintModifier = neededModifier;
                        canRun = true;
                    }

                    // With all the modifiers we can lose a tiny bit of compound that won't fit due to rounding
                    // errors, but we ignore that here
                }

                if (!canRun)
                {
                    canDoProcess = false;
                    currentProcessStatistics?.AddCapacityProblem(outputCompound);
                }
            }

            if (outputCompound == Compound.ATP)
                isATPProducer = true;
        }

        // Only carry out this process if you have all the required ingredients and enough space for the outputs
        if (!canDoProcess)
        {
            currentProcessStatistics?.CurrentSpeed = 0;
            return;
        }

        float totalModifier = effectiveRate * environmentModifier * spaceConstraintModifier * process.SpeedMultiplier;

        // Apply ATP production speed cap if in effect
        if (isATPProducer && processorInfo.ATPProductionSpeedModifier != 0)
        {
            // TODO: should external modifier effects be shown in the process info somehow?

            if (processorInfo.ATPProductionSpeedModifier < 0)
            {
                // Process is disabled
                currentProcessStatistics?.CurrentSpeed = 0;
                return;
            }

            totalModifier *= processorInfo.ATPProductionSpeedModifier;
        }

        // Record the effective per-second speed, including all applied constraints and modifiers.
        currentProcessStatistics?.CurrentSpeed = totalModifier;

        // Only multiplying totalModifier by delta time after recording this process' speed per second
        totalModifier *= delta;

        // Consume inputs
        foreach (var entry in processData.Inputs)
        {
            if (entry.Key.IsEnvironmental)
                continue;

            var inputCompound = entry.Key.ID;

            var inputRemoved = entry.Value * totalModifier;

            // This should always succeed (due to the earlier check), so it is always assumed here that this
            // succeeded. Caveat: see: BioProcesses.ATPProductionSpeedModifier
            bag.TakeCompound(inputCompound, inputRemoved);
        }

        // Add outputs
        foreach (var entry in processData.Outputs)
        {
            if (entry.Key.IsEnvironmental)
                continue;

            var outputCompound = entry.Key.ID;

            var outputGenerated = entry.Value * totalModifier;

            bag.AddCompound(outputCompound, outputGenerated);
        }
    }
}
