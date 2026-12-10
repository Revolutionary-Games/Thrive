using System;
using System.Collections.Generic;
using System.Threading;
using AutoEvo;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
///   Checks that the generation history marks the old player species as extinct after the player switches species
///   (the easy mode continue after extinction feature)
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class PlayerSpeciesSwitchHistoryTests
{
    [TestCase]
    public void SwitchedFromSpecies_IsRecordedAsExtinctOnce()
    {
        var world = new GameWorld(new WorldGenerationSettings
        {
            Seed = 12345,
            WorldSize = WorldGenerationSettings.WorldSizeEnum.Small,
        });

        var oldPlayer = world.PlayerSpecies;
        var patch = world.Map.CurrentPatch!;

        var continueAs = world.NewMicrobeSpecies("Test", "continuation");
        GameWorld.SetInitialSpeciesProperties(continueAs, new List<Hex>(), new List<Hex>());
        GameWorld.SetSpeciesInitialTolerances(continueAs, world.Map, patch, world.WorldSettings);
        patch.AddSpecies(continueAs, Constants.INITIAL_SPECIES_POPULATION);
        world.GenerationHistory[0].AllSpeciesData.Add(continueAs.ID,
            new SpeciesRecordLite(Constants.INITIAL_SPECIES_POPULATION, (Species)continueAs.Clone()));

        world.ReplacePlayerSpeciesWith(continueAs);

        RunGeneration(world);

        var record = world.GenerationHistory[1].AllSpeciesData[oldPlayer.ID];
        AssertThat(record.Population).IsEqual(0L);
        AssertThat(GenerationRecord.GetFullSpeciesRecord(oldPlayer.ID, 1, world.GenerationHistory).Species.ID)
            .IsEqual(oldPlayer.ID);

        // The extinction should only be recorded in the generation the species went extinct in
        RunGeneration(world);

        AssertThat(world.GenerationHistory[2].AllSpeciesData.ContainsKey(oldPlayer.ID)).IsFalse();
    }

    private static void RunGeneration(GameWorld world)
    {
        var run = world.GetAutoEvoRun();
        world.FinishAutoEvoRunAtFullSpeed();

        AssertThat(SpinWait.SpinUntil(() => run.Finished, TimeSpan.FromSeconds(60))).IsTrue();
        AssertThat(run.WasSuccessful).IsTrue();

        run.ApplyAllResults(false);

        // Matches what the editor does to the player species before saving the history
        world.PlayerSpecies.Generation += 1;
        world.AddCurrentGenerationToHistory();
        world.ResetAutoEvoRun();
    }
}
