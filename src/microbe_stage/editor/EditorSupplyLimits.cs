using System;
using System.Collections.Generic;

/// <summary>
///   Self-supply limits needed by the editors to show an organism's balances. Calculates the limits for the day, for
///   the current time of day (taking stored compounds into account) and for draining stored compounds during the
///   night.
/// </summary>
public class EditorSupplyLimits
{
    private readonly SelfSupplySolver solver = new();

    /// <summary>
    ///   Limits with daytime compound amounts (<see cref="CompoundAmountType.Biome"/>)
    /// </summary>
    public SelfSupplyLimits Day { get; } = new();

    /// <summary>
    ///   Limits for calculating how fast stored compounds are used up during the night. See
    ///   <see cref="SelfSupplySolver.SolveDayAndNightDrain"/>.
    /// </summary>
    public SelfSupplyLimits NightDrain { get; } = new();

    /// <summary>
    ///   Limits at the current time of day assuming the organism has stored compounds made during the day (limited
    ///   by its storage capacity)
    /// </summary>
    public SelfSupplyLimits Current { get; } = new();

    /// <summary>
    ///   Starts calculating new limits. Processes need to be added to the returned solver after which
    ///   <see cref="FinishCalculation"/> needs to be called.
    /// </summary>
    /// <param name="biome">The environment the organism is in</param>
    /// <returns>The solver to add processes to</returns>
    public SelfSupplySolver BeginCalculation(IBiomeConditions biome)
    {
        solver.Begin(biome);
        return solver;
    }

    /// <summary>
    ///   Calculates the limits after processes have been added
    /// </summary>
    /// <param name="specificCapacities">
    ///   Organism's extra compound specific storage capacities (on top of the nominal capacity, like what
    ///   <see cref="MicrobeInternalCalculations.AddSpecificCapacity"/> calculates)
    /// </param>
    /// <param name="nominalCapacity">Organism's storage capacity for all compounds</param>
    /// <param name="worldSettings">World settings to get the day length from</param>
    public void FinishCalculation(Dictionary<Compound, float> specificCapacities, float nominalCapacity,
        WorldGenerationSettings worldSettings)
    {
        solver.SolveDayAndNightDrain(Day, NightDrain);
        solver.SolveCurrentWithStorage(Day, specificCapacities, nominalCapacity, worldSettings, Current);
    }

    /// <summary>
    ///   Gets the limits to use for calculating balances with the given amount type
    /// </summary>
    /// <param name="amountType">
    ///   The amount type the balances are calculated with. <see cref="CompoundAmountType.Minimum"/> is assumed to
    ///   be used for calculating night time use of stored compounds.
    /// </param>
    /// <returns>The organism level limits</returns>
    /// <exception cref="ArgumentException">If the amount type is not used by the editors</exception>
    public SelfSupplyLimits GetForAmountType(CompoundAmountType amountType)
    {
        return amountType switch
        {
            CompoundAmountType.Biome => Day,
            CompoundAmountType.Current => Current,
            CompoundAmountType.Minimum => NightDrain,
            _ => throw new ArgumentException($"Unsupported compound amount type for the editor: {amountType}"),
        };
    }

    /// <summary>
    ///   Variant of <see cref="GetForAmountType(CompoundAmountType)"/> for a single group (cell type)
    /// </summary>
    public SelfSupplyLimits GetForAmountType(CompoundAmountType amountType, int group)
    {
        return GetForAmountType(amountType).GetGroupLimits(group);
    }
}
