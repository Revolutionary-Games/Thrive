using System;
using System.Linq;
using Arch.Core;
using Components;
using Godot;
using SharedBase.Archive;

/// <summary>
///   Base stage for the stages where the player controls a single creature
/// </summary>
/// <typeparam name="TPlayer">The type of the player object</typeparam>
/// <typeparam name="TSimulation">The type of simulation this stage uses</typeparam>
[GodotAbstract]
public partial class CreatureStageBase<TPlayer, TSimulation> : StageBase, ICreatureStage
    where TSimulation : class, IWorldSimulation, new()
{
    protected const ushort SERIALIZATION_VERSION_CREATURE = 1;

#pragma warning disable CA2213
    protected DirectionalLight3D worldLight = null!;
#pragma warning restore CA2213

    /// <summary>
    ///   Used to differentiate between spawning the player the first time and respawning
    /// </summary>
    protected bool spawnedPlayer;

    protected double playerRespawnTimer;

    protected int deathsSinceLastEditorExit;

    /// <summary>
    ///   True when the player is extinct in the current patch. The player can still move to another patch.
    /// </summary>
    protected bool playerExtinctInCurrentPatch;

    private double timeSinceSimulationPerformanceCheck;

    /// <summary>
    ///   Used to trigger actions when the player goes from being alive to being not there (i.e. having died)
    /// </summary>
    private bool lastSeenPlayerAlive;

    public CreatureStageBase()
    {
    }

    protected CreatureStageBase(TSimulation worldSimulation)
    {
        WorldSimulation = worldSimulation;
    }

    // TODO: eventually convert this just to a Entity without having any generic type configurability here once
    // macroscopic starts using entities
    /// <summary>
    ///   The current player or null.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is JSON ignored as the entity reference can't be loaded currently, see why here:
    ///     <see cref="Saving.Serializers.ThriveArchiveManager.OldToNewEntityMapping"/>
    ///   </para>
    /// </remarks>
    public TPlayer? Player { get; protected set; }

    public virtual bool HasPlayer => throw new GodotAbstractPropertyNotOverriddenException();

    public virtual bool HasAlivePlayer => throw new GodotAbstractPropertyNotOverriddenException();

    public TSimulation WorldSimulation { get; private set; } = null!;

    /// <summary>
    ///   True when transitioning to the editor.
    ///   Note this should only be unset *after* switching scenes to the editor because otherwise some tree exit
    ///   operations won't run correctly.
    /// </summary>
    public bool MovingToEditor { get; set; }

    protected virtual ICreatureStageHUD BaseHUD => throw new GodotAbstractPropertyNotOverriddenException();

    public override void ResolveNodeReferences()
    {
        if (NodeReferencesResolved)
            return;

        base.ResolveNodeReferences();

        worldLight = world.GetNode<DirectionalLight3D>("WorldLight");
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        // Cancel auto-evo if it is running to not leave background runs from other games running if the player
        // just loaded a save
        if (!MovingToEditor)
        {
            GameWorld.ResetAutoEvoRun();
        }
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (StageLoadingState != LoadState.NotLoading)
            return;

        if (gameOver)
        {
            // Player is extinct and has lost the game Show the game lost popup if not already visible
            BaseHUD.ShowExtinctionBox();
            return;
        }

        // Handle player respawning
        if (!HasPlayer && !MovingToEditor)
        {
            if (!spawnedPlayer)
            {
                GD.PrintErr("Stage was entered without spawning the player");
                SpawnPlayer();
            }
            else
            {
                // Respawn the player once the timer is up
                playerRespawnTimer -= delta * GetWorldTimeMultiplier();

                if (lastSeenPlayerAlive)
                {
                    lastSeenPlayerAlive = false;
                    ++deathsSinceLastEditorExit;

                    OnPlayerDeath(deathsSinceLastEditorExit);
                }

                if (playerRespawnTimer <= 0)
                {
                    HandlePlayerRespawn();
                }
            }
        }

        // Track fast speed mode performance
        if (HasPlayer)
        {
            timeSinceSimulationPerformanceCheck += delta;

            if (timeSinceSimulationPerformanceCheck >= 1)
            {
                timeSinceSimulationPerformanceCheck = 0;
                CheckPerformanceEnoughForSimulationSpeed();
            }

            lastSeenPlayerAlive = true;
        }

        // Start auto-evo if stage entry finished, don't need to auto save,
        // settings have auto-evo be started during gameplay and auto-evo is not yet started
        if (TransitionFinished && !wantsToSave && Settings.Instance.RunAutoEvoDuringGamePlay)
        {
            GameWorld.IsAutoEvoFinished(true);
        }

        var debugOverlay = DebugOverlays.Instance;

        if (debugOverlay.PerformanceMetricsVisible)
        {
            float totalEntityWeight = 0;
            int totalEntityCount = 0;

            WorldSimulation.EntitySystem.Query(new QueryDescription().WithAll<Spawned>(), (ref Spawned spawned) =>
            {
                ++totalEntityCount;
                totalEntityWeight += spawned.EntityWeight;
            });

            debugOverlay.ReportEntities(totalEntityWeight, totalEntityCount);
        }

        if (CheatManager.ManuallySetTime)
        {
            GameWorld.LightCycle.FractionOfDayElapsed = CheatManager.DayNightFraction;
        }
    }

    public override void StartNewGame()
    {
        SpawnPlayer();

        base.StartNewGame();
    }

    public override float GetWorldTimeMultiplier()
    {
        return WorldSimulation.WorldTimeScale;
    }

    /// <summary>
    ///   Called when returning from the editor
    /// </summary>
    public virtual void OnReturnFromEditor()
    {
        if (CurrentGame == null)
            throw new InvalidOperationException("Returning to stage from editor without a game setup");

        // Update the generation history with the newly edited player species, but only if the history has been
        // generated (this is not the case in older saves)
        if (GameWorld.GenerationHistory.Count > 0)
        {
            var lastGeneration = GameWorld.GenerationHistory.Keys.Max();
            GameWorld.GenerationHistory[lastGeneration].UpdateSpeciesData(GameWorld.PlayerSpecies);
        }

        // Now the editor increases the generation, so we don't do that here any more

        deathsSinceLastEditorExit = 0;

        // Make sure the player is spawned
        SpawnPlayer();

        OnStartLoading();

        BaseHUD.OnEnterStageLoadingScreen(false, true);
        BaseHUD.HideReproductionDialog();

        // Pass some extra time to hud messages to make short-lived messages from the previous life (like editor ready
        // to disappear)
        BaseHUD.HUDMessages.PassExtraTime(Constants.HUD_MESSAGES_EXTRA_ELAPSE_TIME_FROM_EDITOR);

        StartMusic();

        // Reset locale to ensure the stage's language.
        // Because the stage scene tree being unattached during the editor, if the language was
        // changed while in the editor, it doesn't update this stage's translation cache.
        TranslationServer.SetLocale(TranslationServer.GetLocale());

        // Auto save is wanted once possible
        wantsToSave = true;

        // Unless we are in prototypes (except ones that allow saving)
        if (CurrentGame.InPrototypes && !SaveHelper.CanSaveInPrototype(GameState))
        {
            GD.Print("Suppressing auto save in prototypes");
            wantsToSave = false;
        }
    }

    public virtual void MoveToEditor()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    public virtual void OnSuicide()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    /// <summary>
    ///   Called when the player died out in a patch and selected a new one
    /// </summary>
    public void MoveToPatch(Patch patch)
    {
        if (CurrentGame == null)
            throw new InvalidOperationException("Moving to a new patch but stage doesn't have a game state");

        CurrentGame.GameWorld.Map.CurrentPatch = patch;
        UpdatePatchSettings();
        PatchExtinctionResolved();
        SpawnPlayer();
    }

    public void ContinueGameAsSpecies(Species species)
    {
        if (CurrentGame == null)
            throw new InvalidOperationException("Trying to continue game but game is not set");

        GD.Print("Continuing the game as: ", species.FormattedIdentifier);

        CurrentGame.GameWorld.ReplacePlayerSpeciesWith(species);

        // Find a patch to resume playing in
        var patch = CurrentGame.GameWorld.Map.FindBestPatchForSpecies(species);

        if (patch == null)
        {
            GD.PrintErr("Species selected to continue as has no population in any patch");
            return;
        }

        // Stop being in game over state
        BaseHUD.HidePatchExtinctionBox();
        gameOver = false;
        playerExtinctInCurrentPatch = false;

        // Allow derived classes to customize things
        OnGameContinuedAsSpecies(species, patch);

        // Switch to the new patch to continue playing
        if (CurrentGame.GameWorld.Map.CurrentPatch != patch)
        {
            CurrentGame.GameWorld.Map.CurrentPatch = patch;
            UpdatePatchSettings();
        }

        // And spawn the player to continue
        SpawnPlayer();

        // Auto-evo needs to be redone as player species is different
        CurrentGame.GameWorld.ResetAutoEvoRun();

        // Stop the extinction of player music
        StartMusic();
    }

    public virtual void SetSpecialViewMode(ViewMode mode)
    {
        GD.PrintErr("This stage doesn't support view mode: " + mode);
    }

    public virtual void OnStartMoveToEditor()
    {
        if (!MovingToEditor)
            GD.PrintErr("On start move to editor should only be called once status flag is set");
    }

    protected override void WriteBasePropertiesToArchive(ISArchiveWriter writer)
    {
        writer.Write(SERIALIZATION_VERSION_STAGE_BASE);
        base.WriteBasePropertiesToArchive(writer);

        writer.Write(spawnedPlayer);
        writer.Write(playerRespawnTimer);
        writer.Write(deathsSinceLastEditorExit);
        writer.Write(playerExtinctInCurrentPatch);
        writer.WriteObject(WorldSimulation);
    }

    protected override void ReadBasePropertiesFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > SERIALIZATION_VERSION_CREATURE or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION_CREATURE);

        // Base uses different versioning than us
        base.ReadBasePropertiesFromArchive(reader, reader.ReadUInt16());

        spawnedPlayer = reader.ReadBool();
        playerRespawnTimer = reader.ReadDouble();
        deathsSinceLastEditorExit = reader.ReadInt32();
        playerExtinctInCurrentPatch = reader.ReadBool();
        WorldSimulation = reader.ReadObject<TSimulation>();
    }

    protected override void SetupStage()
    {
        EnsureWorldSimulationIsCreated();

        base.SetupStage();
    }

    protected void EnsureWorldSimulationIsCreated()
    {
        // When loading a save, the world simulation is loaded from the save; otherwise it needs to be created
        if (WorldSimulation == null!)
        {
            WorldSimulation = new TSimulation();
            WorldSimulation.ResolveNodeReferences();
        }
    }

    protected override void StartGUIStageTransition(bool longDuration, bool returnFromEditor)
    {
        BaseHUD.OnEnterStageLoadingScreen(longDuration, returnFromEditor);
    }

    protected override void OnTriggerHUDFinalLoadFadeIn()
    {
        BaseHUD.OnStageLoaded(this);
    }

    protected virtual void UpdatePatchSettings(bool promptPatchNameChange = true)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    /// <summary>
    ///   Increases the population by the constant for the player reproducing
    /// </summary>
    protected void GiveReproductionPopulationBonus()
    {
        var playerSpecies = GameWorld.PlayerSpecies;
        GameWorld.AlterSpeciesPopulationInCurrentPatch(playerSpecies,
            Constants.PLAYER_REPRODUCTION_POPULATION_GAIN_CONSTANT,
            Localization.Translate("PLAYER_REPRODUCED"),
            false, Constants.PLAYER_REPRODUCTION_POPULATION_GAIN_COEFFICIENT);
    }

    /// <summary>
    ///   Handles respawning the player and checking for Extinction
    /// </summary>
    protected void HandlePlayerRespawn()
    {
        if (CurrentGame == null)
            throw new InvalidOperationException("Can't respawn without current game");

        BaseHUD.HintText = string.Empty;

        var playerSpecies = CurrentGame.GameWorld.PlayerSpecies;

        if (!CurrentGame.FreeBuild)
        {
            if (GameWorld.Map.CurrentPatch == null)
                throw new InvalidOperationException("No current patch set");

            if (IsGameOver())
            {
                GameOver();
            }
            else if (GameWorld.Map.CurrentPatch.GetSpeciesGameplayPopulation(playerSpecies) <= 0)
            {
                // Has run out of population in the current patch but not globally
                PlayerExtinctInPatch();
            }

            if (gameOver || playerExtinctInCurrentPatch)
                return;
        }

        // Player is not extinct, so can respawn
        SpawnPlayer();
    }

    /// <summary>
    ///   Triggered when the player is detected as being deleted after having been previously alive
    /// </summary>
    /// <param name="deathsSinceEditor">How many times the player has died since the editor</param>
    protected virtual void OnPlayerDeath(int deathsSinceEditor)
    {
    }

    protected override bool IsGameOver()
    {
        return GameWorld.Map.GetSpeciesGlobalGameplayPopulation(CurrentGame!.GameWorld.PlayerSpecies) <= 0 &&
            !CurrentGame.FreeBuild;
    }

    /// <summary>
    ///   Base class handling of the player dying
    /// </summary>
    protected void HandlePlayerDeath()
    {
        GD.Print("The player has died");

        // Decrease the population by the constant for the player dying
        GameWorld.AlterSpeciesPopulationInCurrentPatch(GameWorld.PlayerSpecies,
            Constants.PLAYER_DEATH_POPULATION_LOSS_CONSTANT,
            Localization.Translate("PLAYER_DIED"),
            true, Constants.PLAYER_DEATH_POPULATION_LOSS_COEFFICIENT
            / GameWorld.WorldSettings.PlayerDeathPopulationPenalty);

        if (IsGameOver())
        {
            Jukebox.Instance.PlayCategory("Extinction");
        }

        BaseHUD.HideReproductionDialog();
    }

    protected virtual void OnCanEditStatusChanged(bool canEdit)
    {
        if (canEdit)
        {
            // This is to prevent the editor button being able to be clicked multiple times in freebuild mode
            if (!MovingToEditor)
                BaseHUD.ShowReproductionDialog();
        }
        else
        {
            BaseHUD.HideReproductionDialog();
        }
    }

    /// <summary>
    ///   Spawns the player if there isn't currently a player node existing
    /// </summary>
    protected virtual void SpawnPlayer()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected override void OnGameOver()
    {
        // Just to make sure _Process doesn't run
        playerExtinctInCurrentPatch = true;

        // Show the game lost popup if not already visible
        BaseHUD.ShowExtinctionBox();
    }

    protected virtual void PlayerExtinctInPatch()
    {
        playerExtinctInCurrentPatch = true;

        BaseHUD.ShowPatchExtinctionBox();
    }

    /// <summary>
    ///   Called when the player has picked a new species to play as. Called before the new player is spawned.
    /// </summary>
    /// <param name="newPlayerSpecies">New player species</param>
    /// <param name="inPatch">Patch in which the game is continuing (the patch hasn't been switched to yet)</param>
    protected virtual void OnGameContinuedAsSpecies(Species newPlayerSpecies, Patch inPatch)
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Guard against uninitialized stage object created temporarily in Godot from crashing
            if (WorldSimulation != null!)
                WorldSimulation.Dispose();
        }

        base.Dispose(disposing);
    }

    private void PatchExtinctionResolved()
    {
        playerExtinctInCurrentPatch = false;

        // Decrease the population by the constant for the player dying out in a patch
        // If the player does not have sufficient population in the new patch then the population drops to 0 and
        // they have to select a new patch if they die again.
        GameWorld.AlterSpeciesPopulationInCurrentPatch(GameWorld.PlayerSpecies,
            Constants.PLAYER_PATCH_EXTINCTION_POPULATION_LOSS_CONSTANT,
            Localization.Translate("EXTINCT_IN_PATCH"),
            true, Constants.PLAYER_PATCH_EXTINCTION_POPULATION_LOSS_COEFFICIENT
            / GameWorld.WorldSettings.PlayerDeathPopulationPenalty);

        // Do not grant the player population even if the global population is 0,
        // they will go extinct the next time they die

        BaseHUD.HidePatchExtinctionBox();

        // Ensure the player is adapted to the patch they are continuing in so that they have a good chance to survive
        var playerSpecies = GameWorld.PlayerSpecies;

        if (GameWorld.Map.CurrentPatch != null)
        {
            AdjustTolerancesToWorkInPatch(playerSpecies, GameWorld.Map.CurrentPatch);
        }
        else
        {
            GD.PrintErr("Player species has no current patch after resolving patch extinction");
        }

        // TODO: to be fully accurate we probably should re-trigger auto-evo to start from scratch here
    }

    private void CheckPerformanceEnoughForSimulationSpeed()
    {
        if (WorldSimulation.WorldTimeScale <= 1)
            return;

        var simulationRatio = WorldSimulation.GetAndResetTrackedSimulationSpeedRatio();

        if (simulationRatio < Constants.SIMULATION_REQUIRED_FAST_MODE_SUCCESS_RATE)
        {
            GD.Print($"Disabling fast mode as ratio of managing to simulate fast mode is only: {simulationRatio}");
            BaseHUD.HUDMessages.ShowMessage(new SimpleHUDMessage(
                Localization.Translate("CPU_POWER_NOT_ENOUGH_FOR_SPEED_MODE"),
                DisplayDuration.Long));
            BaseHUD.ApplySpeedMode(false);
        }
    }

    private void AdjustTolerancesToWorkInPatch(Species species, Patch currentPatch)
    {
        EnvironmentalTolerances optimal;
        ToleranceResult current;

        switch (species)
        {
            case MicrobeSpecies microbeSpecies:
                {
                    optimal = currentPatch.GenerateTolerancesForMicrobe(microbeSpecies.Organelles,
                        microbeSpecies.CellTypeSpecializationBonus);
                    current = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(microbeSpecies,
                        currentPatch.Biome);
                    break;
                }

            case MulticellularSpecies multicellularSpecies:
                {
                    optimal = currentPatch.GenerateTolerancesForMicrobe(multicellularSpecies.ModifiableEditorCells,
                        multicellularSpecies.GetSizeCostMultiplier(GameWorld.WorldSettings));
                    current = MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(multicellularSpecies,
                        currentPatch.Biome, GameWorld.WorldSettings);
                    break;
                }

            default:
                GD.PrintErr("Unhandled species type for tolerances when player continues from patch extinction");
                return;
        }

        if (current.OverallScore >= 1)
            return;

        GD.Print("Adjusting player tolerances so that they are fine for the patch they are continuing in");

        if (current.OxygenScore < 1)
        {
            species.ModifiableTolerances.OxygenResistance = optimal.OxygenResistance;
        }

        if (current.UVScore < 1)
        {
            species.ModifiableTolerances.UVResistance = optimal.UVResistance;
        }

        if (current.TemperatureScore < 1)
        {
            species.ModifiableTolerances.PreferredTemperature = optimal.PreferredTemperature;

            // TODO: should this reset tolerance range if it is calculated to be perfect?
        }

        if (current.PressureScore < 1)
        {
            species.ModifiableTolerances.PressureMinimum = optimal.PressureMinimum;
            species.ModifiableTolerances.PressureTolerance = optimal.PressureTolerance;
        }
    }
}
