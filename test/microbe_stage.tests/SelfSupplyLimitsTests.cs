using System;
using System.Collections.Generic;
using GdUnit4;
using Godot;
using Systems;
using static GdUnit4.Assertions;

/// <summary>
///   Tests that processes using compounds not present in the environment are limited by how much of those compounds
///   the organism makes itself
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class SelfSupplyLimitsTests
{
    private const float TOLERANCE = 0.0001f;

    [TestCase]
    public void SelfSupply_PhotosynthesisFeedsGlycolysisWhenPatchHasNoGlucose()
    {
        var organelles = CreateOrganelles(("chloroplast", 1), ("cytoplasm", 1));
        var biome = CreateBiomeWithoutGlucose();

        var limits = SelfSupplySolver.CalculateForCell(organelles, 1, biome, CompoundAmountType.Biome);

        var production = GlucoseOutput("photosynthesis", "chloroplast", 1);
        var demand = GlucoseInput("glycolysis_cytoplasm", "cytoplasm", 1);
        var expectedLimit = MathF.Min(1, production / demand);

        AssertThat(expectedLimit).IsGreater(0.0f);
        AssertThat(GetLimit(limits, "glycolysis_cytoplasm").Limit).IsEqualApprox(expectedLimit, TOLERANCE);
        AssertThat(GetLimit(limits, "photosynthesis").Limit).IsEqual(1.0f);

        AssertThat(limits.TryGetCompoundSupply(Compound.Glucose, out var supply)).IsTrue();
        AssertThat(supply.Production).IsEqualApprox(production, TOLERANCE);
        AssertThat(supply.Demand).IsEqualApprox(demand, TOLERANCE);

        // Without the limits the cell can't get any ATP as the patch has no glucose
        var withoutLimits = CalculateEnergyBalance(organelles, biome, CompoundAmountType.Biome, null);
        var withLimits = CalculateEnergyBalance(organelles, biome, CompoundAmountType.Biome, limits);

        AssertThat(withoutLimits.TotalProduction).IsEqual(0.0f);
        AssertThat(withLimits.TotalProduction).IsEqualApprox(
            AtpOutput("glycolysis_cytoplasm", "cytoplasm", 1) * expectedLimit, TOLERANCE);
    }

    [TestCase]
    public void SelfSupply_ConsumersShareInsufficientProductionEqually()
    {
        var organelles = CreateOrganelles(("chloroplast", 1), ("mitochondrion", 10), ("cytoplasm", 2));
        var biome = CreateBiomeWithoutGlucose();

        var limits = SelfSupplySolver.CalculateForCell(organelles, 1, biome, CompoundAmountType.Biome);

        var production = GlucoseOutput("photosynthesis", "chloroplast", 1);
        var demand = GlucoseInput("respiration", "mitochondrion", 10) +
            GlucoseInput("glycolysis_cytoplasm", "cytoplasm", 2);
        var expectedLimit = production / demand;

        AssertThat(expectedLimit).IsLess(1.0f);

        var respirationLimit = GetLimit(limits, "respiration");
        AssertThat(respirationLimit.Limit).IsEqualApprox(expectedLimit, TOLERANCE);
        AssertThat(respirationLimit.LimitingCompound).IsEqual(Compound.Glucose);
        AssertThat(GetLimit(limits, "glycolysis_cytoplasm").Limit).IsEqualApprox(expectedLimit, TOLERANCE);

        // The limited processes use exactly what is produced
        var balances = new Dictionary<Compound, CompoundBalance>();
        ProcessSystem.ComputeCompoundBalance(organelles, biome, CreateTolerances(), 1, CompoundAmountType.Biome,
            true, limits, balances);

        AssertThat(balances[Compound.Glucose].Balance).IsEqualApprox(0, TOLERANCE);

        // And the process speed information shows what the limiting compound is
        var respiration = SimulationParameters.Instance.GetBioProcess("respiration");
        var speed = ProcessSystem.CalculateProcessMaximumSpeed(new TweakedProcess(respiration), 1, biome,
            CompoundAmountType.Biome, limits);

        AssertThat(speed.CurrentSpeed).IsEqualApprox(expectedLimit, TOLERANCE);
        AssertThat(speed.LimitingCompounds).Contains(Compound.Glucose);
    }

    [TestCase]
    public void SelfSupply_ChainsOfSelfMadeCompoundsAreFollowed()
    {
        // Sunlight -> hydrogen sulfide -> glucose -> ATP with neither of the middle compounds in the patch
        var makeSulfide = CreateProcess((Compound.Sunlight, 1), (Compound.Hydrogensulfide, 1));
        var makeGlucose = CreateProcess((Compound.Hydrogensulfide, 1), (Compound.Glucose, 1));
        var useGlucose = CreateProcess((Compound.Glucose, 1), (Compound.ATP, 1));

        var solver = new SelfSupplySolver();
        solver.Begin(CreateBiomeWithoutGlucose());
        solver.AddProcess(new TweakedProcess(makeSulfide), 1, 0);
        solver.AddProcess(new TweakedProcess(makeGlucose, 2), 1, 0);
        solver.AddProcess(new TweakedProcess(useGlucose), 1, 0);

        var limits = new SelfSupplyLimits();
        solver.Solve(CompoundAmountType.Biome, limits);

        AssertThat(GetLimit(limits, makeSulfide).Limit).IsEqual(1.0f);

        // Half of the needed sulfide is made, which results in exactly enough glucose
        AssertThat(GetLimit(limits, makeGlucose).Limit).IsEqualApprox(0.5f, TOLERANCE);
        AssertThat(GetLimit(limits, makeGlucose).LimitingCompound).IsEqual(Compound.Hydrogensulfide);
        AssertThat(GetLimit(limits, useGlucose).Limit).IsEqualApprox(1.0f, TOLERANCE);
    }

    [TestCase]
    public void SelfSupply_ClosedLoopWithoutOutsideSourceDoesNotRun()
    {
        var glucoseToIron = CreateProcess((Compound.Glucose, 1), (Compound.Iron, 1));
        var ironToGlucose = CreateProcess((Compound.Iron, 1), (Compound.Glucose, 2));

        var biome = CreateBiomeWithoutGlucose();

        var solver = new SelfSupplySolver();
        solver.Begin(biome);
        solver.AddProcess(new TweakedProcess(glucoseToIron), 1, 0);
        solver.AddProcess(new TweakedProcess(ironToGlucose), 1, 0);

        var limits = new SelfSupplyLimits();
        solver.Solve(CompoundAmountType.Biome, limits);

        AssertThat(GetLimit(limits, glucoseToIron).Limit).IsEqual(0.0f);
        AssertThat(GetLimit(limits, ironToGlucose).Limit).IsEqual(0.0f);
    }

    [TestCase]
    public void SelfSupply_SharedCompoundsArePooledBetweenCellTypes()
    {
        var producer = CreateOrganelles(("chloroplast", 1));
        var consumer = CreateOrganelles(("cytoplasm", 1));

        var solver = new SelfSupplySolver();
        solver.Begin(CreateBiomeWithoutGlucose());

        // Two producer cells and three consumer cells
        solver.AddOrganelles(producer, 2, 0);
        solver.AddOrganelles(consumer, 3, 1);

        var limits = new SelfSupplyLimits();
        solver.Solve(CompoundAmountType.Biome, limits);

        var expectedLimit = MathF.Min(1, GlucoseOutput("photosynthesis", "chloroplast", 2) /
            GlucoseInput("glycolysis_cytoplasm", "cytoplasm", 3));

        AssertThat(limits.GroupCount).IsEqual(2);
        AssertThat(GetLimit(limits.GetGroupLimits(1), "glycolysis_cytoplasm").Limit)
            .IsEqualApprox(expectedLimit, TOLERANCE);
        AssertThat(GetLimit(limits, "glycolysis_cytoplasm").Limit).IsEqualApprox(expectedLimit, TOLERANCE);
        AssertThat(limits.GetGroupLimits(1).TryGetCompoundSupply(Compound.Glucose, out var supply)).IsTrue();
        AssertThat(supply.Shared).IsTrue();
    }

    [TestCase]
    public void SelfSupply_NonSharedCompoundsStayInTheirCellType()
    {
        // Radiation can't be distributed in a colony, so only the cell type making it can use it
        var makeRadiation = CreateProcess((Compound.Sunlight, 1), (Compound.Radiation, 1));
        var useRadiation = CreateProcess((Compound.Radiation, 1), (Compound.ATP, 1));

        var solver = new SelfSupplySolver();
        solver.Begin(CreateBiomeWithoutGlucose());
        solver.AddProcess(new TweakedProcess(makeRadiation), 1, 0);
        solver.AddProcess(new TweakedProcess(useRadiation), 1, 0);
        solver.AddProcess(new TweakedProcess(useRadiation), 1, 1);

        var limits = new SelfSupplyLimits();
        solver.Solve(CompoundAmountType.Biome, limits);

        AssertThat(GetLimit(limits.GetGroupLimits(0), useRadiation).Limit).IsEqual(1.0f);
        AssertThat(GetLimit(limits.GetGroupLimits(1), useRadiation).Limit).IsEqual(0.0f);

        // The organism level limit is the average of the cell types weighted by the process speed
        AssertThat(GetLimit(limits, useRadiation).Limit).IsEqualApprox(0.5f, TOLERANCE);
    }

    [TestCase(1000000.0f)]
    [TestCase(0.0f)]
    [TestCase(-1.0f)]
    public void SelfSupply_CurrentTimeUsesStorageDuringNight(float capacity)
    {
        var organelles = CreateOrganelles(("chloroplast", 4), ("cytoplasm", 1));
        var biome = CreateBiomeWithoutGlucose();
        biome.CurrentCompoundAmounts[Compound.Sunlight] = default(BiomeCompoundProperties);
        biome.MinimumCompounds[Compound.Sunlight] = default(BiomeCompoundProperties);

        var settings = new WorldGenerationSettings();
        AssertThat(settings.DayNightCycleEnabled).IsTrue();

        var daySeconds = settings.DayLength * settings.DaytimeFraction;
        var nightSeconds = settings.DayLength * (1 - settings.DaytimeFraction);

        var production = GlucoseOutput("photosynthesis", "chloroplast", 4);
        var demand = GlucoseInput("glycolysis_cytoplasm", "cytoplasm", 1);
        AssertThat(production).IsGreater(demand);

        // Negative capacity in the test data means a capacity just enough for a third of the night
        if (capacity < 0)
            capacity = demand * nightSeconds / 3;

        // Glucose made during the day is stored (limited by capacity) and spread over the night
        var stored = MathF.Min(capacity, (production - demand) * daySeconds);
        var expectedLimit = MathF.Min(1, stored / nightSeconds / demand);

        var solver = new SelfSupplySolver();
        solver.Begin(biome);
        solver.AddOrganelles(organelles, 1, 0);

        var day = new SelfSupplyLimits();
        var nightDrain = new SelfSupplyLimits();
        var current = new SelfSupplyLimits();

        solver.SolveDayAndNightDrain(day, nightDrain);
        solver.SolveCurrentWithStorage(day, null, new Dictionary<Compound, float>(), capacity, settings, current);

        AssertThat(GetLimit(day, "glycolysis_cytoplasm").Limit).IsEqual(1.0f);
        AssertThat(GetLimit(current, "glycolysis_cytoplasm").Limit).IsEqualApprox(expectedLimit, TOLERANCE);

        // The night drain always assumes stored glucose, so that the night balance shows the glucose being used
        AssertThat(GetLimit(nightDrain, "glycolysis_cytoplasm").Limit).IsEqual(1.0f);

        var nightBalance = new Dictionary<Compound, CompoundBalance>();
        ProcessSystem.ComputeCompoundBalance(organelles, biome, CreateTolerances(), 1, CompoundAmountType.Minimum,
            true, nightDrain, nightBalance);
        AssertThat(nightBalance[Compound.Glucose].Balance).IsEqualApprox(-demand, TOLERANCE);
    }

    [TestCase]
    public void SelfSupply_SpecializedStorageAddsToNominalStorage()
    {
        var organelles = CreateOrganelles(("chloroplast", 4), ("cytoplasm", 1));
        var biome = CreateBiomeWithoutGlucose();
        biome.CurrentCompoundAmounts[Compound.Sunlight] = default(BiomeCompoundProperties);
        biome.MinimumCompounds[Compound.Sunlight] = default(BiomeCompoundProperties);

        var settings = new WorldGenerationSettings();
        var daySeconds = settings.DayLength * settings.DaytimeFraction;
        var nightSeconds = settings.DayLength * (1 - settings.DaytimeFraction);

        var production = GlucoseOutput("photosynthesis", "chloroplast", 4);
        var demand = GlucoseInput("glycolysis_cytoplasm", "cytoplasm", 1);

        // Normal storage for a third of the night and specialized glucose storage for a sixth more
        var nominalCapacity = demand * nightSeconds / 3;
        var glucoseCapacity = demand * nightSeconds / 6;

        // The day surplus must be enough to fill the storage for the storage to be the limit
        AssertThat((production - demand) * daySeconds).IsGreater(nominalCapacity + glucoseCapacity);

        var solver = new SelfSupplySolver();
        solver.Begin(biome);
        solver.AddOrganelles(organelles, 1, 0);

        var day = new SelfSupplyLimits();
        var nightDrain = new SelfSupplyLimits();
        solver.SolveDayAndNightDrain(day, nightDrain);

        var withoutSpecialized = new SelfSupplyLimits();
        solver.SolveCurrentWithStorage(day, null, new Dictionary<Compound, float>(), nominalCapacity, settings,
            withoutSpecialized);

        var withSpecialized = new SelfSupplyLimits();
        solver.SolveCurrentWithStorage(day, null,
            new Dictionary<Compound, float> { [Compound.Glucose] = glucoseCapacity }, nominalCapacity, settings,
            withSpecialized);

        AssertThat(GetLimit(withoutSpecialized, "glycolysis_cytoplasm").Limit).IsEqualApprox(1.0f / 3, TOLERANCE);

        // Like in the real compound storage, the specialized storage is in addition to the normal storage
        AssertThat(GetLimit(withSpecialized, "glycolysis_cytoplasm").Limit).IsEqualApprox(0.5f, TOLERANCE);
    }

    [TestCase]
    public void SelfSupply_StorageUsesSurplusLeftAtAtpEquilibrium()
    {
        // Enough mitochondria to use all the glucose at full speed (with one chloroplast and one mitochondrion
        // production and full speed use are exactly equal), but the cell makes much more ATP than it needs, so at
        // ATP equilibrium it has glucose left over to store for the night
        var production = GlucoseOutput("photosynthesis", "chloroplast", 1);
        var mitochondrionUse = GlucoseInput("respiration", "mitochondrion", 1);
        var mitochondria = Math.Max(1, (int)MathF.Ceiling(production / mitochondrionUse - TOLERANCE));

        var organelles = CreateOrganelles(("chloroplast", 1), ("mitochondrion", mitochondria));
        AssertThat(GlucoseInput("respiration", "mitochondrion", mitochondria))
            .IsGreaterEqual(production - TOLERANCE);

        var biome = CreateBiomeWithoutGlucose();
        biome.CurrentCompoundAmounts[Compound.Sunlight] = default(BiomeCompoundProperties);
        biome.MinimumCompounds[Compound.Sunlight] = default(BiomeCompoundProperties);

        var settings = new WorldGenerationSettings();
        var membrane = SimulationParameters.Instance.GetMembrane("single");

        // Using just the full speed demand there is no surplus to store
        var solver = new SelfSupplySolver();
        solver.Begin(biome);
        solver.AddOrganelles(organelles, 1, 0);

        var day = new SelfSupplyLimits();
        var nightDrain = new SelfSupplyLimits();
        var fullSpeedCurrent = new SelfSupplyLimits();
        solver.SolveDayAndNightDrain(day, nightDrain);

        var capacities = MicrobeInternalCalculations.GetTotalSpecificCapacity(organelles, 1, out var nominalCapacity);
        solver.SolveCurrentWithStorage(day, null, capacities, nominalCapacity, settings, fullSpeedCurrent);

        AssertThat(GetLimit(fullSpeedCurrent, "respiration").Limit).IsEqual(0.0f);

        // But at ATP equilibrium there is
        var dayBalances = new Dictionary<Compound, CompoundBalance>();
        MicrobeInternalCalculations.AddDayEquilibriumBalance(organelles, membrane, 1, CreateTolerances(), false,
            false, biome, settings, day.GetGroupLimits(0), dayBalances);
        AssertThat(dayBalances[Compound.Glucose].Balance).IsGreater(0.0f);

        var editorLimits = new EditorSupplyLimits();
        MicrobeInternalCalculations.CalculateCellSupplyLimits(organelles, membrane, 1, CreateTolerances(), false,
            false, biome, settings, editorLimits);

        AssertThat(GetLimit(editorLimits.Current, "respiration").Limit).IsGreater(0.0f);

        // The maximum speed allocation still uses the full speed demand
        AssertThat(GetLimit(editorLimits.Day, "respiration").Limit)
            .IsEqualApprox(MathF.Min(1, production / GlucoseInput("respiration", "mitochondrion", mitochondria)),
                TOLERANCE);
    }

    [TestCase]
    public void NightEquilibrium_UsesNightEnergyBalanceForStoredCompoundDrain()
    {
        // During the day the little glucose that is made limits the respiration, but at night stored glucose lets
        // all the mitochondria run, so the cell needs to throttle them much more to stay at ATP equilibrium
        var organelles = CreateOrganelles(("chloroplast", 1), ("mitochondrion", 10));
        AssertThat(GlucoseInput("respiration", "mitochondrion", 10))
            .IsGreater(GlucoseOutput("photosynthesis", "chloroplast", 1) * 2);

        var biome = CreateBiomeWithoutGlucose();
        biome.CurrentCompoundAmounts[Compound.Sunlight] = default(BiomeCompoundProperties);
        biome.MinimumCompounds[Compound.Sunlight] = default(BiomeCompoundProperties);

        var settings = new WorldGenerationSettings();
        var membrane = SimulationParameters.Instance.GetMembrane("single");
        var tolerances = CreateTolerances();

        var calculator = new CellEditorStatisticsCalculator();
        var cell = calculator.PrepareCell(organelles, 1);

        var editorLimits = new EditorSupplyLimits();
        MicrobeInternalCalculations.CalculateCellSupplyLimits(organelles, membrane, cell.Specialization, tolerances,
            false, true, biome, settings, editorLimits);
        var limits = new CellEditorStatisticsCalculator.CellSupplyLimits(editorLimits, 0);

        var dayEnergy = new EnergyBalanceInfoFull();
        calculator.CalculateEnergyBalance(cell, membrane, biome, tolerances, false, settings,
            CompoundAmountType.Biome, limits, dayEnergy);

        var nightEnergy = new EnergyBalanceInfoFull();
        calculator.CalculateEnergyBalance(cell, membrane, biome, tolerances, false, settings,
            CompoundAmountType.Minimum, limits, nightEnergy);

        AssertThat(nightEnergy.TotalProduction).IsGreater(dayEnergy.TotalProduction);
        AssertThat(nightEnergy.TotalProduction).IsGreater(nightEnergy.TotalConsumption);

        float nominal = 0;
        Dictionary<Compound, float>? specific = null;

        var withDayEnergy = calculator.CalculateCompoundBalance(cell, BalanceDisplayType.EnergyEquilibrium,
            CompoundAmountType.Minimum, biome, dayEnergy, ref specific, ref nominal, tolerances, limits);
        var withNightEnergy = calculator.CalculateCompoundBalance(cell, BalanceDisplayType.EnergyEquilibrium,
            CompoundAmountType.Minimum, biome, nightEnergy, ref specific, ref nominal, tolerances, limits);

        // At equilibrium the respiration makes exactly the needed ATP from the stored glucose
        var respiration = SimulationParameters.Instance.GetBioProcess("respiration");
        var glucosePerAtp = respiration.Inputs[SimulationParameters.GetCompound(Compound.Glucose)] /
            respiration.Outputs[SimulationParameters.GetCompound(Compound.ATP)];

        AssertThat(withNightEnergy[Compound.Glucose].Consumption)
            .IsEqualApprox(nightEnergy.TotalConsumption * glucosePerAtp, TOLERANCE);
        AssertThat(withDayEnergy[Compound.Glucose].Consumption)
            .IsGreater(withNightEnergy[Compound.Glucose].Consumption * 1.5f);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SelfSupply_StoredCompoundsOnlyReplaceMissingDaytimeProduction(bool night)
    {
        // A cell that has glucose to store at ATP equilibrium, but whose respiration is limited by glucose at full
        // speed
        var organelles = CreateOrganelles(("chloroplast", 1), ("mitochondrion", 10));
        AssertThat(GlucoseInput("respiration", "mitochondrion", 10))
            .IsGreater(GlucoseOutput("photosynthesis", "chloroplast", 1));

        var biome = CreateBiomeWithoutGlucose();
        if (night)
        {
            biome.CurrentCompoundAmounts[Compound.Sunlight] = default(BiomeCompoundProperties);
            biome.MinimumCompounds[Compound.Sunlight] = default(BiomeCompoundProperties);
        }

        var editorLimits = new EditorSupplyLimits();
        MicrobeInternalCalculations.CalculateCellSupplyLimits(organelles,
            SimulationParameters.Instance.GetMembrane("single"), 1, CreateTolerances(), false, false, biome,
            new WorldGenerationSettings(), editorLimits);

        var dayLimit = GetLimit(editorLimits.Day, "respiration").Limit;
        var currentLimit = GetLimit(editorLimits.Current, "respiration").Limit;

        AssertThat(dayLimit).IsLess(1.0f);

        if (night)
        {
            // Stored glucose is used at night, but not faster than it is made during the day
            AssertThat(currentLimit).IsGreater(0.0f);
            AssertThat(currentLimit).IsLessEqual(dayLimit + TOLERANCE);
        }
        else
        {
            // During the day nothing is taken from storage
            AssertThat(currentLimit).IsEqualApprox(dayLimit, TOLERANCE);
        }
    }

    [TestCase]
    public void SelfSupply_ProcessesNotKnownByLimitsRequireBiomeInputs()
    {
        var organelles = CreateOrganelles(("chloroplast", 1));
        var biome = CreateBiomeWithoutGlucose();
        var limits = SelfSupplySolver.CalculateForCell(organelles, 1, biome, CompoundAmountType.Biome);

        var respiration = SimulationParameters.Instance.GetBioProcess("respiration");
        AssertThat(limits.TryGetProcessLimit(respiration, out _)).IsFalse();
        AssertThat(ProcessSystem.CalculateProcessMaximumSpeed(new TweakedProcess(respiration), 1, biome,
            CompoundAmountType.Biome, limits).CurrentSpeed).IsEqual(0.0f);
    }

    [TestCase]
    public void UpgradedProcesses_AreUsedInBalancesAndSupplyLimits()
    {
        // The macrolide upgrade replaces the default toxin process of the toxin vacuole
        var toxin = SimulationCacheTestFixtures.CreateToxin(new Hex(0, 0), ToxinType.Macrolide);
        var upgradedProcesses = toxin.Definition.GetUpgradeProcesses(toxin.Upgrades!);

        AssertThat(upgradedProcesses).IsNotNull();
        AssertThat(upgradedProcesses![0].Process).IsNotEqual(toxin.Definition.RunnableProcesses[0].Process);
        AssertThat(ProcessSystem.GetOrganelleProcesses(toxin)).IsSame(upgradedProcesses);

        var organelles = new[] { toxin };
        var biome = CreateBiomeWithoutGlucose();
        var oxytoxy = SimulationParameters.GetCompound(Compound.Oxytoxy);
        var atp = SimulationParameters.GetCompound(Compound.ATP);

        float expectedToxin = 0;
        float expectedAtpUse = 0;
        foreach (var process in upgradedProcesses)
        {
            expectedToxin += process.Process.Outputs.GetValueOrDefault(oxytoxy) * process.Rate;
            expectedAtpUse += process.Process.Inputs.GetValueOrDefault(atp) * process.Rate;
        }

        AssertThat(expectedToxin).IsGreater(0.0f);

        var balances = new Dictionary<Compound, CompoundBalance>();
        ProcessSystem.ComputeCompoundBalance(organelles, biome, CreateTolerances(), 1, CompoundAmountType.Biome,
            true, null, balances);
        AssertThat(balances[Compound.Oxytoxy].Production).IsEqualApprox(expectedToxin, TOLERANCE);

        var limits = SelfSupplySolver.CalculateForCell(organelles, 1, biome, CompoundAmountType.Biome);
        AssertThat(limits.TryGetProcessLimit(upgradedProcesses[0].Process, out _)).IsTrue();

        var energy = CalculateEnergyBalance(organelles, biome, CompoundAmountType.Biome, limits);
        AssertThat(energy.TotalConsumptionStationary - energy.Osmoregulation)
            .IsEqualApprox(expectedAtpUse, TOLERANCE);
    }

    private static OrganelleTemplate[] CreateOrganelles(params (string Name, int Count)[] organelles)
    {
        var result = new List<OrganelleTemplate>();
        var parameters = SimulationParameters.Instance;

        foreach (var (name, count) in organelles)
        {
            for (int i = 0; i < count; ++i)
                result.Add(new OrganelleTemplate(parameters.GetOrganelleType(name), new Hex(result.Count * 4, 0), 0));
        }

        return result.ToArray();
    }

    /// <summary>
    ///   A biome where all environmental inputs of photosynthesis and respiration are at full speed but there is no
    ///   glucose
    /// </summary>
    private static BiomeConditions CreateBiomeWithoutGlucose()
    {
        var parameters = SimulationParameters.Instance;
        var photosynthesis = parameters.GetBioProcess("photosynthesis");
        var respiration = parameters.GetBioProcess("respiration");

        var compounds = new Dictionary<Compound, BiomeCompoundProperties>
        {
            [Compound.Sunlight] = new() { Ambient = 1 },
            [Compound.Carbondioxide] = new()
            {
                Ambient = photosynthesis.Inputs[SimulationParameters.GetCompound(Compound.Carbondioxide)],
            },
            [Compound.Oxygen] = new()
            {
                Ambient = respiration.Inputs[SimulationParameters.GetCompound(Compound.Oxygen)],
            },
        };

        return new BiomeConditions(compounds, null, null, null, null)
        {
            Chunks = new Dictionary<string, ChunkConfiguration>(),
        };
    }

    private static BioProcess CreateProcess((Compound Compound, float Amount) input,
        (Compound Compound, float Amount) output)
    {
        var process = new BioProcess { Name = "Test" };
        process.Inputs[SimulationParameters.GetCompound(input.Compound)] = input.Amount;
        process.Outputs[SimulationParameters.GetCompound(output.Compound)] = output.Amount;
        return process;
    }

    private static ResolvedMicrobeTolerances CreateTolerances()
    {
        return new ResolvedMicrobeTolerances
        {
            ProcessSpeedModifier = 1,
            OsmoregulationModifier = 1,
            HealthModifier = 1,
        };
    }

    private static EnergyBalanceInfoSimple CalculateEnergyBalance(OrganelleTemplate[] organelles,
        BiomeConditions biome, CompoundAmountType amountType, SelfSupplyLimits? limits)
    {
        var result = new EnergyBalanceInfoSimple();
        ProcessSystem.ComputeEnergyBalanceSimple(organelles, biome, CreateTolerances(), 1,
            SimulationParameters.Instance.GetMembrane("single"), Vector3.Zero, false, false,
            new WorldGenerationSettings(), amountType, limits, null, result);
        return result;
    }

    private static SelfSupplyLimits.ProcessLimit GetLimit(SelfSupplyLimits limits, string processName)
    {
        return GetLimit(limits, SimulationParameters.Instance.GetBioProcess(processName));
    }

    private static SelfSupplyLimits.ProcessLimit GetLimit(SelfSupplyLimits limits, BioProcess process)
    {
        AssertThat(limits.TryGetProcessLimit(process, out var limit)).IsTrue();
        return limit;
    }

    private static float ProcessRate(string processName, string organelleName)
    {
        return SimulationParameters.Instance.GetOrganelleType(organelleName).Processes![processName];
    }

    private static float GlucoseOutput(string processName, string organelleName, int count)
    {
        var process = SimulationParameters.Instance.GetBioProcess(processName);
        return process.Outputs[SimulationParameters.GetCompound(Compound.Glucose)] *
            ProcessRate(processName, organelleName) * count;
    }

    private static float GlucoseInput(string processName, string organelleName, int count)
    {
        var process = SimulationParameters.Instance.GetBioProcess(processName);
        return process.Inputs[SimulationParameters.GetCompound(Compound.Glucose)] *
            ProcessRate(processName, organelleName) * count;
    }

    private static float AtpOutput(string processName, string organelleName, int count)
    {
        var process = SimulationParameters.Instance.GetBioProcess(processName);
        return process.Outputs[SimulationParameters.GetCompound(Compound.ATP)] *
            ProcessRate(processName, organelleName) * count;
    }
}
