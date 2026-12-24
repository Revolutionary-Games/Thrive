using System.Collections.Generic;
using AutoEvo;
using GdUnit4;
using Systems;
using static GdUnit4.Assertions;
using static SimulationCacheTestFixtures;

[TestSuite]
[RequireGodotRuntime]
public class SimulationCachePredationToolsRawScoresTests
{
    /// <summary>
    ///   Clearing the cache applies the new specialisation to toxin production. Without pulling cilia,
    ///   the same increase leaves the pulling modifier neutral.
    /// </summary>
    [TestCase]
    public void MicrobeOxygenMetabolismInhibitorScoreUsesSpecializationAndCache()
    {
        const float noSpecializationBonus = 1.0f;
        const float specializedBonus = 2.0f;

        var cache = CreateCache();
        var species = CreateMicrobeWithOxygenMetabolismInhibitor(103, noSpecializationBonus);

        var initial = cache.GetPredationToolsRawScores(species);
        AssertMicrobeOxygenInhibitorToxinScores(initial, 3467572.0f, 3294193.0f);

        species.CellTypeSpecializationBonus = specializedBonus;

        var cached = cache.GetPredationToolsRawScores(species);
        AssertThat(cached.OxygenMetabolismInhibitorScore)
            .IsEqual(initial.OxygenMetabolismInhibitorScore);
        AssertMicrobeOxygenInhibitorToxinScores(cached, 3467572.0f, 3294193.0f);

        cache.Clear();

        var recomputed = cache.GetPredationToolsRawScores(species);
        AssertThat(recomputed.OxygenMetabolismInhibitorScore).IsEqualApprox(
            initial.OxygenMetabolismInhibitorScore * specializedBonus / noSpecializationBonus,
            1.0f);
        AssertMicrobeOxygenInhibitorToxinScores(recomputed, 6935144.0f, 6588386.0f);
        AssertThat(recomputed.PullingCiliaModifier).IsEqual(1.0f);
    }

    /// <summary>
    ///   A cytotoxin cell type contributes only after placement. Increasing the specialisation of a placed
    ///   oxytoxy producer changes its own toxin score and preserves the cytotoxin contribution.
    /// </summary>
    [TestCase]
    public void MulticellularRawScoresIgnoreUnusedCellTypes()
    {
        var cache = CreateCache();
        var (species, oxytoxyCellType) = CreateMulticellularSpecies(103);

        // Normalize the manually assigned characterization bonuses before comparing mutation results.
        species.OnEdited();
        var baseline = cache.GetPredationToolsRawScores(species);

        var simulationParameters = SimulationParameters.Instance;
        var unusedCellType = CreateCytotoxinCellType(simulationParameters);
        species.ModifiableCellTypes.Add(unusedCellType);
        species.OnEdited();
        cache.Clear();

        var withUnusedCellType = cache.GetPredationToolsRawScores(species);
        AssertThat(withUnusedCellType.CytotoxinScore).IsEqual(0.0f);
        AssertThat(withUnusedCellType.OxytoxyScore).IsEqual(baseline.OxytoxyScore);
        AssertRawBits(withUnusedCellType, baseline);

        species.ModifiableGameplayCells.AddFast(new CellTemplate(unusedCellType, new Hex(1, 1), 0),
            new List<Hex>(), new List<Hex>());

        var editorCells = species.ModifiableEditorCells;
        editorCells.Clear();
        MulticellularLayoutHelpers.GenerateEditorLayoutFromGameplayLayout(editorCells, species.ModifiableGameplayCells,
            new List<Hex>(), new List<Hex>());
        species.OnEdited();
        cache.Clear();

        var withPlacedCellType = cache.GetPredationToolsRawScores(species);
        AssertThat(withPlacedCellType.CytotoxinScore > 0.0f).IsTrue();
        AssertThat(withPlacedCellType.OxytoxyScore).IsEqual(withUnusedCellType.OxytoxyScore);

        oxytoxyCellType.CellTypeSpecializationBonus *= 2.0f;
        cache.Clear();

        var withSpecialisation = cache.GetPredationToolsRawScores(species);
        AssertThat(withSpecialisation.OxytoxyScore).IsNotEqual(withPlacedCellType.OxytoxyScore);
        AssertThat(withSpecialisation.CytotoxinScore).IsEqual(withPlacedCellType.CytotoxinScore);
    }

    [TestCase(ToxinType.Cytotoxin)]
    [TestCase(ToxinType.OxygenMetabolismInhibitor)]
    [TestCase(ToxinType.Macrolide)]
    [TestCase(ToxinType.ChannelInhibitor)]
    public void MulticellularToxicityStaysWithEmittingCells(ToxinType otherToxinType)
    {
        var toxin = CreateToxin(new Hex(0, 4), ToxinType.Oxytoxy, 0.25f);
        var oxytoxy = CreateCellType("Oxytoxy", "single", CreateOrganelle("cytoplasm", new Hex(0, 0)), toxin);
        var otherToxins = CreateCellType("OtherToxins", "single", CreateOrganelle("cytoplasm", new Hex(0, 0)),
            CreateToxin(new Hex(0, 4), otherToxinType, 0.25f));
        var species = CreateMulticellular(106, "ToxicityIsolation", (oxytoxy, new Hex(0, 0)),
            (otherToxins, new Hex(1, 0)));
        var cache = CreateCache();
        var baseline = cache.GetPredationToolsRawScores(species);

        toxin.ModifiableUpgrades!.CustomUpgradeData = new ToxinUpgrades(ToxinType.Oxytoxy, 0.75f);
        AssertRawBits(cache.GetPredationToolsRawScores(species), baseline);
        cache.Clear();

        var changed = cache.GetPredationToolsRawScores(species);
        var expectedMultiplier = MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(0.75f, ToxinType.Oxytoxy) /
            MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(0.25f, ToxinType.Oxytoxy);
        AssertThat(changed.OxytoxyScore).IsEqualApprox(baseline.OxytoxyScore * expectedMultiplier, 1.0f);
        AssertThat(changed.CytotoxinScore).IsEqual(baseline.CytotoxinScore);
        AssertThat(changed.OxygenMetabolismInhibitorScore).IsEqual(baseline.OxygenMetabolismInhibitorScore);
        AssertThat(changed.MacrolideScore).IsEqual(baseline.MacrolideScore);
        AssertThat(changed.ChannelInhibitorScore).IsEqual(baseline.ChannelInhibitorScore);
        AssertThat(changed.AverageToxicity).IsEqual(0.5f);
        AssertRawBits(CreateCache().GetPredationToolsRawScores(species), changed);
    }

    [TestCase]
    public void MulticellularSharedToxinAddsIndependentlyModifiedContributions()
    {
        var first = CreateCellType("First", "single", CreateOrganelle("cytoplasm", new Hex(0, 0)),
            CreateToxin(new Hex(0, 4), ToxinType.Oxytoxy, 0.25f));
        var secondToxin = CreateToxin(new Hex(0, 4), ToxinType.Oxytoxy, 0.25f);
        var second = CreateCellType("Second", "single", CreateOrganelle("cytoplasm", new Hex(0, 0)), secondToxin);
        var species = CreateMulticellular(107, "SharedToxin", (first, new Hex(0, 0)), (second, new Hex(1, 0)));
        var cache = CreateCache();

        // Observe each contribution in the same body plan, without changing adjacency or toxin organelle counts.
        first.CellTypeSpecializationBonus = 1.0f;
        second.CellTypeSpecializationBonus = 0.0f;
        var firstContribution = cache.GetPredationToolsRawScores(species).OxytoxyScore;
        first.CellTypeSpecializationBonus = 0.0f;
        second.CellTypeSpecializationBonus = 2.0f;
        cache.Clear();
        var secondContribution = cache.GetPredationToolsRawScores(species).OxytoxyScore;

        first.CellTypeSpecializationBonus = 1.0f;
        secondToxin.ModifiableUpgrades!.CustomUpgradeData = new ToxinUpgrades(ToxinType.Oxytoxy, 0.75f);
        cache.Clear();
        var combined = cache.GetPredationToolsRawScores(species);
        var secondMultiplier = MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(0.75f, ToxinType.Oxytoxy) /
            MicrobeEmissionSystem.ToxinAmountMultiplierFromToxicity(0.25f, ToxinType.Oxytoxy);
        AssertThat(combined.OxytoxyScore).IsEqualApprox(
            firstContribution + secondContribution * secondMultiplier, 1.0f);
        AssertThat(combined.AverageToxicity).IsEqual(0.5f);
    }

    [TestCase]
    public void MulticellularMixedToxinsUseCellAverageAndEqualTypeShares()
    {
        var firstOxytoxy = CreateToxin(new Hex(0, 4), ToxinType.Oxytoxy, 0.0f);
        var secondOxytoxy = CreateToxin(new Hex(4, 0), ToxinType.Oxytoxy, 0.75f);
        var cytotoxin = CreateToxin(new Hex(-4, 0), ToxinType.Cytotoxin, 0.0f);
        var cell = CreateCellType("MixedToxins", "single", CreateOrganelle("cytoplasm", new Hex(0, 0)),
            firstOxytoxy, secondOxytoxy, cytotoxin);
        var species = CreateMulticellular(108, "MixedToxins", (cell, new Hex(0, 0)));
        var cache = CreateCache();
        var mixed = cache.GetPredationToolsRawScores(species);

        // Two oxytoxy vacuoles still get one turn in the cycle, just like the single cytotoxin vacuole.
        var oxytoxyMultiplier = Constants.OXYTOXY_DAMAGE / Constants.CYTOTOXIN_DAMAGE *
            Constants.AUTO_EVO_ARTIFICIAL_UPGRADE_BONUS;
        AssertThat(mixed.OxytoxyScore).IsEqualApprox(mixed.CytotoxinScore * oxytoxyMultiplier, 1.0f);
        AssertThat(mixed.AverageToxicity).IsEqual(0.25f);

        firstOxytoxy.ModifiableUpgrades!.CustomUpgradeData = new ToxinUpgrades(ToxinType.Oxytoxy, 0.25f);
        secondOxytoxy.ModifiableUpgrades!.CustomUpgradeData = new ToxinUpgrades(ToxinType.Oxytoxy, 0.25f);
        cytotoxin.ModifiableUpgrades!.CustomUpgradeData = new ToxinUpgrades(ToxinType.Cytotoxin, 0.25f);
        cache.Clear();
        AssertRawBits(cache.GetPredationToolsRawScores(species), mixed);
    }

    /// <summary>
    ///   Toxin types are produced at different rates, so the scores need to use the processes of the active upgrade.
    /// </summary>
    [TestCase("oxytoxy", "macrolideSynthesis", "channelInhibitorSynthesis", false)]
    [TestCase("oxytoxy", "macrolideSynthesis", "channelInhibitorSynthesis", true)]
    [TestCase("oxytoxyProteins", "bacterial_macrolideSynthesis", "bacterial_channelInhibitorSynthesis", false)]
    [TestCase("oxytoxyProteins", "bacterial_macrolideSynthesis", "bacterial_channelInhibitorSynthesis", true)]
    public void ToxinScoresUseUpgradedProduction(string organelle, string macrolideProcess,
        string channelInhibitorProcess, bool multicellular)
    {
        var macrolide = GetToxinScores(organelle, ToxinType.Macrolide, multicellular);
        var channelInhibitor = GetToxinScores(organelle, ToxinType.ChannelInhibitor, multicellular);

        AssertThat(channelInhibitor.ChannelInhibitorScore).IsGreater(0.0f);
        AssertThat(macrolide.MacrolideScore / channelInhibitor.ChannelInhibitorScore).IsEqualApprox(
            GetToxinOutput(macrolideProcess) / GetToxinOutput(channelInhibitorProcess), 0.001f);
    }

    /// <summary>
    ///   Only the two aligned jets contribute their specialised scores. A misaligned jet and a support cell
    ///   without jets must neither add propulsion nor dilute it.
    /// </summary>
    [TestCase]
    public void MulticellularSlimeJetScoreIsWeightedByJetContribution()
    {
        var cache = CreateCache();
        var simulationParameters = SimulationParameters.Instance;
        var alignedCellType = CreateSlimeJetCellType(simulationParameters, "Aligned", new Hex(0, 4), new Hex(0, 3));
        var misalignedCellType = CreateSlimeJetCellType(simulationParameters, "Misaligned", new Hex(4, 0));
        var species = CreateSlimeJetSpecies(105,
            (alignedCellType, new Hex(0, 0)),
            (misalignedCellType, new Hex(3, 0)),
            (CreateSupportCellType(simulationParameters), new Hex(1, 1)));
        alignedCellType.CellTypeSpecializationBonus = 2.0f;
        misalignedCellType.CellTypeSpecializationBonus = 3.0f;

        var scores = cache.GetPredationToolsRawScores(species);

        AssertThat(scores.SlimeJetScore).IsEqual(Constants.AUTO_EVO_SLIME_JET_SCORE * 4.0f);
    }

    private static MicrobeSpecies CreateMicrobeWithOxygenMetabolismInhibitor(uint id,
        float specializationBonus)
    {
        var simulationParameters = SimulationParameters.Instance;
        var species = new MicrobeSpecies(id, "Regression", "OxygenInhibitor")
        {
            IsBacteria = true,
            MembraneType = simulationParameters.GetMembrane("single"),
        };

        species.Organelles.Add(CreateOrganelle("cytoplasm", new Hex(0, 0)));
        species.Organelles.Add(CreateToxin(new Hex(-4, 0), ToxinType.Oxytoxy, 0.25f));
        species.Organelles.Add(CreateToxin(new Hex(4, 0), ToxinType.OxygenMetabolismInhibitor, 0.25f));
        species.OnEdited();
        species.CellTypeSpecializationBonus = specializationBonus;

        return species;
    }

    private static SimulationCache.PredationToolsRawScores GetToxinScores(string organelle, ToxinType type,
        bool multicellular)
    {
        var toxin = CreateOrganelle(organelle, new Hex(0, 4), ToxinUpgradeNames.ToxinNameFromType(type));
        toxin.ModifiableUpgrades!.CustomUpgradeData = new ToxinUpgrades(type, 0);

        if (multicellular)
        {
            var cellType = CreateCellType("Toxin", "single", CreateOrganelle("cytoplasm", new Hex(0, 0)), toxin);
            return CreateCache().GetPredationToolsRawScores(
                CreateMulticellular(109, "UpgradedToxin", (cellType, new Hex(0, 0))));
        }

        var species = CreateMicrobe(109, "UpgradedToxin", "single", "cytoplasm");
        species.Organelles.Add(toxin);
        species.OnEdited();
        return CreateCache().GetPredationToolsRawScores(species);
    }

    private static float GetToxinOutput(string process)
    {
        var simulationParameters = SimulationParameters.Instance;
        return simulationParameters.GetBioProcess(process).Outputs[
            simulationParameters.GetCompoundDefinition(Compound.Oxytoxy)];
    }

    private static (MulticellularSpecies Species, CellType ContributingCellType) CreateMulticellularSpecies(uint id)
    {
        var simulationParameters = SimulationParameters.Instance;
        var contributingCellType = new CellType(simulationParameters.GetMembrane("single"))
        {
            CellTypeName = "PredationTools",
        };
        AddPredationToolOrganelles(contributingCellType.ModifiableOrganelles);

        var supportingCellType = new CellType(simulationParameters.GetMembrane("single"))
        {
            CellTypeName = "Support",
        };
        supportingCellType.ModifiableOrganelles.Add(CreateOrganelle("cytoplasm", new Hex(0, 0)));

        var species = new MulticellularSpecies(id, "Characterization", "RawScoreMulticellular");
        species.ModifiableCellTypes.Add(contributingCellType);
        species.ModifiableCellTypes.Add(supportingCellType);
        species.ModifiableGameplayCells.AddFast(new CellTemplate(contributingCellType, new Hex(0, 0), 0),
            new List<Hex>(), new List<Hex>());
        species.ModifiableGameplayCells.AddFast(new CellTemplate(contributingCellType, new Hex(1, 0), 0),
            new List<Hex>(), new List<Hex>());
        species.ModifiableGameplayCells.AddFast(new CellTemplate(supportingCellType, new Hex(0, 1), 0),
            new List<Hex>(), new List<Hex>());
        species.OnEdited();

        contributingCellType.CellTypeSpecializationBonus = 1.5f;
        supportingCellType.CellTypeSpecializationBonus = 0.75f;

        return (species, contributingCellType);
    }

    private static CellType CreateCytotoxinCellType(SimulationParameters simulationParameters)
    {
        var cellType = new CellType(simulationParameters.GetMembrane("single"))
        {
            CellTypeName = "Cytotoxin",
        };
        cellType.ModifiableOrganelles.Add(CreateOrganelle("cytoplasm", new Hex(0, 0)));

        var cytotoxin = CreateToxin(new Hex(-4, 0), ToxinType.Oxytoxy, 0.25f);
        var cytotoxinUpgrades = cytotoxin.ModifiableUpgrades!;
        cytotoxinUpgrades.ModifiableUnlockedFeatures.Clear();
        cytotoxinUpgrades.CustomUpgradeData = new ToxinUpgrades(ToxinType.Cytotoxin, 0.25f);
        cellType.ModifiableOrganelles.Add(cytotoxin);

        return cellType;
    }

    private static MulticellularSpecies CreateSlimeJetSpecies(uint id,
        params (CellType CellType, Hex Position)[] cells)
    {
        var species = new MulticellularSpecies(id, "Regression", $"SlimeJet{id}");

        foreach (var (cellType, position) in cells)
        {
            species.ModifiableCellTypes.Add(cellType);
            species.ModifiableGameplayCells.AddFast(new CellTemplate(cellType, position, 0),
                new List<Hex>(), new List<Hex>());
        }

        species.OnEdited();
        return species;
    }

    private static CellType CreateSlimeJetCellType(SimulationParameters simulationParameters, string name,
        params Hex[] slimeJetPositions)
    {
        var cellType = new CellType(simulationParameters.GetMembrane("single"))
        {
            CellTypeName = name,
        };
        cellType.ModifiableOrganelles.Add(CreateOrganelle("cytoplasm", new Hex(0, 0)));

        foreach (var slimeJetPosition in slimeJetPositions)
            cellType.ModifiableOrganelles.Add(CreateOrganelle("slimeJet", slimeJetPosition));

        return cellType;
    }

    private static CellType CreateSupportCellType(SimulationParameters simulationParameters)
    {
        var cellType = new CellType(simulationParameters.GetMembrane("single"))
        {
            CellTypeName = "Support",
        };
        cellType.ModifiableOrganelles.Add(CreateOrganelle("cytoplasm", new Hex(0, 0)));
        return cellType;
    }

    private static void AddPredationToolOrganelles(OrganelleLayout<OrganelleTemplate> organelles)
    {
        organelles.Add(CreateOrganelle("cytoplasm", new Hex(0, 0)));
        organelles.Add(CreateOrganelle("pilus", new Hex(0, -4)));
        organelles.Add(CreateOrganelle("slimeJet", new Hex(0, 4)));
        organelles.Add(CreateOrganelle("cilia", new Hex(4, 0),
            CiliaComponent.CILIA_PULL_UPGRADE_NAME));
        organelles.Add(CreateToxin(new Hex(-4, 0), ToxinType.Oxytoxy, 0.25f));
    }

    private static void AssertMicrobeOxygenInhibitorToxinScores(SimulationCache.PredationToolsRawScores scores,
        float expectedOxytoxyScore,
        float expectedOxygenMetabolismInhibitorScore)
    {
        AssertThat(scores.AverageToxicity).IsEqual(0.25f);
        AssertThat(scores.OxytoxyScore).IsEqual(expectedOxytoxyScore);
        AssertThat(scores.CytotoxinScore).IsEqual(0.0f);
        AssertThat(scores.MacrolideScore).IsEqual(0.0f);
        AssertThat(scores.ChannelInhibitorScore).IsEqual(0.0f);
        AssertThat(scores.OxygenMetabolismInhibitorScore).IsEqual(expectedOxygenMetabolismInhibitorScore);
    }
}
