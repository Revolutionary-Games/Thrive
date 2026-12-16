using System;
using System.Collections.Generic;
using Arch.Core;
using Arch.Core.Extensions;
using Components;
using GdUnit4;
using Godot;
using Systems;
using Test.Utils;

[TestSuite]
[RequireGodotRuntime]
public class GrowthCompoundsMatchCalculation
{
    private bool readyReported;

    [TestCase]
    public void TestSporulatingColonySplitsCompoundsUsingSporeStorage()
    {
        using var worldSimulation = new TestWorldSimulation();
        var spawnEnvironment = new DummyMicrobeSpawnEnvironment();
        var spawnSystem = new DummySpawnSystem { AllowReproduction = true };
        using var growthSystem = new MulticellularGrowthSystem(worldSimulation, spawnEnvironment, spawnSystem,
            worldSimulation.EntitySystem);
        growthSystem.SetWorld(new GameWorld(new WorldGenerationSettings()));

        var parameters = SimulationParameters.Instance;
        var membrane = parameters.GetMembrane("single");
        var nucleus = parameters.GetOrganelleType("nucleus");
        var cytoplasm = parameters.GetOrganelleType("cytoplasm");
        var vacuole = parameters.GetOrganelleType("vacuole");
        var glucoseStorage = new OrganelleUpgrades
        {
            CustomUpgradeData = new StorageComponentUpgrades(Compound.Glucose),
        };

        var rootType = new CellType(new OrganelleLayout<OrganelleTemplate>([
            new OrganelleTemplate(nucleus, new Hex(0, 0), 0),
            new OrganelleTemplate(cytoplasm, new Hex(5, 0), 0),
            new OrganelleTemplate(vacuole, new Hex(6, 0), 0) { ModifiableUpgrades = glucoseStorage },
        ], null, null), membrane);
        var sporeType = new CellType(new OrganelleLayout<OrganelleTemplate>([
            new OrganelleTemplate(nucleus, new Hex(0, 0), 0),
            new OrganelleTemplate(cytoplasm, new Hex(5, 0), 0),
            new OrganelleTemplate(cytoplasm, new Hex(6, 0), 0),
            new OrganelleTemplate(vacuole, new Hex(7, 0), 0) { ModifiableUpgrades = glucoseStorage },
            new OrganelleTemplate(vacuole, new Hex(9, 0), 0) { ModifiableUpgrades = glucoseStorage },
        ], null, null), membrane);

        var species = new MulticellularSpecies(1, "Test", "species")
        {
            ReproductionMethod = MulticellularReproductionMethod.Sporulation,
            ModifiableSporeCellType = sporeType,
        };
        species.ModifiableCellTypes.Add(rootType);
        species.ModifiableCellTypes.Add(sporeType);
        species.ModifiableGameplayCells.AddFast(new CellTemplate(rootType, new Hex(0, 0), 0),
            new List<Hex>(), new List<Hex>());
        species.OnEdited();

        SpawnHelpers.SpawnMicrobe(worldSimulation, spawnEnvironment, species, Vector3.Zero, true,
            GameteType.All, MulticellularSpawnState.FullColony);
        worldSimulation.ProcessAll(0.1f);

        var parent = new FirstEntityGrabber(new QueryDescription().WithAll<MulticellularGrowth>(),
            worldSimulation.EntitySystem).Found;
        var parentBag = parent.Get<CompoundStorage>().Compounds;
        parentBag.ClearCompounds();
        parentBag.SetUseful(Compound.Glucose);

        const float glucoseToSplit = 8.0f;
        Assertions.AssertThat(parentBag.AddCompound(Compound.Glucose, glucoseToSplit)).IsEqual(glucoseToSplit);
        Assertions.AssertThat(glucoseToSplit / 2).IsGreater(parentBag.NominalCapacity);

        parent.Get<MulticellularGrowth>().EnoughResourcesForBudding = true;
        growthSystem.Update(0.1f);
        worldSimulation.ProcessAll(0.1f);

        var offspring = new FirstEntityGrabber(
            new QueryDescription().WithAll<CellDivisionCollisionDisabler, MicrobeAI>(),
            worldSimulation.EntitySystem).Found;
        Assertions.AssertThat(offspring.IsAlive()).IsTrue();
        Assertions.AssertThat(offspring).IsNotEqual(parent);
        Assertions.AssertThat(offspring.Get<MulticellularGrowth>().IsASpore).IsTrue();

        var sporeBag = offspring.Get<CompoundStorage>().Compounds;
        var specialization = offspring.Get<SpecializationFactor>().TotalSpecializationBonus;
        var nominalCapacity = (nucleus.Components.Storage!.Capacity + 2 * cytoplasm.Components.Storage!.Capacity) *
            specialization;
        var glucoseCapacity = nominalCapacity +
            2 * vacuole.Components.Storage!.Capacity * Constants.VACUOLE_SPECIALIZED_MULTIPLIER * specialization;

        Assertions.AssertThat(sporeBag.NominalCapacity).IsEqualApprox(nominalCapacity, 0.0001f);
        Assertions.AssertThat(sporeBag.GetCapacityForCompound(Compound.Glucose))
            .IsEqualApprox(glucoseCapacity, 0.0001f);
        Assertions.AssertThat(sporeBag.GetCapacityForCompound(Compound.Glucose))
            .IsGreater(parentBag.GetCapacityForCompound(Compound.Glucose));
        Assertions.AssertThat(sporeBag.GetCompoundAmount(Compound.Glucose)).IsEqual(glucoseToSplit / 2);
        Assertions.AssertThat(parentBag.GetCompoundAmount(Compound.Glucose)).IsEqual(glucoseToSplit / 2);
    }

    [TestCase]
    public void TestSingleSporeCellMatchesExpected()
    {
        using var worldSimulation = new TestWorldSimulation();
        var gameWorld = new GameWorld(new WorldGenerationSettings());
        var spawnEnvironment = new DummyMicrobeSpawnEnvironment();
        var growthSystem = new MulticellularGrowthSystem(worldSimulation, spawnEnvironment,
            new DummySpawnSystem(), worldSimulation.EntitySystem);
        growthSystem.SetWorld(gameWorld);

        var simulationParameters = SimulationParameters.Instance;

        // Set up a test species
        var species = new MulticellularSpecies(1, "Test", "species");

        var sporeType =
            new CellType(new OrganelleLayout<OrganelleTemplate>([
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("nucleus"), new Hex(0, 0), 0),
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("cytoplasm"), new Hex(5, 0), 0),
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("cytoplasm"), new Hex(6, 0), 0),
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("cytoplasm"), new Hex(7, 0), 0),
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("cytoplasm"), new Hex(8, 0), 0),
                ], null, null),
                simulationParameters.GetMembrane("single"));
        species.ModifiableCellTypes.Add(sporeType);

        // Fewer organelles to have a smaller cost (this is the root of the bug this test is against)
        var mainType =
            new CellType(new OrganelleLayout<OrganelleTemplate>([
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("nucleus"), new Hex(0, 0), 0),
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("cytoplasm"), new Hex(5, 0), 0),
                ], null, null),
                simulationParameters.GetMembrane("single"));
        species.ModifiableCellTypes.Add(mainType);

        species.ModifiableGameplayCells.AddFast(new CellTemplate(mainType, new Hex(0, 0), 0),
            new List<Hex>(), new List<Hex>());
        species.ReproductionMethod = MulticellularReproductionMethod.Sporulation;
        species.ModifiableSporeCellType = sporeType;
        species.OnEdited();

        // Spawn a cell of the type for the "player"
        SpawnHelpers.SpawnMicrobe(worldSimulation, spawnEnvironment, species, new Vector3(0, 0, 0), false,
            GameteType.All, MulticellularSpawnState.Offspring);
        worldSimulation.ProcessAll(0.1f);

        // Get the cell
        var microbe =
            new FirstEntityGrabber(new QueryDescription().WithAll<PlayerMarker>(), worldSimulation.EntitySystem).Found;

        // Add callbacks to not split automatically on being ready
        microbe.Add(new MicrobeEventCallbacks
        {
            OnReproductionStatus = (entity, ready) =>
            {
                if (entity == microbe && ready)
                    readyReported = true;

                if (entity != microbe)
                    throw new Exception("Wrong entity reported for callback");
            },
        });

        readyReported = false;

        Assertions.AssertThat(microbe.Get<MulticellularGrowth>().IsFullyGrownMulticellular).IsFalse();

        // Simulate a spore retaining the growth state of the colony it came from.
        ref var staleGrowth = ref microbe.Get<MulticellularGrowth>();
        staleGrowth.NextBodyPlanCellToGrowIndex = 15;
        staleGrowth.EnoughResourcesForBudding = true;
        staleGrowth.LostPartsOfBodyPlan = [2];
        staleGrowth.ResumeBodyPlanAfterReplacingLost = 3;

        var calculatedGrowthNeeds = new Dictionary<Compound, float>();
        microbe.Get<OrganelleContainer>().CalculateTotalReproductionCompounds(microbe, species, calculatedGrowthNeeds);

        var germinated = microbe.Get<MulticellularGrowth>()
            .GerminateSpore(microbe, worldSimulation, spawnEnvironment, new List<Hex>(), new List<Hex>());

        Assertions.AssertThat(germinated).IsTrue();

        // As the species has just one cell, it is fully grown
        // Assertions.AssertThat(microbe.Get<MulticellularGrowth>().IsFullyGrownMulticellular).IsFalse();
        Assertions.AssertThat(microbe.Get<MulticellularGrowth>().EnoughResourcesForBudding).IsFalse();
        Assertions.AssertThat(microbe.Get<MulticellularGrowth>().NextBodyPlanCellToGrowIndex).IsEqual(1);
        Assertions.AssertThat(microbe.Get<MulticellularGrowth>().LostPartsOfBodyPlan).IsNull();
        Assertions.AssertThat(microbe.Get<MulticellularGrowth>().ResumeBodyPlanAfterReplacingLost).IsNull();

        // Make sure this didn't change in between
        var calculatedGrowthNeeds2 = new Dictionary<Compound, float>();
        microbe.Get<OrganelleContainer>().CalculateTotalReproductionCompounds(microbe, species, calculatedGrowthNeeds2);

        Assertions.AssertThat(calculatedGrowthNeeds.DictionaryEquals(calculatedGrowthNeeds2)).IsTrue();

        Assertions.AssertThat(readyReported).IsFalse();

        // Then simulate it growing
        for (int i = 0; i < 1000; ++i)
        {
            // Give some growth resources. The component is fetched again each time as growing the colony makes
            // structural entity changes, which would invalidate a ref held across iterations.
            ref var storage = ref microbe.Get<CompoundStorage>();
            storage.Compounds.AddCompound(Compound.Ammonia, 10);
            storage.Compounds.AddCompound(Compound.Phosphates, 10);

            growthSystem.Update(0.1f);
            worldSimulation.ProcessAll(0.1f);

            // Stop immediately once ready
            if (readyReported)
                break;
        }

        Assertions.AssertThat(readyReported).IsTrue();

        // And check that the actual compounds usage is correct to the estimated one
        var growth = microbe.Get<MulticellularGrowth>();

        Assertions.AssertThat(growth.IsFullyGrownMulticellular).IsTrue();
        Assertions.AssertThat(growth.EnoughResourcesForBudding).IsTrue();
        Assertions.AssertThat(growth.CompoundsUsedForMulticellularGrowth).IsNotNull();
        Assertions.AssertThat(growth.TotalNeededForMulticellularGrowth).IsNotNull();

        var usedSameAmount =
            growth.CompoundsUsedForMulticellularGrowth!.DictionaryEqualsApprox(
                growth.TotalNeededForMulticellularGrowth!, 0.0001f);
        Assertions.AssertThat(usedSameAmount).IsTrue();

        // Finally, check that the actual resource usage matches the calculated one
        var pass = growth.CompoundsUsedForMulticellularGrowth!.DictionaryEqualsApprox(calculatedGrowthNeeds, 0.0001f);

        Assertions.AssertThat(pass).IsTrue();
    }

    [TestCase]
    public void TestBuddingMatchesExpected()
    {
        using var worldSimulation = new TestWorldSimulation();
        var gameWorld = new GameWorld(new WorldGenerationSettings());
        var spawnEnvironment = new DummyMicrobeSpawnEnvironment();
        var growthSystem = new MulticellularGrowthSystem(worldSimulation, spawnEnvironment,
            new DummySpawnSystem(), worldSimulation.EntitySystem);
        growthSystem.SetWorld(gameWorld);

        var simulationParameters = SimulationParameters.Instance;

        // Set up a test species
        var species = new MulticellularSpecies(1, "Test", "budding");

        var mainType =
            new CellType(new OrganelleLayout<OrganelleTemplate>([
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("nucleus"), new Hex(0, 0), 0),
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("cytoplasm"), new Hex(5, 0), 0),
                ], null, null),
                simulationParameters.GetMembrane("single"));
        species.ModifiableCellTypes.Add(mainType);

        // Final colony size 2
        species.ModifiableGameplayCells.AddFast(new CellTemplate(mainType, new Hex(0, 0), 0),
            new List<Hex>(), new List<Hex>());
        species.ModifiableGameplayCells.AddFast(new CellTemplate(mainType, new Hex(7, 0), 0),
            new List<Hex>(), new List<Hex>());

        species.ReproductionMethod = MulticellularReproductionMethod.Budding;
        species.OnEdited();

        // Spawn a cell of the type for the "player"
        SpawnHelpers.SpawnMicrobe(worldSimulation, spawnEnvironment, species, new Vector3(0, 0, 0), false,
            GameteType.All, MulticellularSpawnState.Offspring);
        worldSimulation.ProcessAll(0.1f);

        // Get the cell
        var microbe =
            new FirstEntityGrabber(new QueryDescription().WithAll<PlayerMarker>(), worldSimulation.EntitySystem).Found;

        // Add callbacks to not split automatically on being ready
        microbe.Add(new MicrobeEventCallbacks
        {
            OnReproductionStatus = (entity, ready) =>
            {
                if (entity == microbe && ready)
                    readyReported = true;

                if (entity != microbe)
                    throw new Exception("Wrong entity reported for callback");
            },
        });

        readyReported = false;

        var calculatedGrowthNeeds = new Dictionary<Compound, float>();
        microbe.Get<OrganelleContainer>().CalculateTotalReproductionCompounds(microbe, species, calculatedGrowthNeeds);

        Assertions.AssertThat(readyReported).IsFalse();

        // Then simulate it growing
        for (int i = 0; i < 1000; ++i)
        {
            // Give some growth resources. The component is fetched again each time as growing the colony makes
            // structural entity changes, which would invalidate a ref held across iterations.
            ref var storage = ref microbe.Get<CompoundStorage>();
            storage.Compounds.AddCompound(Compound.Ammonia, 10);
            storage.Compounds.AddCompound(Compound.Phosphates, 10);

            growthSystem.Update(0.1f);
            worldSimulation.ProcessAll(0.1f);

            // Stop immediately once ready
            if (readyReported)
                break;
        }

        Assertions.AssertThat(readyReported).IsTrue();

        // And check that the actual compounds usage is correct to the estimated one
        var growth = microbe.Get<MulticellularGrowth>();

        Assertions.AssertThat(growth.IsFullyGrownMulticellular).IsTrue();
        Assertions.AssertThat(growth.EnoughResourcesForBudding).IsTrue();
        Assertions.AssertThat(growth.CompoundsUsedForMulticellularGrowth).IsNotNull();
        Assertions.AssertThat(growth.TotalNeededForMulticellularGrowth).IsNotNull();

        var usedSameAmount =
            growth.CompoundsUsedForMulticellularGrowth!.DictionaryEqualsApprox(
                growth.TotalNeededForMulticellularGrowth!, 0.0001f);
        Assertions.AssertThat(usedSameAmount).IsTrue();

        // Finally, check that the actual resource usage matches the calculated one
        var pass = growth.CompoundsUsedForMulticellularGrowth!.DictionaryEqualsApprox(calculatedGrowthNeeds, 0.0001f);

        Assertions.AssertThat(pass).IsTrue();
    }

    [TestCase]
    public void TestMassBuddingMatchesExpected()
    {
        using var worldSimulation = new TestWorldSimulation();
        var gameWorld = new GameWorld(new WorldGenerationSettings());
        var spawnEnvironment = new DummyMicrobeSpawnEnvironment();
        var growthSystem = new MulticellularGrowthSystem(worldSimulation, spawnEnvironment,
            new DummySpawnSystem(), worldSimulation.EntitySystem);
        growthSystem.SetWorld(gameWorld);

        var simulationParameters = SimulationParameters.Instance;

        // Set up a test species
        var species = new MulticellularSpecies(1, "Test", "massbudding");

        var mainType =
            new CellType(new OrganelleLayout<OrganelleTemplate>([
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("nucleus"), new Hex(0, 0), 0),
                    new OrganelleTemplate(simulationParameters.GetOrganelleType("cytoplasm"), new Hex(5, 0), 0),
                ], null, null),
                simulationParameters.GetMembrane("single"));
        species.ModifiableCellTypes.Add(mainType);

        // Final colony size 3, initial bud 2
        species.ModifiableGameplayCells.AddFast(new CellTemplate(mainType, new Hex(0, 0), 0),
            new List<Hex>(), new List<Hex>());
        species.ModifiableGameplayCells.AddFast(new CellTemplate(mainType, new Hex(7, 0), 0),
            new List<Hex>(), new List<Hex>());

        // The layout shifts a lot, so this is pretty close to the left side
        species.ModifiableGameplayCells.AddFast(new CellTemplate(mainType, new Hex(0, 4), 0),
            new List<Hex>(), new List<Hex>());

        species.ReproductionMethod = MulticellularReproductionMethod.MassBudding;
        species.MassBuddingCellCount = Constants.MASS_BUDDING_MINIMUM_BUD_SIZE;
        species.OnEdited();

        // Spawn a cell of the type for the "player"
        SpawnHelpers.SpawnMicrobe(worldSimulation, spawnEnvironment, species, new Vector3(0, 0, 0), false,
            GameteType.All, MulticellularSpawnState.Offspring);
        worldSimulation.ProcessAll(0.1f);

        // Get the cell
        var microbe =
            new FirstEntityGrabber(new QueryDescription().WithAll<PlayerMarker>(), worldSimulation.EntitySystem).Found;

        // Add callbacks to not split automatically on being ready
        microbe.Add(new MicrobeEventCallbacks
        {
            OnReproductionStatus = (entity, ready) =>
            {
                if (entity == microbe && ready)
                    readyReported = true;

                if (entity != microbe)
                    throw new Exception("Wrong entity reported for callback");
            },
        });

        readyReported = false;

        var calculatedGrowthNeeds = new Dictionary<Compound, float>();
        microbe.Get<OrganelleContainer>().CalculateTotalReproductionCompounds(microbe, species, calculatedGrowthNeeds);

        Assertions.AssertThat(readyReported).IsFalse();

        // Then simulate it growing
        for (int i = 0; i < 1000; ++i)
        {
            // Give some growth resources. The component is fetched again each time as growing the colony makes
            // structural entity changes, which would invalidate a ref held across iterations.
            ref var storage = ref microbe.Get<CompoundStorage>();
            storage.Compounds.AddCompound(Compound.Ammonia, 10);
            storage.Compounds.AddCompound(Compound.Phosphates, 10);

            growthSystem.Update(0.1f);
            worldSimulation.ProcessAll(0.1f);

            // Stop immediately once ready
            if (readyReported)
                break;
        }

        Assertions.AssertThat(readyReported).IsTrue();

        // And check that the actual compounds usage is correct to the estimated one
        var growth = microbe.Get<MulticellularGrowth>();

        Assertions.AssertThat(growth.IsFullyGrownMulticellular).IsTrue();
        Assertions.AssertThat(growth.EnoughResourcesForBudding).IsTrue();
        Assertions.AssertThat(growth.CompoundsUsedForMulticellularGrowth).IsNotNull();
        Assertions.AssertThat(growth.TotalNeededForMulticellularGrowth).IsNotNull();

        var usedSameAmount =
            growth.CompoundsUsedForMulticellularGrowth!.DictionaryEqualsApprox(
                growth.TotalNeededForMulticellularGrowth!, 0.0001f);
        Assertions.AssertThat(usedSameAmount).IsTrue();

        // Finally, check that the actual resource usage matches the calculated one
        var pass = growth.CompoundsUsedForMulticellularGrowth!.DictionaryEqualsApprox(calculatedGrowthNeeds, 0.0001f);

        Assertions.AssertThat(pass).IsTrue();
    }
}
