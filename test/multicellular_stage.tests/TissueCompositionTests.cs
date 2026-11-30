using System;
using System.Collections.Generic;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
///   Protects the shared tissue role classifier and the tissue composition view that multicellular and macroscopic
///   code are both meant to build on.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TissueCompositionTests
{
    [TestCase]
    public void RoleClassifier_DerivesRolesFromSingleOrganelles()
    {
        AssertThat(RolesOf("cytoplasm")).IsEqual(CellFunctionalRole.None);
        AssertThat(RolesOf("flagellum")).IsEqual(CellFunctionalRole.Movement);
        AssertThat(RolesOf("cilia")).IsEqual(CellFunctionalRole.Movement);
        AssertThat(RolesOf("pilus")).IsEqual(CellFunctionalRole.Defense);
        AssertThat(RolesOf("actomyosin")).IsEqual(CellFunctionalRole.Movement);
        AssertThat(RolesOf("bindingAgent")).IsEqual(CellFunctionalRole.None);
        AssertThat(RolesOf("nucleus")).IsEqual(CellFunctionalRole.None);
        AssertThat(RolesOf("slimeJet") & CellFunctionalRole.Defense).IsEqual(CellFunctionalRole.Defense);
        AssertThat(RolesOf("chemoreceptor")).IsEqual(CellFunctionalRole.Sensing);

        // Axons drive colony propulsion through axonPower, so they are functional movement tissue
        AssertThat(RolesOf("axon")).IsEqual(CellFunctionalRole.Movement);

        // Only the dedicated storage organelle counts. Incidental capacity on metabolic organelles must not make
        // every mitochondrion or chromatophore look like a storage tissue.
        AssertThat(RolesOf("vacuole")).IsEqual(CellFunctionalRole.Storage);
        AssertThat(CellFunctionalRoleCalculator.IsDedicatedStorage(
            SimulationParameters.Instance.GetOrganelleType("nucleus"))).IsFalse();
        AssertThat(CellFunctionalRoleCalculator.IsDedicatedStorage(
            SimulationParameters.Instance.GetOrganelleType("bindingAgent"))).IsFalse();
        AssertThat(RolesOf("mitochondrion")).IsEqual(CellFunctionalRole.None);
        AssertThat(RolesOf("chromatophore")).IsEqual(CellFunctionalRole.Photosynthesis);
        AssertThat(RolesOf("oxytoxy")).IsEqual(CellFunctionalRole.Defense);
    }

    [TestCase]
    public void RoleClassifier_CombinesRolesOfOneCell()
    {
        var cellType = CreateCellType("Combined", "cytoplasm", "flagellum", "pilus", "chemoreceptor");
        var roles = CellFunctionalRoleCalculator.CalculateFromCell(cellType);

        AssertThat(roles).IsEqual(CellFunctionalRole.Movement | CellFunctionalRole.Defense |
            CellFunctionalRole.Sensing);
        AssertThat(CellFunctionalRoleCalculator.CountRoles(roles)).IsEqual(3);
        AssertThat(new List<CellFunctionalRole>(CellFunctionalRoleCalculator.Split(roles)).Count).IsEqual(3);
    }

    [TestCase]
    public void TissueComposition_CountsTypesAndRolesOfMulticellularBody()
    {
        var mover = CreateCellType("Mover", "flagellum");
        var defender = CreateCellType("Defender", "pilus");

        var species = SimulationCacheTestFixtures.CreateMulticellular(4001, "tissue",
            (mover, new Hex(0, 0)), (defender, new Hex(1, 0)));

        var composition = TissueComposition.FromMulticellular(species);

        AssertThat(composition.TissueCount).IsEqual(2);
        AssertThat(composition.CellTypeCount).IsEqual(2);
        AssertThat(composition.CoveredRoles).IsEqual(CellFunctionalRole.Movement | CellFunctionalRole.Defense);
        AssertThat(composition.RoleCount).IsEqual(2);
        AssertThat(composition.HasDivisionOfLabour).IsTrue();
        AssertThat(composition.TissuesPerRole[CellFunctionalRole.Movement]).IsEqual(1);
        AssertThat(composition.TissuesPerRole[CellFunctionalRole.Defense]).IsEqual(1);
        AssertThat(composition.TissuesPerRole[CellFunctionalRole.Photosynthesis]).IsEqual(0);
    }

    [TestCase]
    public void TissueComposition_IdenticalCellsHaveNoDivisionOfLabour()
    {
        var cellType = CreateCellType("Only", "cytoplasm", "flagellum");
        var species = SimulationCacheTestFixtures.CreateMulticellular(4002, "tissue",
            (cellType, new Hex(0, 0)), (cellType, new Hex(Footprint(cellType), 0)));

        var composition = TissueComposition.FromMulticellular(species);

        AssertThat(composition.TissueCount).IsEqual(2);
        AssertThat(composition.CellTypeCount).IsEqual(1);
        AssertThat(composition.HasDivisionOfLabour).IsFalse();
    }

    [TestCase]
    public void TissueComposition_HandlesAutoEvoCloneWithoutGameplayCells()
    {
        var mover = CreateCellType("Mover", "flagellum");
        var defender = CreateCellType("Defender", "pilus");

        var species = SimulationCacheTestFixtures.CreateMulticellular(4005, "tissue",
            (mover, new Hex(0, 0)), (defender, new Hex(1, 0)));
        var clone = species.Clone(true, false);

        var composition = TissueComposition.FromMulticellular(clone);

        AssertThat(composition.TissueCount).IsEqual(2);
        AssertThat(composition.CellTypeCount).IsEqual(2);
        AssertThat(composition.HasDivisionOfLabour).IsTrue();
    }

    [TestCase]
    public void TissueComposition_UsesMetaballsOfMacroscopicBody()
    {
        var mover = CreateCellType("Mover", "cytoplasm", "flagellum");
        var sensor = CreateCellType("Sensor", "cytoplasm", "chemoreceptor");
        var species = new MacroscopicSpecies(4003, "Tissue", "Macro");
        species.ModifiableCellTypes.Add(mover);
        species.ModifiableCellTypes.Add(sensor);

        var root = new MacroscopicMetaball(mover);
        species.ModifiableBodyLayout.Add(root);

        var child = new MacroscopicMetaball(sensor);
        child.ModifiableParent = root;
        species.ModifiableBodyLayout.Add(child);

        var composition = TissueComposition.FromMacroscopic(species);

        AssertThat(composition.TissueCount).IsEqual(2);
        AssertThat(composition.CellTypeCount).IsEqual(2);
        AssertThat(composition.CoveredRoles).IsEqual(CellFunctionalRole.Movement | CellFunctionalRole.Sensing);
        AssertThat(composition.HasDivisionOfLabour).IsTrue();
    }

    [TestCase]
    public void TissueBlocksJoinTouchingCellsOfSameType()
    {
        var mover = CreateCellType("Mover", "flagellum");
        var defender = CreateCellType("Defender", "pilus");

        var species = SimulationCacheTestFixtures.CreateMulticellular(4004, "tissue",
            (mover, new Hex(0, 0)), (mover, new Hex(1, 0)), (defender, new Hex(2, 0)));

        var composition = TissueComposition.FromMulticellular(species);

        AssertThat(composition.TissueCount).IsEqual(3);
        AssertThat(composition.TissueBlockCount).IsEqual(2);
    }

    [TestCase]
    public void TissueBlocksSplitWhenSameTypeIsSeparated()
    {
        var mover = CreateCellType("Mover", "flagellum");
        var defender = CreateCellType("Defender", "pilus");

        var species = SimulationCacheTestFixtures.CreateMulticellular(4005, "tissue",
            (mover, new Hex(0, 0)), (defender, new Hex(1, 0)), (mover, new Hex(2, 0)));

        var composition = TissueComposition.FromMulticellular(species);

        AssertThat(composition.TissueCount).IsEqual(3);
        AssertThat(composition.TissueBlockCount).IsEqual(3);
    }

    [TestCase]
    public void TissueBlocksStaySeparateForMultiHexCells()
    {
        // Editor adjacency is the body-plan topology. A multi-hex cell type must not merge with a distant copy just
        // because its gameplay footprint is larger than the single editor hex it occupies.
        var multi = CreateCellType("Multi", "flagellum", "pilus");
        var other = CreateCellType("Other", "flagellum");

        var species = SimulationCacheTestFixtures.CreateMulticellular(4103, "tissue",
            (multi, new Hex(0, 0)), (other, new Hex(Footprint(multi), 0)),
            (multi, new Hex(Footprint(multi) + 1, 0)));

        var composition = TissueComposition.FromMulticellular(species);

        AssertThat(composition.TissueBlockCount).IsEqual(3);
    }

    [TestCase]
    public void ManualPlayerLayoutUsesGameplayPositionsForTissueBlocks()
    {
        var mover = CreateCellType("Mover", "flagellum");
        var species = SimulationCacheTestFixtures.CreateMulticellular(4106, "tissue",
            (mover, new Hex(0, 0)), (mover, new Hex(1, 0)));
        species.UsesManualPlayerLayout = true;

        // The editor layout stays compact, but the player moved the second cell away in the manual layout
        species.ModifiableGameplayCells[1].Position = new Hex(5, 0);

        var composition = TissueComposition.FromMulticellular(species);
        AssertThat(composition.TissueBlockCount).IsEqual(2);
    }

    [TestCase]
    public void ManualLayoutPredictionFallsBackToEditorCellsWhenGameplayLayoutIsEmpty()
    {
        var mover = CreateCellType("Mover", "flagellum");
        var defender = CreateCellType("Defender", "pilus");
        var species = SimulationCacheTestFixtures.CreateMulticellular(4109, "tissue",
            (mover, new Hex(0, 0)), (defender, new Hex(1, 0)));
        species.UsesManualPlayerLayout = true;

        // The editor prediction species has the manual flag but only editor cells populated
        species.ModifiableGameplayCells.Clear();

        var composition = TissueComposition.FromMulticellular(species);
        AssertThat(composition.TissueCount).IsEqual(2);
        AssertThat(composition.CellTypeCount).IsEqual(2);
        AssertThat(composition.HasDivisionOfLabour).IsTrue();
    }

    [TestCase]
    public void ManualPlayerLayoutExpandsMultiHexFootprintsWhenCountingBlocks()
    {
        var multi = CreateCellType("Multi", "flagellum", "pilus");
        var species = SimulationCacheTestFixtures.CreateMulticellular(4107, "tissue",
            (multi, new Hex(0, 0)), (multi, new Hex(2, 0)));
        species.UsesManualPlayerLayout = true;

        // The roots are two hexes apart, but each cell spans two hexes, so the footprints touch
        var composition = TissueComposition.FromMulticellular(species);
        AssertThat(composition.TissueCount).IsEqual(2);
        AssertThat(composition.TissueBlockCount).IsEqual(1);
    }

    [TestCase]
    public void FromCellTypes_AllPurposeTypeWithPlainFillerHasNoDividedRoles()
    {
        var allInOne = CreateCellType("AllInOne", "flagellum", "pilus", "chemoreceptor");
        var filler = CreateCellType("Filler", "cytoplasm");

        // This is a role-classification test, not a playable body: a cytoplasm-only cell has no gameplay hex. It
        // still must not make an all-purpose cell type look like a differentiated body plan.
        var composition = TissueComposition.FromCellTypes(new List<IReadOnlyCellDefinition> { allInOne, filler }, 2);

        AssertThat(composition.CellTypeCount).IsEqual(2);
        AssertThat(composition.ContributingCellTypeCount).IsEqual(1);
        AssertThat(composition.DividedRoleCount).IsEqual(0);
        AssertThat(composition.HasDivisionOfLabour).IsFalse();
    }

    [TestCase]
    public void MacroscopicBlocksFollowMetaballParentLinks()
    {
        var mover = CreateCellType("Mover", "flagellum");
        var species = new MacroscopicSpecies(4102, "Tissue", "Blocky");
        species.ModifiableCellTypes.Add(mover);

        var root = new MacroscopicMetaball(mover);
        species.ModifiableBodyLayout.Add(root);

        var child = new MacroscopicMetaball(mover);
        child.ModifiableParent = root;
        species.ModifiableBodyLayout.Add(child);

        var connected = TissueComposition.FromMacroscopic(species);
        AssertThat(connected.TissueBlockCount).IsEqual(1);
        AssertThat(connected.CellTypeCount).IsEqual(1);

        // Insert a different type between two metaballs of the same type: the same type no longer forms one block
        var defender = CreateCellType("Defender", "pilus");
        species.ModifiableCellTypes.Add(defender);

        var middle = new MacroscopicMetaball(defender);
        middle.ModifiableParent = root;
        species.ModifiableBodyLayout.Add(middle);

        var far = new MacroscopicMetaball(mover);
        far.ModifiableParent = middle;
        species.ModifiableBodyLayout.Add(far);

        var split = TissueComposition.FromMacroscopic(species);
        AssertThat(split.TissueCount).IsEqual(4);
        AssertThat(split.CellTypeCount).IsEqual(2);
        AssertThat(split.TissueBlockCount).IsEqual(3);
    }

    private static int Footprint(CellType cellType)
    {
        var hexes = 0;
        foreach (var organelle in cellType.Organelles)
            hexes += organelle.Definition.HexCount;

        return Math.Max(hexes, 1);
    }

    private static CellFunctionalRole RolesOf(string organelle)
    {
        var organelleType = SimulationParameters.Instance.GetOrganelleType(organelle);
        return CellFunctionalRoleCalculator.CalculateFromOrganelle(organelleType);
    }

    private static CellType CreateCellType(string name, params string[] organelles)
    {
        var templates = new OrganelleTemplate[organelles.Length];
        var offset = 0;
        for (var i = 0; i < organelles.Length; ++i)
        {
            templates[i] = SimulationCacheTestFixtures.CreateOrganelle(organelles[i], new Hex(offset, 0));
            offset += templates[i].Definition.HexCount;
        }

        return SimulationCacheTestFixtures.CreateCellType(name, "single", templates);
    }
}
