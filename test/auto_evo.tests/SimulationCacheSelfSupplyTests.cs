using System.Collections.Generic;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
///   Verifies that auto-evo takes compounds species make themselves into account when the patch doesn't have them
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class SimulationCacheSelfSupplyTests
{
    [TestCase]
    public void EnergyBalance_MicrobeCanUseGlucoseItMakesItself()
    {
        var species = SimulationCacheTestFixtures.CreateMicrobe(1101, "Producer", "single", "chloroplast",
            "cytoplasm");

        var cache = SimulationCacheTestFixtures.CreateCache();
        var withoutGlucose = CreateBiome(false);

        AssertThat(cache.GetSelfSupplyLimits(species, withoutGlucose)).IsNotNull();
        AssertThat(cache.GetEnergyBalanceForSpecies(species, withoutGlucose).TotalProduction).IsGreater(0.0f);

        // When the patch has glucose, no limits are needed
        var withGlucose = CreateBiome(true);
        AssertThat(cache.GetSelfSupplyLimits(species, withGlucose)).IsNull();
        AssertThat(cache.GetEnergyBalanceForSpecies(species, withGlucose).TotalProduction).IsGreater(0.0f);
    }

    [TestCase]
    public void EnergyBalance_MulticellularCellTypesShareSelfMadeGlucose()
    {
        var producer = SimulationCacheTestFixtures.CreateCellType("Producer", "single",
            SimulationCacheTestFixtures.CreateOrganelle("chloroplast", new Hex(0, 0)));
        var consumer = SimulationCacheTestFixtures.CreateCellType("Consumer", "single",
            SimulationCacheTestFixtures.CreateOrganelle("cytoplasm", new Hex(0, 0)));
        var species = SimulationCacheTestFixtures.CreateMulticellular(1102, "Shared",
            (producer, new Hex(0, 0)), (consumer, new Hex(1, 0)));

        var cache = SimulationCacheTestFixtures.CreateCache();
        var biome = CreateBiome(false);

        // The consumer cell type makes no glucose itself, but the producer cells share theirs
        AssertThat(cache.GetEnergyBalanceForCellType(consumer, species, biome).TotalProduction).IsGreater(0.0f);
        AssertThat(cache.GetEnergyBalanceForSpecies(species, biome).TotalProduction).IsGreater(0.0f);

        var limits = cache.GetSelfSupplyLimits(species, biome);
        AssertThat(limits).IsNotNull();
        AssertThat(limits!.GroupCount).IsEqual(2);
    }

    [TestCase]
    public void EnergyBalance_UnplacedCellTypesDoNotShareWithBody()
    {
        var body = SimulationCacheTestFixtures.CreateCellType("Body", "single",
            SimulationCacheTestFixtures.CreateOrganelle("cytoplasm", new Hex(0, 0)));
        var species = SimulationCacheTestFixtures.CreateMulticellular(1103, "Spores", (body, new Hex(0, 0)));

        // A spore-like type that is not placed in the body plan and makes its own glucose
        var spore = SimulationCacheTestFixtures.CreateCellType("Spore", "single",
            SimulationCacheTestFixtures.CreateOrganelle("chloroplast", new Hex(0, 0)),
            SimulationCacheTestFixtures.CreateOrganelle("cytoplasm", new Hex(4, 0)));
        species.ModifiableCellTypes.Add(spore);
        species.OnEdited();

        var cache = SimulationCacheTestFixtures.CreateCache();
        var biome = CreateBiome(false);

        // The spore can use its own glucose, but the body can't use it
        AssertThat(cache.GetEnergyBalanceForCellType(spore, species, biome).TotalProduction).IsGreater(0.0f);
        AssertThat(cache.GetEnergyBalanceForCellType(body, species, biome).TotalProduction).IsEqual(0.0f);
        AssertThat(cache.GetEnergyBalanceForSpecies(species, biome).TotalProduction).IsEqual(0.0f);
    }

    private static BiomeConditions CreateBiome(bool withGlucose)
    {
        var conditions = SimulationCacheTestFixtures.CreateBiome();
        conditions.Chunks = new Dictionary<string, ChunkConfiguration>();

        foreach (var compounds in new[] { conditions.ChangeableCompounds, conditions.AverageCompounds })
        {
            compounds[Compound.Sunlight] = new BiomeCompoundProperties { Ambient = 1 };
            compounds[Compound.Carbondioxide] = new BiomeCompoundProperties { Ambient = 0.15f };
            compounds[Compound.Glucose] = new BiomeCompoundProperties { Amount = withGlucose ? 1000 : 0 };
        }

        return conditions;
    }
}
