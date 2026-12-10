using System.Linq;
using AutoEvo;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>
///   Tests for <see cref="AmmoniaProductionEffect"/>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class AmmoniaProductionEffectTests
{
    /// <summary>
    ///   When the world has no ammonia, the patches have no ammonia clouds. Ammonia produced by species must then
    ///   get a cloud size, otherwise a density without any cloud amount causes divisions by zero (for example a
    ///   NaN in auto-evo from the chemoreceptor score).
    /// </summary>
    [TestCase]
    public void ProducedAmmonia_GetsCloudAmountInPatchWithoutAmmonia()
    {
        var settings = new WorldGenerationSettings
        {
            Seed = 1,
            WorldSize = WorldGenerationSettings.WorldSizeEnum.Small,
            AmmoniaLevel = WorldGenerationSettings.CompoundLevel.None,
        };

        var world = new GameWorld(settings);

        var patch = world.Map.Patches.Values.First(p =>
            p.Biome.ChangeableCompounds.TryGetValue(Compound.Ammonia, out var ammoniaData) &&
            ammoniaData.Amount <= 0 &&
            p.Biome.ChangeableCompounds.TryGetValue(Compound.Nitrogen, out var nitrogen) && nitrogen.Ambient > 0);

        var species = CreateNitrogenFixerWithAmmoniaChemoreceptor();

        patch.SpeciesInPatch.Clear();
        patch.AddSpecies(species, 100000);

        new AmmoniaProductionEffect(world).OnTimePassed(1, 1);

        var ammonia = patch.Biome.ChangeableCompounds[Compound.Ammonia];
        AssertThat(ammonia.Density).IsGreater(0.0f);
        AssertThat(ammonia.Amount).IsEqual(Constants.AMMONIA_PRODUCTION_DEFAULT_CLOUD_AMOUNT);

        // This was infinite (and then caused a NaN in the auto-evo energy calculations) before the fix
        var chemoreceptorScore = new SimulationCache(settings).GetChemoreceptorCloudScore(species,
            SimulationParameters.GetCompound(Compound.Ammonia), patch.Biome);

        AssertThat(float.IsFinite(chemoreceptorScore)).IsTrue();
        AssertThat(chemoreceptorScore).IsGreater(0.0f);
    }

    private static MicrobeSpecies CreateNitrogenFixerWithAmmoniaChemoreceptor()
    {
        var parameters = SimulationParameters.Instance;

        var species = new MicrobeSpecies(1001, "Ammonia", "producer")
        {
            IsBacteria = true,
            MembraneType = parameters.GetMembrane("single"),
        };

        species.Organelles.Add(new OrganelleTemplate(parameters.GetOrganelleType("nitrogenase"), new Hex(0, 0), 0));

        var chemoreceptor = new OrganelleTemplate(parameters.GetOrganelleType("chemoreceptor"), new Hex(2, 0), 0)
        {
            ModifiableUpgrades = new OrganelleUpgrades
            {
                CustomUpgradeData = new ChemoreceptorUpgrades(Compound.Ammonia, null,
                    Constants.CHEMORECEPTOR_RANGE_DEFAULT, Constants.CHEMORECEPTOR_AMOUNT_DEFAULT, Colors.White),
            },
        };

        species.Organelles.Add(chemoreceptor);

        AssertThat(chemoreceptor.GetActiveTargetCompound()).IsEqual(Compound.Ammonia);

        species.OnEdited();
        return species;
    }
}
