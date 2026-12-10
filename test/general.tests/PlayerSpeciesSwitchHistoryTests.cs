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

        Exception? runFailure = null;
        try
        {
            AssertThat(SpinWait.SpinUntil(() => run.Finished, TimeSpan.FromSeconds(60))).IsTrue();
            AssertThat(run.WasSuccessful).IsTrue();

            run.ApplyAllResults(false);

            // Matches what the editor does to the player species before saving the history
            world.PlayerSpecies.Generation += 1;
            world.AddCurrentGenerationToHistory();
        }
        catch (Exception e)
        {
            runFailure = e;
            throw;
        }
        finally
        {
            // Requests cancellation (if still running) and forgets the run
            world.ResetAutoEvoRun();

            // Finished is only set once all accepted work has stopped, so the world is no longer accessed after this
            if (!SpinWait.SpinUntil(() => run.Finished, TimeSpan.FromSeconds(10)))
            {
                var cleanupError = new TimeoutException("Auto-evo run did not stop after being cancelled");

                if (runFailure != null)
                {
                    // GdUnit unwraps nested exceptions to their first cause, so report both errors as text to keep
                    // the original assertion failure visible
                    AssertThat(false).OverrideFailureMessage(
                        $"Auto-evo run and its cleanup failed:\n{runFailure}\n{cleanupError}").IsTrue();
                }

                // The original failure is included above, so throwing here doesn't hide it
#pragma warning disable S1163
                throw cleanupError;
#pragma warning restore S1163
            }
        }
    }
}
