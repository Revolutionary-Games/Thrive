using System.Collections.Generic;
using Godot;
using Systems;

/// <summary>
///   Calculates the cell editor's statistics independently of the controls displaying them.
///   Each stage takes its current display options explicitly, so publishing one result need not
///   wait for later calculations or freeze the options used by those calculations.
/// </summary>
public class CellEditorStatisticsCalculator
{
    private readonly Dictionary<OrganelleDefinition, int> specializationWorkMemory = new();
    private readonly Dictionary<Compound, float> processSpeedWorkMemory = new();
    private readonly Dictionary<Compound, List<Compound>> compoundSources = new();
    private readonly HashSet<Compound> compoundsThatDependOnDay = new();
    private readonly EditorSupplyLimits supplyLimits = new();
    private readonly Dictionary<Compound, float> supplyCapacitiesWorkMemory = new();

    /// <summary>
    ///   Prepares the cell data used by the other calculation methods
    /// </summary>
    /// <param name="organelles">The organelles of the cell</param>
    /// <param name="sizePenalty">
    ///   Organism size penalty to apply to the specialization (1 when the cell is not part of a multicellular body)
    /// </param>
    /// <returns>The prepared cell data</returns>
    public CellProperties PrepareCell(IReadOnlyList<OrganelleTemplate> organelles, float sizePenalty)
    {
        var maximumMovementDirection = MicrobeInternalCalculations.MaximumSpeedDirection(organelles);

        // Treats cellTypeSpecializationBonus as totalSpecializationBonus, because adjacency is ignored in this editor.
        var specialization = MicrobeInternalCalculations.CalculateSpecializationBonus(organelles,
            specializationWorkMemory) * sizePenalty;

        return new CellProperties(organelles, maximumMovementDirection, specialization);
    }

    /// <summary>
    ///   Calculates the limits for processes that use compounds the cell (or the organism it is part of) makes
    ///   itself. Returns working memory that is replaced by the next call.
    /// </summary>
    /// <param name="cell">The prepared cell data</param>
    /// <param name="biome">The environment</param>
    /// <param name="tolerances">Environmental tolerances of the cell</param>
    /// <param name="worldSettings">World settings for the day length</param>
    /// <param name="editor">
    ///   Used to calculate compounds shared within the organism when editing a cell type of a multicellular species
    /// </param>
    /// <returns>The limits for the cell</returns>
    public CellSupplyLimits CalculateSupplyLimits(in CellProperties cell, IBiomeConditions biome,
        in ResolvedMicrobeTolerances tolerances, WorldGenerationSettings worldSettings, ICellEditorData editor)
    {
        var solver = supplyLimits.BeginCalculation(biome);

        supplyCapacitiesWorkMemory.Clear();

        if (!editor.TryAddOrganismToSupplySolver(cell.Organelles, tolerances.ProcessSpeedModifier, solver,
                supplyCapacitiesWorkMemory, out var nominalCapacity, out var group))
        {
            group = 0;
            solver.AddOrganelles(cell.Organelles, tolerances.ProcessSpeedModifier * cell.Specialization, group);

            MicrobeInternalCalculations.AddSpecificCapacity(cell.Organelles, supplyCapacitiesWorkMemory,
                cell.Specialization, null);
            nominalCapacity = MicrobeInternalCalculations.GetTotalNominalCapacity(cell.Organelles, cell.Specialization);
        }

        supplyLimits.FinishCalculation(supplyCapacitiesWorkMemory, nominalCapacity, worldSettings);

        return new CellSupplyLimits(supplyLimits, group);
    }

    public void CalculateEnergyBalance(in CellProperties cell, MembraneType membrane, IBiomeConditions biome,
        in ResolvedMicrobeTolerances tolerances, bool moving, WorldGenerationSettings worldSettings,
        CompoundAmountType amountType, in CellSupplyLimits cellSupplyLimits, EnergyBalanceInfoFull result)
    {
        ProcessSystem.ComputeEnergyBalanceFull(cell.Organelles, biome, tolerances, cell.Specialization,
            membrane, cell.MaximumMovementDirection, moving, true, worldSettings, amountType,
            cellSupplyLimits.ForAmountType(amountType), null, result);
    }

    public Dictionary<Compound, CompoundBalance> CalculateCompoundBalance(in CellProperties cell,
        BalanceDisplayType calculationType, CompoundAmountType amountType, IBiomeConditions biome,
        EnergyBalanceInfoFull energyBalance, ref Dictionary<Compound, float>? specificStorages,
        ref float nominalStorage, in ResolvedMicrobeTolerances tolerances, in CellSupplyLimits cellSupplyLimits)
    {
        var limits = cellSupplyLimits.ForAmountType(amountType);

        var compoundBalanceData = new Dictionary<Compound, CompoundBalance>();
        switch (calculationType)
        {
            case BalanceDisplayType.MaxSpeed:
                ProcessSystem.ComputeCompoundBalance(cell.Organelles, biome, tolerances, cell.Specialization,
                    amountType, true, limits, compoundBalanceData);
                break;
            case BalanceDisplayType.EnergyEquilibrium:
                ProcessSystem.ComputeCompoundBalanceAtEquilibrium(cell.Organelles, biome, tolerances,
                    cell.Specialization, amountType, limits, energyBalance, compoundBalanceData);
                break;
            default:
                GD.PrintErr("Unknown compound balance type: ", calculationType);
                goto case BalanceDisplayType.EnergyEquilibrium;
        }

        specificStorages ??= MicrobeInternalCalculations.GetTotalSpecificCapacity(cell.Organelles,
            cell.Specialization, out nominalStorage);

        return ProcessSystem.ComputeCompoundFillTimes(compoundBalanceData, nominalStorage, specificStorages);
    }

    /// <summary>
    ///   Returns working memory consumed immediately by the current refresh's two balance displays.
    ///   The caller must consume the set before the next call replaces its contents.
    /// </summary>
    public HashSet<Compound> CalculateDayDependentCompounds(in CellProperties cell, IBiomeConditions biome,
        in ResolvedMicrobeTolerances tolerances, CompoundAmountType amountType, in CellSupplyLimits cellSupplyLimits)
    {
        compoundSources.Clear();
        ProcessSystem.CalculateInputCompoundsNeededForOutputs(cell.Organelles, biome, tolerances, cell.Specialization,
            amountType, true, cellSupplyLimits.ForAmountType(amountType), compoundSources);

        biome.GetProducedCompoundsThatDependOnVarying(compoundSources, compoundsThatDependOnDay);
        return compoundsThatDependOnDay;
    }

    public List<ProcessSpeedInformation> CalculateProcessStatistics(IReadOnlyList<OrganelleTemplate> organelles,
        List<TweakedProcess> processes, in ResolvedMicrobeTolerances tolerances, EnergyBalanceInfoFull energyBalance,
        IBiomeConditions biome, float sizePenalty, in CellSupplyLimits cellSupplyLimits)
    {
        var limits = cellSupplyLimits.ForAmountType(CompoundAmountType.Current);

        // Empty list to later fill
        var processStatistics = new List<ProcessSpeedInformation>();

        float consumptionProductionRatio = energyBalance.TotalConsumption / energyBalance.TotalProduction;

        var specialization =
            MicrobeInternalCalculations.CalculateSpecializationBonus(organelles, specializationWorkMemory) *
            sizePenalty;

        var speedModifier = tolerances.ProcessSpeedModifier * specialization;

        foreach (var process in processes)
        {
            // This requires the inputs to be in the biome (or made by the organism itself) to give a realistic
            // prediction of how fast the processes *might* run once swimming around in the stage.
            var singleProcess = ProcessSystem.CalculateProcessMaximumSpeed(process, speedModifier,
                biome, CompoundAmountType.Current, limits);

            // If produces more ATP than consumes, lower down production for inputs and for outputs,
            // otherwise use maximum production values (this matches the equilibrium display mode and what happens
            // in the game once exiting the editor)
            if (consumptionProductionRatio < 1.0f)
            {
                singleProcess.ScaleSpeed(consumptionProductionRatio, processSpeedWorkMemory);
            }

            processStatistics.Add(singleProcess);
        }

        return processStatistics;
    }

    /// <summary>
    ///   The main cell's derived properties, computed before reading the editor's environmental tolerances.
    ///   This borrows the organelles for the current refresh; it is not an immutable cell snapshot.
    /// </summary>
    public readonly record struct CellProperties(IReadOnlyList<OrganelleTemplate> Organelles,
        Vector3 MaximumMovementDirection, float Specialization);

    /// <summary>
    ///   Self-supply limits of the edited cell. Borrows working memory of the calculator for the current refresh.
    /// </summary>
    /// <param name="Limits">The limits of the whole organism</param>
    /// <param name="Group">The group of the edited cell in <paramref name="Limits"/></param>
    public readonly record struct CellSupplyLimits(EditorSupplyLimits Limits, int Group)
    {
        public SelfSupplyLimits ForAmountType(CompoundAmountType amountType)
        {
            return Limits.GetForAmountType(amountType, Group);
        }
    }
}
