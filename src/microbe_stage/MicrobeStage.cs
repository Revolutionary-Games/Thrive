using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Arch.Core;
using Arch.Core.Extensions;
using Components;
using Godot;
using SharedBase.Archive;
using Systems;

/// <summary>
///   Main class for managing the microbe stage
/// </summary>
[SceneLoadedClass("res://src/microbe_stage/MicrobeStage.tscn")]
public sealed partial class MicrobeStage : CreatureStageBase<Entity, MicrobeWorldSimulation>, IMicrobeSpawnEnvironment,
    IArchivable, IEditorMovableStage
{
    public const int SERIALIZATION_VERSION = 5;

    private readonly Dictionary<MicrobeSpecies, ResolvedMicrobeTolerances> resolvedTolerancesCache = new();

    private readonly Dictionary<MulticellularSpecies, ResolvedMicrobeTolerances>
        resolvedMulticellularTolerances = new();

    private readonly Dictionary<Species, float> resolvedSpeciesRadii = new();

    private OrganelleDefinition cytoplasm = null!;

    // This is no longer saved with child properties as it gets really complicated trying to load data into this from
    // a save
    private PatchManager patchManager = null!;

    private Patch? tempPatchManagerCurrentPatch;
    private float tempPatchManagerBrightness;

#pragma warning disable CA2213
    [Export]
    private Node3D heatViewOverlay = null!;

    [Export]
    private FluidCurrentDisplay fluidCurrentDisplay = null!;

    [Export]
    private MovementModeSelectionPopup movementModeSelectionPopup = null!;

    private MicrobeTutorialGUI tutorialGUI = null!;

    private PackedScene guidanceLineScene = null!;

    [Export]
    private GuidanceLine guidanceLine = null!;

    [Export]
    private GuidanceLine mateGuidanceLine = null!;

    [Export]
    private MicrobeWorldEnvironment microbeWorldEnvironment = null!;
#pragma warning restore CA2213

    private Vector3? guidancePosition;

    /// <summary>
    ///   Used to track chemoreception lines. If TargetMicrobe is null, the target is static.
    /// </summary>
    private List<(GuidanceLine Line, Entity TargetEntity)> chemoreceptionLines = new();

    /// <summary>
    ///   Used to control how often compound position info is sent to the tutorial
    /// </summary>
    private double elapsedSinceEntityPositionCheck = Constants.TUTORIAL_ENTITY_POSITION_UPDATE_INTERVAL + 1;

    private bool wonOnce;

    private double movementModeShowTimer;

    private bool playerInColony;

    private int lastSeenPlayerColonySize = -1;

    /// <summary>
    ///   Used to mark the first time the player turns off tutorials in the game
    /// </summary>
    private bool tutorialCanceledOnce;

    /// <summary>
    ///   Used to detect when the welcome tutorial is over and some state should be checked.
    ///   For example, having already played certain tutorials requires restoring the compounds panel to open.
    /// </summary>
    private bool waitingForWelcomeTutorialToEnd;

    private bool environmentPanelAutomaticallyOpened;

    /// <summary>
    ///   Used to give increasing numbers to player offspring to know which is the latest
    /// </summary>
    private int playerOffspringTotalCount;

    private float maxLightLevel;

    private float templateMaxLightLevel;

    private bool appliedPlayerGodMode;

    private bool appliedUnlimitGrowthSpeed;

    private bool loadSaveAdviceTriggered;

    private bool loadSaveAdviseSuppressed;

    private string? foundPreviousEditorSave;

    /// <summary>
    ///   Used to ferry data between the patch change logic and handling the player cell splitting (as I couldn't
    ///   figure out another way to fit this into the code architecture -hhyyrylainen)
    /// </summary>
    private bool switchedPatchInEditorForCompounds;

    // Variables for gamete-based editor entry
    private bool gametesMerging;
    private Entity mergingGamete1 = Entity.Null;
    private Entity mergingGamete2 = Entity.Null;
    private Vector3 gameteMergeLocation = Vector3.Zero;
    private float gameteMergingTimer;
    private float oldCameraZoomBeforeMerge = -1;
    private Vector3 oldCameraPosBeforeMerge;

    /// <summary>
    ///   Used to know when the player didn't scientifically split from another cell
    /// </summary>
    private bool playerGrewFromGamete;

    private MicrobeSignalCommand playerCurrentSignal = MicrobeSignalCommand.None;
    private float playerCurrentSignalActiveSeconds;

    // Player sexual reproduction helper code
    private float compatibleMateSpawnedLast = 1000;
    private float mateSpawnErrorTimer = 1000;
    private float matePositionLastUpdated = 1000;
    private float matePositionLineActiveSeconds;
    private Vector3 matePosition = Vector3.Zero;
    private bool matePositionFound;

    // These track one life, independently of the persistent achievement statistics.
    private bool playerSurvivedMajorBodyLoss;
    private int playerMostLostCellsDuringLife;
    private Vector3 originalSporePosition;
    private bool originalSporePositionValid;

    public CompoundCloudSystem Clouds { get; private set; } = null!;

    /// <summary>
    ///   The main camera. This needs to be after anything with AssignOnlyChildItemsOnDeserialize due to load order
    /// </summary>
    public MicrobeCamera Camera { get; private set; } = null!;

    public MicrobeHUD HUD { get; private set; } = null!;

    public MicrobeInspectInfo HoverInfo { get; private set; } = null!;

    public TutorialState TutorialState =>
        CurrentGame?.TutorialState ?? throw new InvalidOperationException("Game not started yet");

    public override bool HasPlayer => Player.IsAliveAndNotNull();

    public override bool HasAlivePlayer => HasPlayer && IsPlayerAlive();

    public IDaylightInfo DaylightInfo => GameWorld.LightCycle;

    public WorldGenerationSettings WorldSettings => GameWorld.WorldSettings;

    public BiomeConditions CurrentBiome => GameWorld.Map.CurrentPatch?.Biome ??
        throw new InvalidOperationException("no current patch set");

    // TODO: these two can now be made differently probably with the new save archive format
    /// <summary>
    ///   Makes saving information related to the patch manager work. This checks the patch manager against null to
    ///   make saves made in the editor after loading a save made in the editor work.
    /// </summary>
    public Patch? SavedPatchManagerPatch
    {
        get => patchManager == null! ? tempPatchManagerCurrentPatch : patchManager.ReadPreviousPatchForSave();
        set => tempPatchManagerCurrentPatch = value;
    }

    public float SavedPatchManagerBrightness
    {
        get => patchManager == null! ? tempPatchManagerBrightness : patchManager.ReadBrightnessForSave();
        set => tempPatchManagerBrightness = value;
    }

    public bool IsDisposed { get; private set; }

    public ushort CurrentArchiveVersion => SERIALIZATION_VERSION;
    public ArchiveObjectType ArchiveObjectType => (ArchiveObjectType)ThriveArchiveObjectType.MicrobeStage;

    public override MainGameState GameState => MainGameState.MicrobeStage;

    protected override ICreatureStageHUD BaseHUD => HUD;

    private LocalizedString CurrentPatchName =>
        GameWorld.Map.CurrentPatch?.Name ?? throw new InvalidOperationException("no current patch");

    public static void WriteToArchive(ISArchiveWriter writer, ArchiveObjectType type, object obj)
    {
        if (type != (ArchiveObjectType)ThriveArchiveObjectType.MicrobeStage)
            throw new NotSupportedException();

        writer.WriteObject((MicrobeStage)obj);
    }

    public static MicrobeStage ReadFromArchive(ISArchiveReader reader, ushort version, int referenceId)
    {
        if (version is > SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION);

        var scene = GD.Load<PackedScene>("res://src/microbe_stage/MicrobeStage.tscn");
        var instance = scene.Instantiate<MicrobeStage>();

        reader.ReportObjectConstructorDone(instance, referenceId);

        instance.ResolveNodeReferences();

        // Base version is different from this version
        instance.ReadBasePropertiesFromArchive(reader, reader.ReadUInt16());

        instance.wonOnce = reader.ReadBool();
        instance.movementModeShowTimer = reader.ReadDouble();
        instance.playerInColony = reader.ReadBool();
        instance.tutorialCanceledOnce = reader.ReadBool();
        instance.environmentPanelAutomaticallyOpened = reader.ReadBool();
        instance.playerOffspringTotalCount = reader.ReadInt32();
        instance.appliedPlayerGodMode = reader.ReadBool();
        instance.loadSaveAdviseSuppressed = reader.ReadBool();

        reader.ReadObjectProperties(instance.Clouds);
        reader.ReadObjectProperties(instance.Camera);
        reader.ReadObjectProperties(instance.HUD);
        instance.SavedPatchManagerPatch = reader.ReadObjectOrNull<Patch>();
        instance.SavedPatchManagerBrightness = reader.ReadFloat();

        if (version > 1)
        {
            instance.gametesMerging = reader.ReadBool();

            // See the write method.

            // instance.mergingGamete1 = reader.ReadObject<Entity>();
            // instance.mergingGamete2 = reader.ReadObject<Entity>();

            instance.gameteMergeLocation = reader.ReadVector3();
            instance.gameteMergingTimer = reader.ReadFloat();
            instance.oldCameraZoomBeforeMerge = reader.ReadFloat();
            instance.playerGrewFromGamete = reader.ReadBool();
        }

        if (version > 2)
        {
            instance.playerCurrentSignal = (MicrobeSignalCommand)reader.ReadInt32();
            instance.playerCurrentSignalActiveSeconds = reader.ReadFloat();
            instance.compatibleMateSpawnedLast = reader.ReadFloat();
            instance.matePositionLastUpdated = reader.ReadFloat();
            instance.matePositionLineActiveSeconds = reader.ReadFloat();
            instance.matePosition = reader.ReadVector3();
        }

        if (version > 3)
        {
            instance.oldCameraPosBeforeMerge = reader.ReadVector3();
        }
        else
        {
            instance.oldCameraPosBeforeMerge = instance.Camera.Position;
        }

        if (version > 4)
        {
            instance.playerSurvivedMajorBodyLoss = reader.ReadBool();
            instance.playerMostLostCellsDuringLife = reader.ReadInt32();
            instance.originalSporePosition = reader.ReadVector3();
            instance.originalSporePositionValid = reader.ReadBool();
        }

        return instance;
    }

    public void WriteToArchive(ISArchiveWriter writer)
    {
        writer.Write(SERIALIZATION_VERSION_CREATURE);
        WriteBasePropertiesToArchive(writer);

        writer.Write(wonOnce);
        writer.Write(movementModeShowTimer);
        writer.Write(playerInColony);
        writer.Write(tutorialCanceledOnce);
        writer.Write(environmentPanelAutomaticallyOpened);
        writer.Write(playerOffspringTotalCount);
        writer.Write(appliedPlayerGodMode);
        writer.Write(loadSaveAdviseSuppressed);
        writer.WriteObjectProperties(Clouds);
        writer.WriteObjectProperties(Camera);
        writer.WriteObjectProperties(HUD);
        writer.WriteObjectOrNull(SavedPatchManagerPatch);
        writer.Write(SavedPatchManagerBrightness);
        writer.Write(gametesMerging);

        // Gametes cannot be easily saved and loaded in the world (we would need marker components). Instead, they are
        // marked as not needing saving.

        // writer.WriteAnyRegisteredValueAsObject(mergingGamete1);
        // writer.WriteAnyRegisteredValueAsObject(mergingGamete2);

        writer.Write(gameteMergeLocation);
        writer.Write(gameteMergingTimer);
        writer.Write(oldCameraZoomBeforeMerge);
        writer.Write(playerGrewFromGamete);

        writer.Write((int)playerCurrentSignal);
        writer.Write(playerCurrentSignalActiveSeconds);

        writer.Write(compatibleMateSpawnedLast);
        writer.Write(matePositionLastUpdated);
        writer.Write(matePositionLineActiveSeconds);
        writer.Write(matePosition);

        writer.Write(oldCameraPosBeforeMerge);
        writer.Write(playerSurvivedMajorBodyLoss);
        writer.Write(playerMostLostCellsDuringLife);
        writer.Write(originalSporePosition);
        writer.Write(originalSporePositionValid);
    }

    /// <summary>
    ///   This method gets called the first time the stage scene is put into an active scene tree.
    ///   So returning from the editor doesn't cause this to re-run.
    /// </summary>
    public override void _Ready()
    {
        base._Ready();

        // Set a null player until we are initialised
        if (Player == default(Entity))
            Player = Entity.Null;

        // Start a new game if started directly from MicrobeStage.tscn
        CurrentGame ??= GameProperties.StartNewMicrobeGame(new WorldGenerationSettings());

        ResolveNodeReferences();

        guidanceLineScene = GD.Load<PackedScene>("res://src/engine/GuidanceLine.tscn");

        var simulationParameters = SimulationParameters.Instance;
        cytoplasm = simulationParameters.GetOrganelleType("cytoplasm");

        tutorialGUI.Visible = true;
        HUD.Init(this);
        HoverInfo.Init(Clouds, Camera);

        // Do stage setup to spawn things and set up all parts of the stage
        SetupStage();

        fluidCurrentDisplay.Init(WorldSimulation, Camera);
    }

    public override void ResolveNodeReferences()
    {
        if (NodeReferencesResolved)
            return;

        base.ResolveNodeReferences();

        HUD = GetNode<MicrobeHUD>("MicrobeHUD");
        tutorialGUI = GetNode<MicrobeTutorialGUI>("TutorialGUI");
        HoverInfo = GetNode<MicrobeInspectInfo>("PlayerHoverInfo");
        Camera = world.GetNode<MicrobeCamera>("PrimaryCamera");
        Clouds = world.GetNode<CompoundCloudSystem>("CompoundClouds");
    }

    public override void _EnterTree()
    {
        base._EnterTree();
        CheatManager.OnSpawnEnemyCheatUsed += OnSpawnEnemyCheatUsed;
        CheatManager.OnPlayerDuplicationCheatUsed += OnDuplicatePlayerCheatUsed;
        CheatManager.OnDespawnAllEntitiesCheatUsed += OnDespawnAllEntitiesCheatUsed;
        CheatManager.OnNotifySimulationFactor += OnNotifyForceSlowDown;

        // Re-register these callbacks in case it is necessary.
        // The primary registration for this is in OnGameStarted.
        if (CurrentGame != null && HUD != null!)
        {
            TutorialState.GlucoseCollecting.OnOpened += SetupPlayerForGlucoseCollecting;
            TutorialState.DayNightTutorial.OnOpened += HUD.CloseProcessPanel;
        }

        currentActiveStageForEditor = new WeakReference<IEditorMovableStage>(this);
    }

    public override void _ExitTree()
    {
        base._ExitTree();
        CheatManager.OnSpawnEnemyCheatUsed -= OnSpawnEnemyCheatUsed;
        CheatManager.OnPlayerDuplicationCheatUsed -= OnDuplicatePlayerCheatUsed;
        CheatManager.OnDespawnAllEntitiesCheatUsed -= OnDespawnAllEntitiesCheatUsed;
        CheatManager.OnNotifySimulationFactor -= OnNotifyForceSlowDown;

        DebugOverlays.Instance.OnWorldDisabled(WorldSimulation);

        if (CurrentGame != null)
        {
            TutorialState.GlucoseCollecting.OnOpened -= SetupPlayerForGlucoseCollecting;
            TutorialState.DayNightTutorial.OnOpened -= HUD.CloseProcessPanel;
        }

        if (currentActiveStageForEditor != null && currentActiveStageForEditor.TryGetTarget(out var stage) &&
            stage == this)
        {
            currentActiveStageForEditor = null;
        }
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (StageLoadingState != LoadState.NotLoading)
            return;

        WorldPosition playerPosition = default;

        if (HasPlayer)
        {
            try
            {
                // Intentional copy here to simplify the later block that also wants to use the player position
                playerPosition = Player.Get<WorldPosition>();
                WorldSimulation.ReportPlayerPosition(playerPosition.Position);
                DebugOverlays.Instance.ReportPositionCoordinates(playerPosition.Position);
            }
            catch (Exception e)
            {
                GD.PrintErr("Can't read player position: " + e);
            }

            HandleMovementModePrompt(delta);
        }

        bool playerAlive = HasAlivePlayer;

        if (WorldSimulation.ProcessAll((float)delta))
        {
            // If game logic didn't run, the debug labels don't need to update
            DebugOverlays.Instance.UpdateActiveEntities(WorldSimulation);
        }

        if (gameOver || playerExtinctInCurrentPatch)
            return;

        if (playerAlive != HasAlivePlayer)
        {
            // Player just became dead
            GD.Print("Detected player is no longer alive after last simulation update");
            OnPlayerDied(Player);
            playerAlive = false;
        }

        if (HasPlayer)
        {
            DebugOverlays.Instance.ReportLookingAtCoordinates(Camera.CursorWorldPos);
            DebugOverlays.Instance.ReportHeatValue(WorldSimulation.SampleTemperatureAt(Camera.CursorWorldPos));

            TutorialState.SendEvent(TutorialEventType.MicrobePlayerOrientation,
                new RotationEventArgs(playerPosition.Rotation, playerPosition.Rotation.GetEuler()), this);

            TutorialState.SendEvent(TutorialEventType.MicrobePlayerCompounds,
                new CompoundBagEventArgs(Player.Get<CompoundStorage>().Compounds), this);

            TutorialState.SendEvent(TutorialEventType.MicrobePlayerTotalCollected,
                new CompoundEventArgs(Player.Get<CompoundAbsorber>().TotalAbsorbedCompounds ??
                    throw new Exception("Player is missing absorbed compounds")), this);

            int newColonySize;

            // TODO: if we start getting a ton of tutorial stuff reported each frame we should only report stuff when
            // relevant, for example only when in a colony or just leaving a colony should the player colony
            // info be sent
            if (Player.Has<MicrobeColony>())
            {
                ref var colony = ref Player.Get<MicrobeColony>();

                TutorialState.SendEvent(TutorialEventType.MicrobePlayerColony,
                    new MicrobeColonyEventArgs(true, colony.ColonyMembers.Length,
                        Player.Has<MulticellularSpeciesMember>()), this);

                if (playerAlive && GameWorld.PlayerSpecies is MulticellularSpecies)
                {
                    MakeEditorForFreebuildAvailable();
                }

                if (!playerInColony)
                {
                    playerInColony = true;
                    AchievementEvents.ReportPlayerInCellColony();
                }

                newColonySize = colony.ColonyMembers.Length;
            }
            else if (playerAlive)
            {
                MakeEditorForFreebuildAvailable();
                playerInColony = false;
                newColonySize = 1;
            }
            else
            {
                newColonySize = 0;
            }

            UpdateMulticellularAchievements(newColonySize);

            if (lastSeenPlayerColonySize != newColonySize)
            {
                if (GameWorld.PlayerSpecies is MulticellularSpecies && newColonySize > 0)
                    AchievementEvents.ReportMulticellularColonySize(newColonySize);

                if (UpdateZoomLevels(Player.Has<MulticellularSpeciesMember>()))
                {
                    // New size is taken into account now
                    lastSeenPlayerColonySize = newColonySize;
                }
            }

            if (Player.Has<CompoundStorage>())
            {
                var storage = Player.Get<CompoundStorage>();
                var compounds = storage.Compounds;
                HUD.UpdateRadiationBar(compounds.GetCompoundAmount(Compound.Radiation),
                    compounds.GetCapacityForCompound(Compound.Radiation), Constants.RADIATION_WARNING);
            }

            elapsedSinceEntityPositionCheck += delta;

            if (elapsedSinceEntityPositionCheck > Constants.TUTORIAL_ENTITY_POSITION_UPDATE_INTERVAL)
            {
                elapsedSinceEntityPositionCheck = 0;

                if (TutorialState.WantsNearbyCompoundInfo())
                {
                    TutorialState.SendEvent(TutorialEventType.MicrobeCompoundsNearPlayer,
                        new EntityPositionEventArgs(Clouds.FindCompoundNearPoint(playerPosition.Position,
                            Compound.Glucose)), this);
                }

                if (TutorialState.WantsNearbyEngulfableInfo())
                {
                    // Filter to spawned engulfables that can be despawned (this likely just filters out the player
                    // themselves
                    ref var engulfer = ref Player.Get<Engulfer>();

                    var position = engulfer.FindNearestEngulfableSlow(ref Player.Get<CellProperties>(),
                        ref Player.Get<OrganelleContainer>(), ref Player.Get<WorldPosition>(),
                        Player.Get<CompoundStorage>().Compounds, Player, Player.Get<SpeciesMember>().ID,
                        WorldSimulation, skipLikelyTooFastTargets: true);

                    TutorialState.SendEvent(TutorialEventType.MicrobeChunksNearPlayer,
                        new EntityPositionEventArgs(position), this);
                }

                guidancePosition = TutorialState.GetPlayerGuidancePosition();
            }

            if (guidancePosition != null)
            {
                guidanceLine.Visible = true;

                // This needs to be re-read here to avoid line jitter
                guidanceLine.LineStart = Player.Get<WorldPosition>().Position;
                guidanceLine.SetLineEnd(guidancePosition.Value);
            }
            else
            {
                guidanceLine.Visible = false;
            }

            if (waitingForWelcomeTutorialToEnd)
            {
                // Check if the welcome tutorial has ended
                if (TutorialState.MicrobeStageWelcome.Complete)
                {
                    waitingForWelcomeTutorialToEnd = false;

                    // Restore panel state if tutorials won't be played
                    bool showCompounds = TutorialState.GlucoseCollecting.Complete;
                    bool showEnvironment = TutorialState.DayNightTutorial.Complete;

                    if (showEnvironment)
                        HUD.ShowEnvironmentPanel();

                    if (showCompounds)
                        HUD.ShowCompoundPanel();
                }
            }

            if (!environmentPanelAutomaticallyOpened)
            {
                // Open panel automatically if taking radiation
                var compounds = Player.Get<CompoundStorage>().Compounds;
                if (compounds.GetCompoundAmount(Compound.Radiation) > 0.1f)
                {
                    HUD.ShowEnvironmentPanel();
                    environmentPanelAutomaticallyOpened = true;
                }
            }

            if (TutorialState.Enabled)
            {
                if (GameWorld.HasExternalEffectForSpecies(GameWorld.PlayerSpecies, true))
                {
                    TutorialState.SendEvent(TutorialEventType.PlayerSpeciesMemberDied, EventArgs.Empty, this);
                }
            }

            // Apply player god mode
            ref var playerHealth = ref Player.Get<Health>();

            if (playerHealth.Invulnerable != CheatManager.GodMode)
            {
                // Only reset invulnerability if set by god mode
                if (playerHealth.Invulnerable && appliedPlayerGodMode)
                {
                    playerHealth.Invulnerable = false;
                    appliedPlayerGodMode = false;
                }
                else if (!playerHealth.Invulnerable)
                {
                    GD.Print("Enabling microbe god mode");
                    playerHealth.Invulnerable = true;
                    appliedPlayerGodMode = true;
                }
            }

            if (appliedUnlimitGrowthSpeed != CheatManager.UnlimitedGrowthSpeed)
            {
                appliedUnlimitGrowthSpeed = CheatManager.UnlimitedGrowthSpeed;
                CurrentGame!.GameWorld.WorldSettings.Difficulty.SetGrowthRateLimitCheatOverride(!CheatManager
                    .UnlimitedGrowthSpeed);
            }

            ref var processor = ref Player.Get<BioProcesses>();
            if (processor.ProcessStatistics != null && Player.Has<CompoundStorage>())
            {
                // Send photosynthesis and radiation stats to achievements
                SendProductionTypesToAchievements(ref processor);
            }
            else
            {
                GD.PrintErr("Player process component is missing speed statistics");
            }

            HandlePlayerSignals((float)delta);
        }
        else
        {
            guidanceLine.Visible = false;
            mateGuidanceLine.Visible = false;

            HUD.UpdateRadiationBar(0, 1, 1);
        }

        if (gametesMerging)
        {
            UpdateGameteMergeAnimation(delta);
        }

        UpdateLinePlayerPosition();
    }

    public override void OnFinishTransitioning()
    {
        base.OnFinishTransitioning();

        if (GameWorld.PlayerSpecies is not MulticellularSpecies)
        {
            TutorialState.SendEvent(TutorialEventType.EnteredMicrobeStage,
                new AggregateEventArgs(new CallbackEventArgs(() => HUD.ShowPatchName(CurrentPatchName.ToString())),
                    new GameWorldEventArgs(GameWorld)), this);
        }
        else
        {
            TutorialState.SendEvent(TutorialEventType.EnteredMulticellularStage, EventArgs.Empty, this);
        }
    }

    public override void OnFinishLoading(Save save)
    {
        OnFinishLoading();
    }

    public override void StartNewGame()
    {
        CurrentGame = GameProperties.StartNewMicrobeGame(new WorldGenerationSettings());

        UpdatePatchSettings(!TutorialState.Enabled);

        base.StartNewGame();
    }

    public override void StartMusic()
    {
        var biome = CurrentGame!.GameWorld.Map.CurrentPatch!.BiomeTemplate;

        Jukebox.Instance.PlayCategory(GameWorld.PlayerSpecies is MulticellularSpecies ?
            "MulticellularStage" :
            "MicrobeStage", biome.ActiveMusicContexts);
    }

    [RunOnKeyDown("g_pause", RunWhilePaused = true)]
    public void PauseKeyPressed()
    {
        // Check nothing else has keyboard focus and pause the game
        if (HUD.GetFocusOwner() == null)
        {
            HUD.PauseButtonPressed(!HUD.Paused);
        }
    }

    [RunOnKeyDown("g_toggle_speed_mode")]
    public void ToggleSpeedMode()
    {
        HUD.ApplySpeedMode(!HUD.GetCurrentSpeedMode());
    }

    public bool PlayerUsesSexualReproduction()
    {
        if (HasAlivePlayer)
        {
            if (Player.TryGet(out MulticellularSpeciesMember speciesMember))
            {
                return speciesMember.Species.ReproductionMethod is MulticellularReproductionMethod.SexualAnisogamy
                    or MulticellularReproductionMethod.SexualIsogamy;
            }
        }

        // Look in the species to find info
        if (GameWorld.PlayerSpecies is MulticellularSpecies directMulticell)
        {
            return directMulticell.ReproductionMethod is MulticellularReproductionMethod.SexualAnisogamy
                or MulticellularReproductionMethod.SexualIsogamy;
        }

        // Not multicellular or info not available
        return false;
    }

    public void PlayerShootGamete()
    {
        if (!HasAlivePlayer || CurrentGame == null)
            return;

        // If a gamete already hit something, don't allow spamming the button any more
        if (gametesMerging)
            return;

        if (!Player.Has<MulticellularGrowth>() || !Player.Has<MulticellularSpeciesMember>())
            return;

        if (!Player.Has<MicrobeColony>())
        {
            ToolTipManager.Instance.ShowPopup(
                Localization.Translate("ERROR_REQUIRED_AT_LEAST_TWO_CELLS_FOR_SEXUAL_REPRODUCTION"), 5);
            return;
        }

        ref var growth = ref Player.Get<MulticellularGrowth>();
        ref var colony = ref Player.Get<MicrobeColony>();
        ref var species = ref Player.Get<MulticellularSpeciesMember>();

        if (growth.IsASpore)
            return;

        bool canShootGamete = false;

        if (growth.EnoughResourcesForBudding)
        {
            canShootGamete = true;
        }
        else if (CurrentGame.FreeBuild)
        {
            // Can shoot anyway in freebuild at any time
            canShootGamete = true;
        }

        if (!canShootGamete)
        {
            // TODO: detect if the editor cheat was used and allow once
            GD.Print("Not enough resources to fire gamete yet (and not in freebuild)");
            return;
        }

        try
        {
            growth.ShootGamete(ref colony, Player, species.Species, WorldSimulation, this, WorldSimulation.SpawnSystem,
                true);
        }
        catch (Exception e)
        {
            GD.PrintErr("Multicellular gamete spawn failed: ", e);
        }
    }

    public override void SetSpecialViewMode(ViewMode mode)
    {
        if (mode == ViewMode.Normal)
        {
            heatViewOverlay.Visible = false;
        }
        else if (mode == ViewMode.Heat)
        {
            heatViewOverlay.Visible = true;
        }
        else
        {
            base.SetSpecialViewMode(mode);
        }
    }

    public void RecordPlayerReproduction()
    {
        GameWorld.StatisticsTracker.PlayerReproductionStatistic.RecordPlayerReproduction(Player,
            GameWorld.Map.CurrentPatch!.BiomeTemplate);
    }

    public ResolvedMicrobeTolerances GetSpeciesTolerances(MicrobeSpecies microbeSpecies)
    {
        // Use caching to speed up spawning
        lock (resolvedTolerancesCache)
        {
            if (resolvedTolerancesCache.TryGetValue(microbeSpecies, out var cached))
                return cached;

            var tolerances =
                MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(microbeSpecies, CurrentBiome);

            cached = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);

            resolvedTolerancesCache[microbeSpecies] = cached;

            return cached;
        }
    }

    public ResolvedMicrobeTolerances GetSpeciesTolerances(MulticellularSpecies multicellularSpecies)
    {
        // Use caching to speed up spawning
        lock (resolvedMulticellularTolerances)
        {
            if (resolvedMulticellularTolerances.TryGetValue(multicellularSpecies, out var cached))
                return cached;

            var tolerances =
                MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(multicellularSpecies, CurrentBiome,
                    WorldSettings);

            cached = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(tolerances);

            resolvedMulticellularTolerances[multicellularSpecies] = cached;

            return cached;
        }
    }

    public float GetSpeciesTerrainCollisionRadius(Species species)
    {
        lock (resolvedSpeciesRadii)
        {
            if (resolvedSpeciesRadii.TryGetValue(species, out var radius))
                return radius;

            if (species is MulticellularSpecies multicellularSpecies)
            {
                radius = CalculateMulticellularTerrainCollisionRadius(multicellularSpecies);
            }
            else if (species is not MicrobeSpecies microbeSpecies)
            {
                GD.PrintErr($"MicrobeStage asked to calculate radius of unsupported species type: {species.GetType()}");
                return Spawner.DEFAULT_SPAWN_RADIUS;
            }
            else
            {
                var membraneData =
                    MembraneComputationHelpers.GetOrComputeMembraneShape(microbeSpecies.Organelles.Organelles,
                        microbeSpecies.MembraneType);

                radius = membraneData.Radius;

                if (microbeSpecies.IsBacteria)
                    radius *= Constants.BACTERIA_CELL_SCALE;
            }

            resolvedSpeciesRadii[species] = radius;
            return radius;
        }
    }

    /// <summary>
    ///   Switches to the editor
    /// </summary>
    public override void MoveToEditor()
    {
        if (!HasPlayer || Player.Get<Health>().Dead || PlayerIsEngulfed(Player))
        {
            GD.PrintErr("Player object disappeared, died, or was engulfed while transitioning to the editor");
            OnStopGameteMerge();
            HUD.OnCancelEditorEntry();
            return;
        }

        if (CurrentGame == null)
            throw new InvalidOperationException("Stage has no current game");

        // Update endosymbiosis progress now that the player got to the editor
        if (Player.Has<TemporaryEndosymbiontInfo>())
        {
            ref var endosymbiontInfo = ref Player.Get<TemporaryEndosymbiontInfo>();

            endosymbiontInfo.UpdateEndosymbiosisProgress(Player.Get<SpeciesMember>().Species);
        }

        Node sceneInstance;

        // If doing gamete merge, teleport the player there to prepare the player for the next life
        if (gametesMerging)
        {
            GD.Print("Entering editor after gamete merge, so teleporting the player to the target position");
            playerGrewFromGamete = true;
            ref var physics = ref Player.Get<Physics>();
            ref var position = ref Player.Get<WorldPosition>();
            physics.TeleportTo(ref position, gameteMergeLocation, WorldSimulation);

            // And despawn the gametes
            if (mergingGamete1.IsAliveAndNotNull())
                WorldSimulation.DestroyEntity(mergingGamete1);
            if (mergingGamete2.IsAliveAndNotNull())
                WorldSimulation.DestroyEntity(mergingGamete2);

            mergingGamete1 = Entity.Null;
            mergingGamete2 = Entity.Null;
        }
        else
        {
            playerGrewFromGamete = false;
        }

        if (Player.Has<MulticellularSpeciesMember>())
        {
            CheckMulticellularReproductionAchievements(playerGrewFromGamete);

            // Player is a multicellular species, go to multicellular editor

            // Also need to update endosymbiosis info from all colony members
            if (Player.Has<MicrobeColony>())
            {
                ref var colony = ref Player.Get<MicrobeColony>();
                foreach (var member in colony.ColonyMembers)
                {
                    // Skip duplicate counting
                    if (member == Player)
                        continue;

                    if (member.Has<TemporaryEndosymbiontInfo>())
                    {
                        ref var endosymbiontInfo = ref member.Get<TemporaryEndosymbiontInfo>();

                        endosymbiontInfo.UpdateEndosymbiosisProgress(member.Get<SpeciesMember>().Species);
                    }
                }
            }

            var scene = SceneManager.Instance.LoadScene(MainGameState.MulticellularEditor);

            sceneInstance = scene.Instantiate();
            var editor = (MulticellularEditor)sceneInstance;

            editor.CurrentGame = CurrentGame;
            editor.ReturnToStage = this;
            editor.UsedSexualReproduction = playerGrewFromGamete;

            // TODO: severely limit the MP points in awakening stage
        }
        else
        {
            // This might not be required any more, but just for extra safety this is here
            if (Player.Has<MicrobeColony>())
            {
                GD.PrintErr("Editor button was enabled and pressed while the player is in a colony");
                MovingToEditor = false;
                return;
            }

            var scene = SceneManager.Instance.LoadScene(MainGameState.MicrobeEditor);

            sceneInstance = scene.Instantiate();
            var editor = (MicrobeEditor)sceneInstance;

            editor.CurrentGame = CurrentGame;
            editor.ReturnToStage = this;

            if (playerGrewFromGamete)
            {
                GD.Print("Player grew from gamete, but we are going to the microbe editor!");
            }
        }

        GiveReproductionPopulationBonus();

        RecordPlayerReproduction();

        PauseMenu.Instance.ReportStageTransition();

        // We don't free this here as the editor will return to this scene
        if (SceneManager.Instance.SwitchToScene(sceneInstance, true) != this)
        {
            throw new Exception("failed to keep the current scene root");
        }

        MovingToEditor = false;
    }

    /// <summary>
    ///   Moves to the multicellular editor (the first time)
    /// </summary>
    public void MoveToMulticellular()
    {
        if (!HasPlayer || Player.Get<Health>().Dead || !Player.Has<MicrobeColony>() || PlayerIsEngulfed(Player))
        {
            GD.PrintErr("Player object disappeared or died (or not in a colony) while trying to become multicellular");
            OnStopGameteMerge();
            HUD.OnCancelEditorEntry();
            return;
        }

        ref var entitySpecies = ref Player.Get<SpeciesMember>();

        var previousSpecies = entitySpecies.Species;
        previousSpecies.Obsolete = true;

        // Log becoming multicellular in the timeline
        GameWorld.LogEvent(new LocalizedString("TIMELINE_SPECIES_BECAME_MULTICELLULAR",
            previousSpecies.FormattedNameBbCodeUnstyled), true, false, "multicellularTimelineMembraneTouch.png");

        GameWorld.Map.CurrentPatch!.LogEvent(
            new LocalizedString("TIMELINE_SPECIES_BECAME_MULTICELLULAR", previousSpecies.FormattedNameBbCodeUnstyled),
            true, false, "multicellularTimelineMembraneTouch.png");

        if (WorldSimulation.Processing)
            throw new Exception("This shouldn't be ran while world is in the middle of a simulation");

        // The player species changes type below, so any existing run has stale species data. This also needs to
        // happen before the conversion because an in-progress run must not inspect the species while it is being
        // changed.
        if (GameWorld.ResetAutoEvoRun())
        {
            GD.Print("Aborted the existing auto-evo run before moving the player to the multicellular stage");
        }

        GD.Print("Disbanding colony and becoming multicellular");

        // Move to multicellular always happens when the player is in a colony, so we force-disband that here before
        // proceeding
        if (!MicrobeColonyHelpers.UnbindAllOutsideGameUpdate(Player, WorldSimulation, true))
            GD.PrintErr("Failed to disband player colony before moving to multicellular");

        if (Player.Has<MicrobeColony>())
            throw new Exception("Unbind failed");

        GiveReproductionPopulationBonus();

        var playerSpeciesMicrobes = GetAllPlayerSpeciesMicrobes();

        // Re-apply species here so that the player cell knows it is multicellular after this.
        // Also, apply species here to other members of the player's previous species.
        // This prevents previous members of the player's colony from immediately being hostile.
        bool playerHandled = false;

        var multicellularSpecies = GameWorld.ChangeSpeciesToMulticellular(previousSpecies, true);
        foreach (var microbe in playerSpeciesMicrobes)
        {
            // Direct component setting is safe as we verified above we aren't running during a simulation update
            microbe.Remove<MicrobeSpeciesMember>();
            microbe.Set(new SpeciesMember(multicellularSpecies));
            microbe.Add(new MulticellularSpeciesMember(multicellularSpecies,
                multicellularSpecies.ModifiableCellTypes[0], 0));

            microbe.Add(new MulticellularGrowth(multicellularSpecies));

            if (microbe.Has<PlayerMarker>())
                playerHandled = true;
        }

        if (!playerHandled)
            throw new Exception("Did not find player to apply multicellular species to");

        GameWorld.NotifySpeciesChangedStages();

        // Make sure no queued player species can spawn with the old species
        WorldSimulation.SpawnSystem.ClearSpawnQueue();

        var scene = SceneManager.Instance.LoadScene(MainGameState.MulticellularEditor);

        var editor = scene.Instantiate<MulticellularEditor>();

        editor.CurrentGame = CurrentGame ?? throw new InvalidOperationException("Stage has no current game");
        editor.ReturnToStage = this;

        GD.Print("Switching to multicellular editor");

        // We don't free this here as the editor will return to this scene
        if (SceneManager.Instance.SwitchToScene(editor, true) != this)
        {
            throw new Exception("failed to keep the current scene root");
        }

        // We now allow endosymbiosis in multicellular, so we don't cancel endosymbiosis here

        MovingToEditor = false;
    }

    /// <summary>
    ///   Moves to the macroscopic editor (the first time)
    /// </summary>
    public void MoveToMacroscopic()
    {
        if (!HasPlayer || Player.Get<Health>().Dead || !Player.Has<MicrobeColony>())
        {
            GD.PrintErr("Player object disappeared or died (or not in a colony) while trying to become macroscopic");
            return;
        }

        var playerSpeciesGeneric = Player.Get<SpeciesMember>().Species;
        var playerSpeciesOld = playerSpeciesGeneric as MulticellularSpecies;

        if (playerSpeciesOld is null)
        {
            GD.PrintErr("Player species is not a multicellular species");
            return;
        }

        if (!playerSpeciesOld.IsReadyForMacroscopic)
        {
            GD.PrintErr("Player species doesn't fulfill macroscopic requirements, cannot move to macroscopic");
            return;
        }

        GD.Print("Becoming macroscopic");

        // We don't really need to handle the player state or anything like that here as once we go to the late
        // multicellular editor, we never return to the microbe stage. So we don't need that much setup as becoming
        // multicellular

        // We don't really need to disband the colony here

        GiveReproductionPopulationBonus();

        CurrentGame!.EnterPrototypes();

        // See the comment in MicrobeStage.MoveToMacroscopic
        if (GameWorld.ResetAutoEvoRun())
        {
            GD.Print("Aborted the existing auto-evo run before moving the player to the macroscopic stage");
        }

        var modifiedSpecies = GameWorld.ChangeSpeciesToMacroscopic(playerSpeciesOld);

        // Similar code as in the MetaballBodyEditorComponent to prevent the player automatically getting stuck
        // underwater in the awakening stage
        if (modifiedSpecies.MacroscopicType == MacroscopicSpeciesType.Awakened)
        {
            GD.Print("Preventing player from becoming awakened too soon");
            modifiedSpecies.KeepPlayerInAwareStage();
        }

        GameWorld.NotifySpeciesChangedStages();

        var scene = SceneManager.Instance.LoadScene(MainGameState.MacroscopicEditor);

        var editor = scene.Instantiate<MacroscopicEditor>();

        editor.CurrentGame = CurrentGame ?? throw new InvalidOperationException("Stage has no current game");

        // We'll start off in a brand-new stage in the macroscopic part
        editor.ReturnToStage = null;

        GD.Print("Switching to macroscopic editor");

        SceneManager.Instance.SwitchToScene(editor, false);

        // TODO: Implement unlock statistics for the macroscopic stage before removing this
        GameWorld.UnlockProgress.UnlockAll = true;

        if (GameWorld.PlayerSpecies != modifiedSpecies)
            GD.PrintErr("Player species did not get updated");

        // Endosymbiosis is no longer possible in macroscopic
        GameWorld.PlayerSpecies.Endosymbiosis.CancelAllEndosymbiosisTargets();

        MovingToEditor = false;
    }

    public override void OnReturnFromEditor()
    {
        // If switched on, always reset the whole patch, including the player
        if (GameWorld.WorldSettings.AlwaysResetEnvironment)
        {
            // Despite destroying all entities, we need to call some other despawning methods first to ensure that all
            // necessary data is deleted.
            patchManager.DespawnAll();
            WorldSimulation.DestroyAllEntities();
            SpawnPlayer();
        }

        UpdatePatchSettings();
        UpdateTerrainDensityModifier();

        base.OnReturnFromEditor();

        ProceduralDataCache.Instance.OnEnterState(MainGameState.MicrobeStage);

        // Add a cloud of glucose if difficulty settings call for it
        if (GameWorld.WorldSettings.FreeGlucoseCloud)
        {
            Clouds.AddCloud(Compound.Glucose, 200000.0f,
                Player.Get<WorldPosition>().Position + new Vector3(0.0f, 0.0f, -25.0f));
        }

        // Ensure gamete merge status is not ongoing
        OnStopGameteMerge();

        if (oldCameraZoomBeforeMerge > 0)
        {
            GD.Print("Restoring camera height to state before gamete animation: ", oldCameraZoomBeforeMerge);
            Camera.CameraHeight = oldCameraZoomBeforeMerge;
            oldCameraZoomBeforeMerge = 0;
        }

        WorldSimulation.CameraFollowSystem.Disabled = false;

        // When true, another cell is spawned next to the player that, scientifically speaking, the player would have
        // split from
        bool spawnAnotherCell = true;

        // If using sexual reproduction, do not spawn another member as we came from a gamete merge
        if (playerGrewFromGamete)
        {
            spawnAnotherCell = false;
            playerGrewFromGamete = false;

            GD.Print("Player grew from gamete, so not spawning another cell");
        }

        // Check win conditions

        // TODO: remove this entirely once macroscopic stage is no longer a prototype
        if (!CurrentGame!.FreeBuild && GameWorld.PlayerSpecies.Generation >= 25 &&
            GameWorld.PlayerSpecies.Population >= 300 &&
            GameWorld.PlayerSpecies is MulticellularSpecies multicellular && !wonOnce)
        {
            // To make it less likely for the "you have won" and the multicellular tutorial popups to appear at the
            // same time require the player to have done some multicellular placing
            if (multicellular.GameplayCells.Count >= 10)
            {
                HUD.ToggleWinBox();
                wonOnce = true;
            }
        }

        loadSaveAdviceTriggered = false;

        var playerSpecies = Player.Get<SpeciesMember>().Species;

        // Update the player environmental properties
        ref var bioProcesses = ref Player.Get<BioProcesses>();

        // Make sure there's no way this cache has outdated values
        ClearResolvedTolerancesCache();

        var environmentalEffects = new MicrobeEnvironmentalEffects
        {
            OsmoregulationMultiplier = 1,
            HealthMultiplier = 1,
            ProcessSpeedModifier = 1,
        };

        var workData1 = new List<Hex>();
        var workData2 = new List<Hex>();
        bool playerHasThermoplast = false;

        // Update the player's cell
        ref var cellProperties = ref Player.Get<CellProperties>();

        ref var compoundStorage = ref Player.Get<CompoundStorage>();

        bool playerIsMulticellular = Player.Has<MulticellularSpeciesMember>();

        if (playerIsMulticellular)
        {
            ref var multicellularSpeciesType = ref Player.Get<MulticellularSpeciesMember>();

            var resolvedTolerances = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(
                MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(multicellularSpeciesType.Species,
                    CurrentBiome, WorldSettings));

            // Allow updating the first cell type to reproduce (reproduction order changed)
            multicellularSpeciesType.MulticellularCellType = multicellularSpeciesType.Species.FirstCellTypeToSpawn();

            float adjacencyBonus = 1.0f;

            // Spores are exempt from the organism size penalty
            float sizePenalty = 1.0f;

            ref var growth = ref Player.Get<MulticellularGrowth>();

            if (multicellularSpeciesType.Species.ReproductionMethod == MulticellularReproductionMethod.Sporulation)
            {
                // Returning from the editor turns the player into a new spore. Do not carry over the growth state
                // from the colony that entered the editor, otherwise germination can treat the spore as a fully grown
                // colony.
                growth.ResetGrowthProgress();
                growth.IsASpore = true;
            }
            else
            {
                growth.IsASpore = false;

                sizePenalty = multicellularSpeciesType.Species.GetSizePenaltyMultiplier(WorldSettings);

                if (multicellularSpeciesType.Species.ReproductionMethod is MulticellularReproductionMethod.Budding
                    or MulticellularReproductionMethod.MassBudding)
                {
                    adjacencyBonus = multicellularSpeciesType.Species.GetAdjacencySpecializationBonus(0);
                }
            }

            // If the player has a colony, all resources need to be transferred to the stem cell to avoid them being
            // lost after other colony members are deleted
            if (Player.TryGet<MicrobeColony>(out var colony))
            {
                var compounds = compoundStorage.Compounds.Compounds;

                foreach (var compound in colony.GetCompounds().GetCompoundDictionary())
                {
                    compounds[compound.Key] = compound.Value;
                }
            }

            var totalSpecializationBonus = multicellularSpeciesType.MulticellularCellType.CellTypeSpecializationBonus *
                adjacencyBonus * sizePenalty;

            environmentalEffects.ApplyEffects(resolvedTolerances, totalSpecializationBonus, ref bioProcesses);

            cellProperties.ReApplyCellTypeProperties(ref environmentalEffects, Player,
                multicellularSpeciesType.MulticellularCellType, multicellularSpeciesType.Species,
                totalSpecializationBonus, WorldSimulation, workData1, workData2);
        }
        else
        {
            ref var species = ref Player.Get<MicrobeSpeciesMember>();

            var resolvedTolerances = MicrobeEnvironmentalToleranceCalculations.ResolveToleranceValues(
                MicrobeEnvironmentalToleranceCalculations.CalculateTolerances(species.Species, CurrentBiome));

            environmentalEffects.ApplyEffects(resolvedTolerances, species.Species.CellTypeSpecializationBonus,
                ref bioProcesses);

            cellProperties.ReApplyCellTypeProperties(ref environmentalEffects, Player,
                species.Species, species.Species, species.Species.CellTypeSpecializationBonus, WorldSimulation,
                workData1, workData2);

            foreach (var organelle in species.Species.Organelles)
            {
                if (organelle.Definition.HasHeatCollection)
                {
                    playerHasThermoplast = true;
                    break;
                }
            }
        }

        // Update player sex if it was changed in the editor
        var playerSex = GameteType.All;

        // Set the type selected in the editor
        if (GameWorld.PlayerSpecies is MulticellularSpecies multicellularSpecies)
        {
            playerSex = multicellularSpecies.PlayerGamete;
        }

        if (Player.Has<MicrobeSex>())
        {
            ref var sexComponent = ref Player.Get<MicrobeSex>();
            sexComponent.Sex = playerSex;
        }
        else
        {
            Player.Add(new MicrobeSex { Sex = playerSex });
        }

        UpdateZoomLevels(playerIsMulticellular);

        Player.Set(environmentalEffects);

        var playerCompounds = Player.Get<CompoundStorage>().Compounds;

        var playerPosition = Player.Get<WorldPosition>().Position;

        // Setup handling for what happens to compounds after reproduction
        Dictionary<Compound, float>? topUpToCustom = null;
        bool topUp = false;

        switch (GameWorld.WorldSettings.Difficulty.ReproductionCompounds)
        {
            case ReproductionCompoundHandling.SplitWithSister:
                // Default handling
                break;
            case ReproductionCompoundHandling.KeepAsIs:
                topUpToCustom = playerCompounds.Compounds.CloneShallow();
                break;
            case ReproductionCompoundHandling.TopUpWithInitial:
                topUp = true;
                break;
            case ReproductionCompoundHandling.TopUpOnPatchChange:
            {
                if (switchedPatchInEditorForCompounds)
                {
                    topUp = true;
                }

                break;
            }

            default:
                GD.PrintErr("Unknown handling of reproduction compounds mode: " +
                    $"{GameWorld.WorldSettings.Difficulty.ReproductionCompounds}");
                break;
        }

        switchedPatchInEditorForCompounds = false;

        // Spawn another cell from the player species.
        if (spawnAnotherCell)
        {
            // This needs to be done after updating the player so that multicellular organisms are accurately separated.
            cellProperties.Divide(ref Player.Get<OrganelleContainer>(), Player, playerSpecies, WorldSimulation,
                this, WorldSimulation.SpawnSystem, (ref daughter, commandBuffer) =>
                {
                    // Mark as a player-reproduced entity
                    commandBuffer.Add(daughter, new PlayerOffspring
                    {
                        OffspringOrderNumber = ++playerOffspringTotalCount,
                    });

                    // If multicellular, we want that other cell colony to be fully grown to show budding in action
                }, MulticellularSpawnState.FullColony);

            // This is queued to run on the world after the next update as that's when the duplicate entity will spawn.
            // The entity is not forced to spawn here immediately to reduce the lag impact that is already caused by
            // switching from the editor back to the stage scene.
            WorldSimulation.Invoke(() =>
            {
                // We need to find the entity reference of the offspring that was spawned last frame
                var doNotDespawn = PlayerOffspringHelpers.FindLatestSpawnedOffspring(WorldSimulation.EntitySystem);

#if DEBUG
                if (doNotDespawn.IsAliveAndNotNull() && !doNotDespawn.Has<Spawned>())
                {
                    throw new Exception(
                        "Spawned player offspring has no spawned component, microbe reproduction method is" +
                        "working incorrectly");
                }
#endif

                WorldSimulation.SpawnSystem.EnsureEntityLimitAfterPlayerReproduction(playerPosition, doNotDespawn);
            });
        }

        // After compounds are redistributed, send whatever was given to the player to the delayed storage.
        // If the player's reproduction method isn't mass budding, just ensure that the compounds are under capacity.
        if (playerIsMulticellular)
        {
            ref var multicellularSpeciesType = ref Player.Get<MulticellularSpeciesMember>();

            var compounds = compoundStorage.Compounds.Compounds;

            if (multicellularSpeciesType.Species.ReproductionMethod == MulticellularReproductionMethod.MassBudding)
            {
                ref var growth = ref Player.Get<MulticellularGrowth>();
                growth.MassBuddingDelayedCompoundStorage ??= new Dictionary<Compound, float>();

                foreach (var compound in compounds)
                {
                    growth.MassBuddingDelayedCompoundStorage[compound.Key] = compound.Value;
                }

                compounds.Clear();
            }
            else
            {
                foreach (var compound in compounds)
                {
                    compounds[compound.Key] = MathF.Min(compound.Value,
                        compoundStorage.Compounds.GetCapacityForCompound(compound.Key, true));
                }
            }
        }

        // Handle the compound modes
        if (topUp)
        {
            // Top up with the player species definitions of the initial compounds
            playerCompounds.AddInitialCompounds(playerSpecies.InitialCompounds);
        }
        else if (topUpToCustom != null)
        {
            foreach (var originalCompound in topUpToCustom)
            {
                // Copy each compound but ignore is useful setting to ensure all are copied and nothing is accidentally
                // wasted (but also don't allow adding past capacity so this specific add method is used)
                playerCompounds.TopUpCompound(originalCompound.Key, originalCompound.Value);
            }
        }

        HUD.ClearSignalingCommandsOnEditorExitIfNecessary(Player);

        if (!CurrentGame.TutorialState.Enabled)
        {
            tutorialGUI.EventReceiver?.OnTutorialDisabled();

            if (!tutorialCanceledOnce)
            {
                GD.Print("Showing compounds panel as tutorial has been cancelled");
                HUD.ShowCompoundPanel();
                HUD.ShowEnvironmentPanel();

                tutorialCanceledOnce = true;
            }
        }
        else
        {
            // Show day/night cycle tutorial when entering a patch with sunlight
            if (GameWorld.WorldSettings.DayNightCycleEnabled)
            {
                var patchSunlight = GameWorld.Map.CurrentPatch!.Biome
                    .GetCompound(Compound.Sunlight, CompoundAmountType.Biome).Ambient;

                if (patchSunlight > Constants.DAY_NIGHT_TUTORIAL_LIGHT_MIN)
                {
                    TutorialState.SendEvent(TutorialEventType.MicrobePlayerEnterSunlightPatch, EventArgs.Empty, this);
                }
            }
        }

        // When adding a thermoplast, the environment panel should be made visible
        if (!environmentPanelAutomaticallyOpened && playerHasThermoplast)
        {
            HUD.ShowEnvironmentPanel();
            environmentPanelAutomaticallyOpened = true;
        }

        // Despawn player gametes to prevent accidentally immediately triggering the editor entry again
        DespawnPlayerGametes();

        if (TutorialState.Enabled && !TutorialState.ProcessPanelTutorial.Complete)
        {
            // Ensure the player accepts the glucose; this only really happens when going directly from starting in
            // the editor to the game
            playerCompounds.SetUseful(Compound.Glucose);

            // Give some free glucose to make sure the player doesn't die during the tutorial at a terrible time
            // if they haven't been collecting glucose diligently
            playerCompounds.AddCompound(Compound.Glucose, 1.5f);

            // If the player immediately switched to iron eating, make sure they don't die immediately
            if (playerSpecies.InitialCompounds.TryGetValue(Compound.Iron, out var ironAmount) &&
                ironAmount > MathUtils.EPSILON)
            {
                playerCompounds.SetUseful(Compound.Iron);
                playerCompounds.AddCompound(Compound.Iron, 1.5f);
            }
        }

        if (playerIsMulticellular)
        {
            AchievementEvents.ReportReturnToMulticellularStageFromEditor();
            MulticellularAchievementConditions.CheckEditorBodyPlan((MulticellularSpecies)playerSpecies);
        }
        else
        {
            AchievementEvents.ReportReturnToMicrobeStageFromEditor();
        }

        // This check stops the achievement on easy mode
        if (!CurrentGame.GameWorld.WorldSettings.Difficulty.SwitchSpeciesOnExtinction)
        {
            AchievementEvents.ReportHighestPlayerGeneration(playerSpecies.Generation);
        }

        ResetMulticellularAchievementLife();
        SynchronizeMulticellularColours(WorldSimulation);
    }

    public override void OnSuicide()
    {
        if (HasPlayer)
        {
            ref var health = ref Player.Get<Health>();

            // Kill the player even if invulnerable
            health.Invulnerable = false;

            // This doesn't use the microbe damage calculation as this damage can't be resisted
            // And Kill() would skip the population penalty
            health.CurrentHealth = 0;

            // Force digestion to complete immediately
            if (Player.Has<Engulfable>())
            {
                ref var engulfable = ref Player.Get<Engulfable>();

                if (engulfable.PhagocytosisStep is not (PhagocytosisPhase.None or PhagocytosisPhase.Ejection))
                {
                    GD.Print("Forcing player digestion to progress much faster");

                    // Seems like there's no very good way to force digestion to complete immediately, so instead we
                    // clear everything here to force the digestion to complete immediately
                    engulfable.AdditionalEngulfableCompounds?.Clear();

                    ref var storage = ref Player.Get<CompoundStorage>();
                    storage.Compounds.ClearCompounds();
                }
            }

            // Force player despawn to happen if there is a problem that prevented the player timed-life from being
            // added
            if (!Player.Has<TimedLife>())
            {
                Player.Add(new TimedLife
                {
                    TimeToLiveRemaining = 5,
                });
            }

            ref var timed = ref Player.Get<TimedLife>();

            if (timed.FadeTimeRemainingSet)
            {
                timed.FadeTimeRemaining = Math.Min(Constants.MAX_PLAYER_DYING_TIME, timed.FadeTimeRemaining);
            }
            else
            {
                timed.FadeTimeRemaining = Constants.MAX_PLAYER_DYING_TIME;
                timed.FadeTimeRemainingSet = true;
            }
        }
    }

    /// <summary>
    ///   Refreshes live members from their own current type at the main-thread editor and loading boundaries.
    ///   This must run outside simulation updates and preserves each member's structure and growth state.
    /// </summary>
    internal static void SynchronizeMulticellularColours(IWorldSimulation worldSimulation)
    {
        worldSimulation.EntitySystem.Query(
            new QueryDescription().WithAll<MulticellularSpeciesMember, CellProperties, ColourAnimation, Health>(),
            (Entity entity, ref MulticellularSpeciesMember member, ref CellProperties properties,
                ref ColourAnimation animation, ref Health health) =>
            {
                if (health.Dead || !worldSimulation.IsEntityInWorld(entity))
                    return;

                properties.ApplyBaseColour(ref animation, member.MulticellularCellType.Colour);

                // Repaint even when cached colours match: existing materials can still be out of date.
                if (entity.Has<EntityMaterial>())
                    MicrobeVisualsSystem.ApplyOrganelleColour(ref entity.Get<EntityMaterial>(), properties.Colour);

                if (entity.Has<IntercellularMatrix>())
                {
                    IntercellularMatrixSystem.ApplyConnectionColour(ref entity.Get<IntercellularMatrix>(),
                        properties.Colour);
                }
            });
    }

    protected override void SetupStage()
    {
        EnsureWorldSimulationIsCreated();

        // Initialise the simulation on a basic level first to ensure the base stage setup has all the objects it needs
        WorldSimulation.Init(rootOfDynamicallySpawned, Clouds, this);
        WorldSimulation.MessageReceiver = HUD.HUDMessages;

        patchManager = new PatchManager(WorldSimulation.SpawnSystem, WorldSimulation.MicrobeTerrainSystem,
            WorldSimulation.ProcessSystem, Clouds, WorldSimulation.TimedLifeSystem, worldLight);

        if (IsLoadedFromSave)
        {
            patchManager.ApplySaveState(tempPatchManagerCurrentPatch, tempPatchManagerBrightness);
            tempPatchManagerCurrentPatch = null;
        }

        base.SetupStage();

        // Hook up the simulation to some of the other systems
        WorldSimulation.CameraFollowSystem.Camera = Camera;

        // Restore disable state if someone saved and loaded during the camera animation of gamete merging
        WorldSimulation.CameraFollowSystem.Disabled = gametesMerging;

        HoverInfo.PhysicalWorld = WorldSimulation.PhysicalWorld;
        WorldSimulation.FluidCurrentsSystem.FluidCurrentDisplay = fluidCurrentDisplay;

        // Init the simulation and finish setting up the systems (for example, cloud init happens here)
        WorldSimulation.InitForCurrentGame(CurrentGame!);
        UpdateTerrainDensityModifier();

        tutorialGUI.EventReceiver = TutorialState;
        HUD.SendObjectsToTutorials(TutorialState);
        WorldSimulation.GameteSystem.SetPlayerGameteCallback(OnPlayerGameteMerged);

        ProceduralDataCache.Instance.OnEnterState(MainGameState.MicrobeStage);

        // If this is a new game, place some clouds as a learning tool
        if (!IsLoadedFromSave)
        {
            // Place some phosphates to have something on screen at the start
            Clouds.AddCloud(Compound.Phosphates, 5000.0f, new Vector3(40.0f, 0.0f, 0.5f));
            Clouds.AddCloud(Compound.Phosphates, 20000.0f, new Vector3(45.0f, 0.0f, 0.0f));
            Clouds.AddCloud(Compound.Phosphates, 30000.0f, new Vector3(50.0f, 0.0f, 0.0f));

            // If we are starting with tutorials on, disable extra panels that don't matter right now
            if (TutorialState.Enabled)
            {
                HUD.HideEnvironmentAndCompoundPanels(false);
                waitingForWelcomeTutorialToEnd = true;
            }
        }

        patchManager.CurrentGame = CurrentGame;

        if (IsLoadedFromSave)
        {
            UpdatePatchSettings();
        }

        // Reset any cheat state if there was some active
        CurrentGame!.GameWorld.WorldSettings.Difficulty.ClearGrowthRateLimitOverride();

        HUD.UpdateSpeedMode();
    }

    protected override void OnGameStarted()
    {
        patchManager.CurrentGame = CurrentGame;

        UpdatePatchSettings(!TutorialState.Enabled);

        SpawnPlayer();

        // Can now register this callback with the game set
        TutorialState.GlucoseCollecting.OnOpened += SetupPlayerForGlucoseCollecting;
        TutorialState.DayNightTutorial.OnOpened += HUD.CloseProcessPanel;
    }

    protected override void SpawnPlayer()
    {
        if (HasPlayer)
            return;

        var spawnLocation = Vector3.Zero;

        if (spawnedPlayer)
        {
            // Random location on respawn
            spawnLocation = new Vector3(random.Next(Constants.MIN_SPAWN_DISTANCE, Constants.MAX_SPAWN_DISTANCE), 0,
                random.Next(Constants.MIN_SPAWN_DISTANCE, Constants.MAX_SPAWN_DISTANCE));

            WorldSimulation.ClearPlayerLocationDependentCaches();
        }

        var playerSex = GameteType.All;

        // Set the type selected in the editor
        if (GameWorld.PlayerSpecies is MulticellularSpecies multicellularSpecies)
        {
            playerSex = multicellularSpecies.PlayerGamete;
        }

        var (recorder, _) = SpawnHelpers.SpawnMicrobeWithoutFinalizing(WorldSimulation, this,
            GameWorld.PlayerSpecies,
            spawnLocation, false, (null, 0), playerSex, out var entityRecord);

        recorder.Add(entityRecord, new MicrobeEventCallbacks
        {
            OnReproductionStatus = OnPlayerReproductionStatusChanged,

            OnUnbound = OnPlayerUnbound,
            OnUnbindEnabled = OnPlayerUnbindEnabled,

            OnChemoreceptionInfo = HandlePlayerChemoreception,

            OnIngestedByHostile = OnPlayerEngulfedByHostile,
            OnSuccessfulEngulfment = OnPlayerIngesting,
            OnEngulfmentStorageFull = OnPlayerEngulfmentLimitReached,
            OnEngulfmentStorageNearlyEmpty = OnPlayerEngulfmentNearlyEmpty,
            OnEjectedFromHostileEngulfer = OnPlayerEjectedFromHostileEngulfer,

            OnOrganelleDuplicated = OnPlayerOrganelleDuplicated,

            OnNoticeMessage = OnPlayerNoticeMessage,
        });

        recorder.Add<CameraFollowTarget>(entityRecord);

        // Spawn and grab the player
        SpawnHelpers.FinalizeEntitySpawn(recorder, WorldSimulation);
        WorldSimulation.ProcessDelaySpawnedEntitiesImmediately();

        Player = WorldSimulation.FindFirstEntityWithComponent<PlayerMarker>();

        if (!HasAlivePlayer)
            throw new InvalidOperationException("Player spawn didn't create player entity correctly");

        // We despawn everything here as either the player just spawned for the first time or died and is being spawned
        // at a different location
        WorldSimulation.SpawnSystem.DespawnAll();

        TutorialState.SendEvent(TutorialEventType.MicrobePlayerSpawned, new MicrobeEventArgs(Player), this);

        spawnedPlayer = true;
        playerRespawnTimer = Constants.PLAYER_RESPAWN_TIME;

        ModLoader.ModInterface.TriggerOnPlayerMicrobeSpawned(Player);
    }

    protected override Node3D CreateGraphicsPreloadNode()
    {
        var result = new Node3D();
        rootOfDynamicallySpawned.AddChild(result);

        // Point below the camera should always be visible
        result.Position = new Vector3(Camera.Position.X, -1, Camera.Position.Z);

        return result;
    }

    protected override void UpdateStageLoadingMessage(LoadState loadState, int currentProgress, int totalItems)
    {
        if (GameWorld.PlayerSpecies is MulticellularSpecies)
        {
            LoadingScreen.Instance.LoadingMessage = Localization.Translate("LOADING_MULTICELLULAR_STAGE");
        }
        else
        {
            LoadingScreen.Instance.LoadingMessage = Localization.Translate("LOADING_MICROBE_STAGE");
        }

        SetStageLoadingDescription(loadState, currentProgress, totalItems);
    }

    protected override void OnCanEditStatusChanged(bool canEdit)
    {
        // Ensure the can edit status is still up to date as the change signal is triggered with one frame delay
        // In freebuild checks need to be skipped to not block the normal freebuild editor availability logic
        if (!IsPlayerAlive())
        {
            canEdit = false;
        }
        else if (Player.Get<Engulfable>().PhagocytosisStep != PhagocytosisPhase.None)
        {
            canEdit = false;
        }
        else if (CurrentGame?.FreeBuild != true)
        {
            if (Player.Has<MicrobeColony>() && GameWorld.PlayerSpecies is MicrobeSpecies)
            {
                canEdit = false;
            }

            if (!Player.Get<OrganelleContainer>().AllOrganellesDivided)
                canEdit = false;
        }

        base.OnCanEditStatusChanged(canEdit);

        if (!canEdit)
            return;

        if (!Player.Has<MulticellularSpeciesMember>())
            TutorialState.SendEvent(TutorialEventType.MicrobePlayerReadyToEdit, EventArgs.Empty, this);

        if (CurrentGame == null)
        {
            GD.PrintErr("Current game is null when player is ready to edit");
            return;
        }

        // Trigger an auto-save the first time the editor becomes available
        if (!CurrentGame.IsBoolSet("edited_microbe") && Settings.Instance.AutoSaveEnabled.Value)
        {
            // But not if already triggered, this is important when loading such an auto-save so that an immediate save
            // isn't triggered
            if (!CurrentGame.IsBoolSet("first_editor_autosaved"))
            {
                CurrentGame.SetBool("first_editor_autosaved", true);

                Invoke.Instance.QueueForObject(() =>
                {
                    GD.Print("Auto-saving game for the first time editor is available");
                    AutoSave();
                }, this);
            }
        }
    }

    protected override void OnGameOver()
    {
        base.OnGameOver();

        guidanceLine.Visible = false;
    }

    protected override void PlayerExtinctInPatch()
    {
        base.PlayerExtinctInPatch();

        guidanceLine.Visible = false;
    }

    protected override void OnPlayerDeath(int deathsSinceEditor)
    {
        if (CurrentGame == null)
            throw new InvalidOperationException("Current game is null when player is dead callback triggered");

        if (loadSaveAdviseSuppressed)
            return;

        if (loadSaveAdviceTriggered)
            return;

        // It doesn't make sense to suggest loading an earlier auto save if they are disabled
        if (deathsSinceEditor >= 3 && Settings.Instance.AutoSaveEnabled.Value)
        {
            loadSaveAdviceTriggered = true;
            foundPreviousEditorSave = null;

            // As we might need to read a bunch of files, this is done in a separate thread
            var task = new Task(() =>
            {
                // Find a suitable save to load before we show the advice as we don't want to advise something
                // impossible
                string? found = null;
                foreach (var (saveName, saveInfo) in SaveHelper.CreateListOfAutoSavesForGame(CurrentGame.PlaythroughID,
                             SaveHelper.SaveOrder.FirstModifiedFirst))
                {
                    // Only suitable saves to revert to
                    if (saveInfo.GameState is not (MainGameState.MicrobeEditor or MainGameState.MulticellularEditor))
                        continue;

                    GD.Print($"Found earlier save from this playthrough: {saveName} ({saveInfo.PlaythroughID})");
                    found = saveName;
                    break;
                }

                Invoke.Instance.QueueForObject(() =>
                {
                    foundPreviousEditorSave = found;

                    if (!string.IsNullOrEmpty(foundPreviousEditorSave))
                    {
                        GD.Print("Showing advice about loading a previous save");
                        loadSaveAdviceTriggered = true;

                        HUD.ShowSaveLoadAdvise();
                    }
                    else
                    {
                        GD.Print("No previous save to load to suggest");
                    }
                }, this);
            });

            TaskExecutor.Instance.AddTask(task);
        }
    }

    protected override void AutoSave()
    {
        SaveHelper.AutoSave(this);
    }

    protected override void PerformQuickSave()
    {
        SaveHelper.QuickSave(this);
    }

    protected override void UpdatePatchSettings(bool promptPatchNameChange = true)
    {
        ClearResolvedTolerancesCache();

        var currentPatch = GameWorld.Map.CurrentPatch!;

        // TODO: would be nice to skip this if we are loading a save made in the editor as this gets called twice when
        // going back to the stage
        if (patchManager.ApplyChangedPatchSettingsIfNeeded(currentPatch, this))
        {
            if (promptPatchNameChange)
                HUD.ShowPatchName(CurrentPatchName.ToString());

            if (HasPlayer)
            {
                ref var engulfer = ref Player.Get<Engulfer>();

                engulfer.DeleteEngulfedObjects(WorldSimulation);
            }

            switchedPatchInEditorForCompounds = true;
        }
        else
        {
            switchedPatchInEditorForCompounds = false;
        }

        HUD.UpdateEnvironmentalBars(currentPatch.Biome);

        UpdateBackground();

        UpdatePatchLightLevelSettings();

        fluidCurrentDisplay.ApplyBiome(currentPatch.BiomeTemplate);
    }

    protected override void OnGameContinuedAsSpecies(Species newPlayerSpecies, Patch inPatch)
    {
        base.OnGameContinuedAsSpecies(newPlayerSpecies, inPatch);

        // Update spawners if staying in the same patch as otherwise, they wouldn't be updated and would spawn the
        // obsolete species
        if (inPatch == GameWorld.Map.CurrentPatch)
        {
            patchManager.UpdateSpawners(inPatch, this);
        }
    }

    protected override void OnLightLevelUpdate()
    {
        if (GameWorld.Map.CurrentPatch == null)
            return;

        var currentPatch = GameWorld.Map.CurrentPatch;

        patchManager.UpdatePatchBiome(currentPatch);
        patchManager.UpdateAllPatchLightLevels(currentPatch);

        fluidCurrentDisplay.UpdateLightLevel(currentPatch);

        HUD.UpdateEnvironmentalBars(GameWorld.Map.CurrentPatch.Biome);

        // Updates the background lighting and does various post-effects
        if (templateMaxLightLevel > 0.0f && maxLightLevel > 0.0f)
        {
            // This might need to be refactored for efficiency, but it works for now
            var lightLevel =
                currentPatch.Biome.GetCompound(Compound.Sunlight, CompoundAmountType.Current).Ambient;

            float lightModifier = lightLevel / maxLightLevel;

            // Normalise by maximum light level in the patch
            Camera.LightLevel = lightModifier;

            microbeWorldEnvironment.UpdateAmbientReflection(
                currentPatch.BiomeTemplate.EnvironmentColour * lightModifier);
        }
        else
        {
            // Don't change lighting for patches without day/night effects
            Camera.LightLevel = 1.0f;

            microbeWorldEnvironment.UpdateAmbientReflection(currentPatch.BiomeTemplate.EnvironmentColour);
        }
    }

    protected override void SaveGame(string name)
    {
        SaveHelper.Save(name, this);
    }

    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        base.Dispose(disposing);
    }

    [Command("edit", true, "Move immediately to the editor in supported stages")]
    private static bool MoveStageToEditorCommand(CommandContext context)
    {
        var targetWeak = currentActiveStageForEditor;

        if (targetWeak != null && targetWeak.TryGetTarget(out var stage) && !stage.IsDisposed)
        {
            if (stage.MovingToEditor)
            {
                context.PrintErr("Already marked as moving to the editor");
                return false;
            }

            stage.MoveToEditor();
            return true;
        }

        context.PrintErr("No active stage that can move to the editor");
        return false;
    }

    [Command("clearclouds", true, "Clears all compound clouds in the microbe stage.")]
    private static bool ClearCloudsCommand(CommandContext context)
    {
        if (SceneManager.Instance.GetTree().CurrentScene is not MicrobeStage stage)
        {
            context.PrintErr("No active microbe stage");
            return false;
        }

        stage.Clouds.EmptyAllClouds();
        return true;
    }

    private static float CalculateMulticellularTerrainCollisionRadius(MulticellularSpecies multicellularSpecies)
    {
        // Very similar code to the multicellular photo-taking code
        var cells = multicellularSpecies.ModifiableGameplayCells;
        var cellCount = cells.Count;

        if (cellCount < 1)
            return Spawner.DEFAULT_SPAWN_RADIUS;

        float radius = 0;

        for (int i = 0; i < cellCount; ++i)
        {
            var cell = cells[i];
            var membraneData = MembraneComputationHelpers.GetOrComputeMembraneShape(
                cell.ModifiableCellType.ModifiableOrganelles.Organelles, cell.MembraneType);

            var cellPosition = Hex.AxialToCartesian(cell.Position) *
                Constants.MULTICELLULAR_CELL_DISTANCE_MULTIPLIER;
            var cellOuterRadius = cellPosition.Length() + membraneData.Radius;

            if (cellOuterRadius > radius)
                radius = cellOuterRadius;
        }

        return radius;
    }

    private bool UpdateZoomLevels(bool isMulticellular)
    {
        if (!HasPlayer)
        {
            GD.PrintErr("Update zoom called without player existing");
            return false;
        }

        if (isMulticellular)
        {
            var species = Player.Get<MulticellularSpeciesMember>().Species;

            // Static size from designed body plan
            float maxDistance = 0.0f;
            foreach (var cell in species.ModifiableGameplayCells)
            {
                float distance = Hex.AxialToCartesian(cell.Position).LengthSquared();

                if (distance > maxDistance)
                {
                    maxDistance = distance;
                }
            }

            maxDistance = MathF.Sqrt(maxDistance);
            int currentCellCount = 1;

            // The above is not always super accurate, so actually we want to calculate also the dynamic size here
            if (Player.Has<MicrobeColony>())
            {
                try
                {
                    ref var colony = ref Player.Get<MicrobeColony>();

                    float gameplayDistance = 0;

                    currentCellCount = colony.ColonyMembers.Length;

                    foreach (var member in colony.ColonyMembers)
                    {
                        // Skip the colony leader by it not having this property
                        if (!member.Has<AttachedToEntity>())
                            continue;

                        float currentDistance = member.Get<AttachedToEntity>().RelativePosition.Length();

                        ref var cellStats = ref member.Get<CellProperties>();
                        if (!cellStats.IsMembraneReady())
                        {
                            // Otherwise sometimes size would be incorrect, so we wait until membrane is ready before
                            // calculating
                            GD.Print("Player size skipping non-ready membrane");
                            return false;
                        }

                        var membraneSize = cellStats.CreatedMembrane?.EncompassingCircleRadius ?? 0;

                        float outerDistance = currentDistance + membraneSize;

                        if (outerDistance > gameplayDistance)
                            gameplayDistance = outerDistance;
                    }

                    if (gameplayDistance > maxDistance)
                        maxDistance = gameplayDistance;
                }
                catch (Exception e)
                {
                    GD.PrintErr("Failed to calculate extra view distance from current colony: ", e);
                }
            }

            // Extra padding, just in case
            maxDistance += 20.0f;

            // Each cell gives more padding distance to make this max zoom out effect more visible and lets the
            // player actually see stuff outside their colony.
            // Note: this could use the static cell count to make the view distance less variable. Right now this only
            // allows the biggest zoom outs when controlling actually a big colony.
            // maxDistance += species.ModifiableGameplayCells.Count * Constants.MULTICELLULAR_EXTRA_VIEW_PER_CELL;
            maxDistance += currentCellCount * Constants.MULTICELLULAR_EXTRA_VIEW_PER_CELL;

            // Give a little extra increase for colonies with many cells as a one-time increase
            if (currentCellCount >= 10)
                maxDistance *= Constants.MULTICELLULAR_CAMERA_MAX_VISION_RANGE_MULTIPLIER;

            Camera.MinCameraHeight = Constants.MULTICELLULAR_CAMERA_MIN_HEIGHT;
            Camera.MaxCameraHeight = float.Clamp(MathUtils.CameraDistanceFromRadiusOfObject(maxDistance, Camera.Fov),
                Constants.MICROBE_CAMERA_MAX_HEIGHT, Constants.MULTICELLULAR_CAMERA_MAX_HEIGHT);
        }
        else
        {
            Camera.MinCameraHeight = Constants.MICROBE_CAMERA_MIN_HEIGHT;
            Camera.MaxCameraHeight = Constants.MICROBE_CAMERA_MAX_HEIGHT;
        }

        // Immediately clamp camera height as it looks better than waiting for the player to try to zoom before
        // forcing the height change.
        if (Camera.CameraHeight > Camera.MaxCameraHeight)
        {
            // Now it combines with the respawn animation with this if-check
            if (HasAlivePlayer)
            {
                Camera.CameraHeight = Camera.MaxCameraHeight;
            }
        }

        return true;
    }

    private void UpdateBackground()
    {
        Camera.SetBackground(SimulationParameters.Instance.GetBackground(GameWorld.Map.CurrentPatch!.Background));
    }

    private void UpdatePatchLightLevelSettings()
    {
        if (GameWorld.Map.CurrentPatch == null)
            throw new InvalidOperationException("Unknown current patch");

        // This wasn't updated to check if the patch has day / night cycle as it might be plausible in the future
        // that other compounds than sunlight are varying so in those cases stage visuals should probably not update
        maxLightLevel = GameWorld.Map.CurrentPatch.Biome.GetCompound(Compound.Sunlight, CompoundAmountType.Biome)
            .Ambient;
        templateMaxLightLevel = GameWorld.Map.CurrentPatch.BiomeTemplate.Conditions
            .GetCompound(Compound.Sunlight, CompoundAmountType.Biome).Ambient;
    }

    private void OnFinishLoading()
    {
        SynchronizeMulticellularColours(WorldSimulation);

        // TODO: re-read the player entity from the simulation as it is not currently saved (there should be a TODO
        // in somewhere like the entity reference converter about making this possible)
        Player = WorldSimulation.FindFirstEntityWithComponent<PlayerMarker>();

        // Maybe unnecessary, but we want to make really sure that the terrain density is set correctly
        UpdateTerrainDensityModifier();

        if (!HasPlayer)
        {
            GD.Print("Loaded game doesn't have a currently alive player");
        }
    }

    private void UpdateTerrainDensityModifier()
    {
        var densityModifier = GameWorld.PlayerSpecies is MulticellularSpecies ? 0.5f : 1.0f;
        WorldSimulation.MicrobeTerrainSystem.SetDensityModifier(densityModifier);
    }

    /// <summary>
    ///   Handles showing a movement mode selection prompt when using the keyboard as that seems to be a pretty
    ///   common complaint of many new Thrive players that they can't find the movement mode and change it
    /// </summary>
    /// <param name="delta">Process delta time</param>
    private void HandleMovementModePrompt(double delta)
    {
        if (KeyPromptHelper.InputMethod != ActiveInputMethod.Keyboard)
            return;

        var previous = movementModeShowTimer;
        movementModeShowTimer += delta;

        // Trigger movement mode selection prompt just once
        if (previous < Constants.MOVEMENT_MODE_SELECTION_DELAY &&
            movementModeShowTimer >= Constants.MOVEMENT_MODE_SELECTION_DELAY)
        {
            // But only if it hasn't been permanently dismissed
            if (!Settings.Instance.IsNoticePermanentlyDismissed(DismissibleNotice.MicrobeMovementMode))
            {
                GD.Print("Showing movement mode selection prompt");
                movementModeSelectionPopup.ShowSelection();
            }
            else
            {
                GD.Print("Movement mode selection notice permanently dismissed");
            }
        }
    }

    /// <summary>
    ///   Helper function for transition to multicellular. For normal gameplay this would be not optimal as this
    ///   uses the slow world entity fetching.
    /// </summary>
    /// <returns>All microbes of Player's species</returns>
    private List<Entity> GetAllPlayerSpeciesMicrobes()
    {
        if (Player == Entity.Null)
            throw new InvalidOperationException("Could not get player species microbes: no Player object");

        var species = Player.Get<SpeciesMember>().ID;
        var result = new List<Entity>();

        WorldSimulation.EntitySystem.Query(new QueryDescription().WithAll<SpeciesMember>(),
            (Entity entity, ref SpeciesMember member) =>
            {
                if (member.ID == species)
                    result.Add(entity);
            });

        return result;
    }

    private void HandlePlayerSignals(float delta)
    {
        ref var signal = ref Player.Get<CommandSignaler>();
        compatibleMateSpawnedLast += delta;
        matePositionLastUpdated += delta;

        if (signal.Command == MicrobeSignalCommand.None)
        {
            playerCurrentSignal = MicrobeSignalCommand.None;
            playerCurrentSignalActiveSeconds = 0;
            matePositionFound = false;
            mateGuidanceLine.Visible = false;
            return;
        }

        bool changed = playerCurrentSignal != signal.Command;
        if (changed)
        {
            playerCurrentSignal = signal.Command;
            playerCurrentSignalActiveSeconds = 0;

            if (playerCurrentSignal == MicrobeSignalCommand.CallMate)
            {
                matePositionLineActiveSeconds = 0;
                matePositionLastUpdated = 1000;
            }
        }
        else
        {
            playerCurrentSignalActiveSeconds += delta;
        }

        if (playerCurrentSignal == MicrobeSignalCommand.CallMate)
        {
            matePositionLineActiveSeconds += delta;

            // The query is deliberately throttled as it scans the entity world
            if (matePositionLastUpdated >= 1.0f / 3.0f)
            {
                matePositionLastUpdated = 0;
                matePositionFound = TryFindPlayerCompatibleMate(out matePosition);
            }

            mateGuidanceLine.Visible = GameWorld.WorldSettings.Difficulty.ShowMatePosition &&
                matePositionFound && matePositionLineActiveSeconds < 60;

            if (!matePositionFound && GameWorld.WorldSettings.Difficulty.SpawnCompatibleMateOnCall)
            {
                if (compatibleMateSpawnedLast > Constants.MICROBE_MATE_FORCE_SPAWN_INTERVAL)
                {
                    GD.Print("Spawning compatible mate for the player as they called for one");
                    compatibleMateSpawnedLast = 0;
                    mateSpawnErrorTimer = Constants.MATE_FORCE_SPAWN_ERROR_REPORT_INTERVAL * 0.5f;
                    SpawnCompatibleMate();
                }
                else
                {
                    mateSpawnErrorTimer += delta;

                    // Show a message now and then about the spawn mate command not working
                    if (mateSpawnErrorTimer >= Constants.MATE_FORCE_SPAWN_ERROR_REPORT_INTERVAL)
                    {
                        mateSpawnErrorTimer = 0;
                        HUD.HUDMessages.ShowMessage(Localization.Translate("COOLDOWN_NOT_ELAPSED_FOR_MATE_SPAWN")
                                .FormatSafe(Math.Ceiling(Constants.MICROBE_MATE_FORCE_SPAWN_INTERVAL -
                                    compatibleMateSpawnedLast)),
                            DisplayDuration.Long);
                    }
                }
            }
        }
        else
        {
            mateGuidanceLine.Visible = false;

            if (playerCurrentSignal == MicrobeSignalCommand.ShootGamete &&
                playerCurrentSignalActiveSeconds >= Constants.SIGNAL_GAMETE_TURN_OFF_AFTER)
            {
                // Reset gamete shoot command as it is more of a "one-off" command, so it helps if the player needs to
                // retrigger it again for playability
                signal.Command = MicrobeSignalCommand.None;
                playerCurrentSignal = MicrobeSignalCommand.None;
            }
        }

        if (mateGuidanceLine.Visible)
        {
            var start = Camera.GlobalPosition;
            start.Y = 0;

            if (HasAlivePlayer)
            {
                start = Player.Get<WorldPosition>().Position;
            }

            mateGuidanceLine.LineStart = start;
            mateGuidanceLine.SetLineEnd(matePosition);
        }
    }

    private bool TryFindPlayerCompatibleMate(out Vector3 position)
    {
        position = Vector3.Zero;
        if (!HasAlivePlayer || !Player.Has<MicrobeSex>())
            return false;

        var playerSpecies = Player.Get<SpeciesMember>().Species;

        if (playerSpecies is not MulticellularSpecies multicellularSpecies)
            return false;

        var playerSex = Player.Get<MicrobeSex>().Sex;
        var playerPosition = Player.Get<WorldPosition>().Position;
        var nearestDistanceSquared = Constants.GAMETE_MATE_CALL_MAX_DISTANCE_SQUARED;
        var foundPosition = Vector3.Zero;
        var found = false;

        WorldSimulation.EntitySystem.Query(
            new QueryDescription().WithAll<SpeciesMember, WorldPosition, Health, MicrobeSex, MulticellularGrowth>(),
            (Entity entity, ref SpeciesMember species, ref WorldPosition candidatePosition, ref Health health,
                ref MicrobeSex sex, ref MulticellularGrowth growth) =>
            {
                if (entity == Player || health.Dead || species.Species != playerSpecies ||
                    !growth.IsFullyGrownMulticellular ||
                    !GameteHelpers.IsCompatibleAfterSpeciesUpdate(playerSex, sex.Sex, multicellularSpecies))
                {
                    return;
                }

                var distanceSquared = playerPosition.DistanceSquaredTo(candidatePosition.Position);
                if (distanceSquared < nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    foundPosition = candidatePosition.Position;
                    found = true;
                }
            });

        position = foundPosition;
        return found;
    }

    private void SpawnCompatibleMate()
    {
        if (GameWorld.PlayerSpecies is not MulticellularSpecies species || !HasAlivePlayer ||
            !Player.Has<WorldPosition>())
        {
            GD.PrintErr("Can't spawn mate for player as either no player or player is not multicellular");
            return;
        }

        var playerPosition = Player.Get<WorldPosition>().Position;
        var spawnDistance = Constants.MICROBE_SPAWN_RADIUS * 0.9f;
        Vector3 spawnPosition = default;
        var radius = GetSpeciesTerrainCollisionRadius(species);
        bool foundSpawnPosition = false;

        for (int i = 0; i < 100; ++i)
        {
            var angle = random.NextFloat() * MathF.Tau;

            // Add some randomness to the spawn distance and position before checking, but don't go over the limit as
            // then it might get despawned
            spawnPosition = playerPosition + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) *
                (int)(spawnDistance + random.NextFloat() * 0.1f * Constants.MICROBE_SPAWN_RADIUS);
            if (!WorldSimulation.MicrobeTerrainSystem.IsPositionBlocked(spawnPosition, radius))
            {
                foundSpawnPosition = true;
                break;
            }
        }

        if (!foundSpawnPosition)
        {
            GD.PrintErr("Couldn't find a suitable position to spawn a compatible mate without terrain overlap");

            // Spawn one anyway so that the player is not stuck
            radius = 5;
            spawnDistance = Constants.MICROBE_SPAWN_RADIUS;

            for (int i = 0; i < 100; ++i)
            {
                var angle = random.NextFloat() * MathF.Tau;

                // Add some randomness to the spawn distance and position before checking
                spawnPosition = playerPosition + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * spawnDistance;
                if (!WorldSimulation.MicrobeTerrainSystem.IsPositionBlocked(spawnPosition, radius))
                {
                    GD.Print("Found position with lower radius");
                    break;
                }
            }

            GD.Print("Using fallback position (that might be blocked by terrain): ", spawnPosition);
            HUD.HUDMessages.ShowMessage(Localization.Translate("NO_UNBLOCKED_POSITION_FOUND_FOR_MATE_SPAWNED_ANYWAY"),
                DisplayDuration.Long);
        }

        // Pick compatible sex for the spawned microbe
        var playerSex = Player.Get<MicrobeSex>().Sex;

        GameteType sex;
        if (species.ReproductionMethod == MulticellularReproductionMethod.SexualAnisogamy)
        {
            sex = playerSex == GameteType.A ? GameteType.B : GameteType.A;
        }
        else
        {
            sex = GameteType.All;
        }

        if (!GameteHelpers.IsCompatibleAfterSpeciesUpdate(sex, playerSex, species))
        {
            GD.PrintErr("Failed to pick compatible sex for player");

            // Try to fix it
            if (playerSex == GameteType.All)
            {
                sex = GameteType.B;
            }
            else if (sex == GameteType.All)
            {
                sex = GameteType.B;
            }

            if (GameteHelpers.IsCompatibleAfterSpeciesUpdate(sex, playerSex, species))
            {
                GD.Print("Was able to fix it with a safety fallback");
            }
        }

        var (recorder, weight) = SpawnHelpers.SpawnMicrobeWithoutFinalizing(WorldSimulation, this, species,
            spawnPosition, true, (null, 0), sex, out var entity, MulticellularSpawnState.FullColony);

        // Use a higher despawn radius to prevent the spawned microbe from despawning immediately
        WorldSimulation.SpawnSystem.NotifyExternalEntitySpawned(entity, recorder,
            Constants.MICROBE_DESPAWN_RADIUS_SQUARED * 1.25f, weight);

        SpawnHelpers.FinalizeEntitySpawn(recorder, WorldSimulation);
        HUD.HUDMessages.ShowMessage(Localization.Translate("MATE_SPAWNED_DUE_TO_CALLING_FOR_ONE"),
            DisplayDuration.Long);
    }

    private void OnSpawnEnemyCheatUsed(object? sender, EventArgs e)
    {
        if (!HasPlayer)
            return;

        var species = GameWorld.Map.CurrentPatch!.SpeciesInPatch.Keys.Where(s => !s.PlayerSpecies).ToList();

        // No enemy species to spawn in this patch
        if (species.Count == 0)
        {
            ToolTipManager.Instance.ShowPopup(Localization.Translate("SPAWN_ENEMY_CHEAT_FAIL"), 2.0f);
            GD.PrintErr("Can't use spawn enemy cheat because this patch does not contain any enemy species");
            return;
        }

        var randomSpecies = species.Random(random);

        var playerPosition = Player.Get<WorldPosition>().Position;

        var sex = GameteType.All;

        if (randomSpecies is MulticellularSpecies multicellularSpecies)
        {
            sex = multicellularSpecies.PickSpawnGameteType(random);
        }

        var (recorder, weight) = SpawnHelpers.SpawnMicrobeWithoutFinalizing(WorldSimulation, this,
            randomSpecies, playerPosition + Vector3.Forward * 20, true, (null, 0), sex, out var entity);

        // Make the cell despawn like normal
        WorldSimulation.SpawnSystem.NotifyExternalEntitySpawned(entity, recorder,
            Constants.MICROBE_DESPAWN_RADIUS_SQUARED, weight);

        SpawnHelpers.FinalizeEntitySpawn(recorder, WorldSimulation);
    }

    private void OnDuplicatePlayerCheatUsed(object? sender, EventArgs e)
    {
        if (!HasAlivePlayer)
        {
            GD.PrintErr("Can't use duplicate player cheat as player is dead");
            return;
        }

        // If this were allowed to happen during editor entry there would probably be some bugs
        if (MovingToEditor)
            return;

        ref var cellProperties = ref Player.Get<CellProperties>();
        ref var organelles = ref Player.Get<OrganelleContainer>();
        var playerSpecies = Player.Get<SpeciesMember>().Species;

        cellProperties.Divide(ref organelles, Player, playerSpecies, WorldSimulation, this,
            WorldSimulation.SpawnSystem, null, MulticellularSpawnState.ChanceForFullColony);
    }

    private void OnDespawnAllEntitiesCheatUsed(object? sender, EventArgs args)
    {
        WorldSimulation.SpawnSystem.DespawnAll();
    }

    private void OnNotifyForceSlowDown(object? sender, EventArgs args)
    {
        HUD.UpdateSpeedMode();
    }

    /// <summary>
    ///   This is now handled by this class instead of adding extra functionality to the microbe simulation for only
    ///   thing that is needed for the player.
    /// </summary>
    private void OnPlayerDied(Entity player)
    {
        ResetMulticellularAchievementLife();
        HandlePlayerDeath();

        if (gametesMerging)
        {
            GD.Print("Player died during gamete merging");
            OnStopGameteMerge();
        }

        bool engulfed = PlayerIsEngulfed(player);

        // Engulfing death has a different tutorial
        if (!engulfed)
            TutorialState.SendEvent(TutorialEventType.MicrobePlayerDied, EventArgs.Empty, this);

        // Don't clear the player object here as we want to wait until the player entity is deleted before creating
        // a new one to avoid having two player entities existing at the same time

        if (GameWorld.Map.CurrentPatch == null)
        {
            GD.PrintErr("Current patch is unknown for some reason, can't update player spawn rate");
            return;
        }

        // Update player spawn rate to make sure that if their own species is competing against the player, their spawn
        // rate is reduced and thus makes the last live(s) easier
        patchManager.UpdateSpawners(GameWorld.Map.CurrentPatch, this);
    }

    private bool PlayerIsEngulfed(Entity player)
    {
        if (player.IsAliveAndHas<Engulfable>())
        {
            return player.Get<Engulfable>().PhagocytosisStep != PhagocytosisPhase.None;
        }

        return false;
    }

    /// <summary>
    ///   Makes the freebuild editor immediately available (called each update as long as the player is alive)
    /// </summary>
    private void MakeEditorForFreebuildAvailable()
    {
        if (PlayerIsEngulfed(Player))
            return;

        if (!CurrentGame!.FreeBuild)
            return;

        OnCanEditStatusChanged(true);
    }

    // These need to use Invoke as during gameplay code these can be called in a multithreaded way
    [ArchiveAllowedMethod]
    private void OnPlayerReproductionStatusChanged(Entity player, bool ready)
    {
        Invoke.Instance.QueueForObject(() => OnCanEditStatusChanged(ready &&
            (!player.IsAliveAndHas<MicrobeColony>() || GameWorld.PlayerSpecies is not MicrobeSpecies)), this);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerUnbindEnabled(Entity player)
    {
        Invoke.Instance.QueueForObject(
            () => TutorialState.SendEvent(TutorialEventType.MicrobePlayerUnbindEnabled, EventArgs.Empty, this), this);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerUnbound(Entity player)
    {
        Invoke.Instance.QueueForObject(
            () => TutorialState.SendEvent(TutorialEventType.MicrobePlayerUnbound, EventArgs.Empty, this), this);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerIngesting(Entity player, Entity ingested)
    {
        Invoke.Instance.QueueForObject(
            () => TutorialState.SendEvent(TutorialEventType.MicrobePlayerEngulfing, EventArgs.Empty, this), this);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerEngulfedByHostile(Entity player, Entity hostile)
    {
        Invoke.Instance.QueueForObject(() =>
        {
            try
            {
                if (!player.IsAliveAndNotNull())
                {
                    GD.PrintErr("Got player engulfed callback but player entity is dead");
                    OnCanEditStatusChanged(false);
                    return;
                }

                ref var hostileCell = ref hostile.Get<OrganelleContainer>();

                ref var engulfable = ref player.Get<Engulfable>();

                if (hostileCell.CanDigestObject(ref engulfable) == DigestCheckResult.Ok)
                {
                    TutorialState.SendEvent(TutorialEventType.MicrobePlayerIsEngulfed, EventArgs.Empty, this);

                    OnCanEditStatusChanged(false);
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("Couldn't process player engulfed by hostile event: " + e);
            }
        }, this);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerEjectedFromHostileEngulfer(Entity player)
    {
        // Re-check the reproduction status with the normal reproduction status check
        OnPlayerReproductionStatusChanged(player, player.Get<OrganelleContainer>().AllOrganellesDivided);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerEngulfmentLimitReached(Entity player)
    {
        Invoke.Instance.QueueForObject(
            () => TutorialState.SendEvent(TutorialEventType.MicrobePlayerEngulfmentFull, EventArgs.Empty, this), this);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerEngulfmentNearlyEmpty(Entity player)
    {
        Invoke.Instance.QueueForObject(
            () => TutorialState.SendEvent(TutorialEventType.MicrobePlayerEngulfmentNotFull, EventArgs.Empty, this),
            this);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerOrganelleDuplicated(Entity player, PlacedOrganelle organelle)
    {
        if (organelle.Definition.InternalName == cytoplasm.InternalName)
            return;

        Invoke.Instance.QueueForObject(() =>
                TutorialState.SendEvent(TutorialEventType.MicrobeNonCytoplasmOrganelleDivided, EventArgs.Empty, this),
            this);
    }

    [ArchiveAllowedMethod]
    private void OnPlayerNoticeMessage(Entity player, IHUDMessage message)
    {
        Invoke.Instance.QueueForObject(() => HUD.HUDMessages.ShowMessage(message), this);
    }

    /// <summary>
    ///   Updates the chemoreception lines. Not called in a multithreaded way
    /// </summary>
    [ArchiveAllowedMethod]
    private void HandlePlayerChemoreception(Entity microbe,
        List<(Compound Compound, Color Colour, Vector3 Target)>? activeCompoundDetections,
        List<(Species Species, Entity Entity, Color Colour, Vector3 Target)>? activeSpeciesDetections)
    {
        if (microbe != Player)
            GD.PrintErr("Chemoreception data reported for non-player cell");

        var position = microbe.Get<WorldPosition>().Position;

        // This must be run on the main thread. For now this should be fine to allocate a bit of memory capturing
        // the parameters here.
        Invoke.Instance.QueueForObject(
            () => UpdateChemoreceptionLines(activeCompoundDetections, activeSpeciesDetections, position), this);
    }

    private void UpdateChemoreceptionLines(
        List<(Compound Compound, Color Colour, Vector3 Target)>? activeCompoundDetections,
        List<(Species Species, Entity Entity, Color Colour, Vector3 Target)>? activeSpeciesDetections, Vector3 position)
    {
        int currentLineIndex = 0;

        if (activeCompoundDetections != null)
        {
            foreach (var detectedCompound in activeCompoundDetections)
            {
                UpdateOrCreateGuidanceLine(currentLineIndex++,
                    Entity.Null, detectedCompound.Colour, position, detectedCompound.Target, true);
            }
        }

        if (activeSpeciesDetections != null)
        {
            foreach (var detectedSpecies in activeSpeciesDetections)
            {
                UpdateOrCreateGuidanceLine(currentLineIndex++,
                    detectedSpecies.Entity, detectedSpecies.Colour, position, detectedSpecies.Target, true);
            }
        }

        // Remove excess lines
        while (currentLineIndex < chemoreceptionLines.Count)
        {
            var line = chemoreceptionLines[^1].Line;
            chemoreceptionLines.RemoveAt(chemoreceptionLines.Count - 1);

            RemoveChild(line);
            line.QueueFree();
        }
    }

    private void UpdateLinePlayerPosition()
    {
        if (!HasPlayer || Player.Get<Health>().Dead)
        {
            foreach (var chemoreception in chemoreceptionLines)
                chemoreception.Line.Visible = false;

            return;
        }

        var position = Player.Get<WorldPosition>().Position;

        foreach (var chemoreception in chemoreceptionLines)
        {
            if (!chemoreception.Line.Visible)
                continue;

            chemoreception.Line.LineStart = position;

            // The target needs to be updated for entities with a position.
            if (chemoreception.TargetEntity.IsAliveAndHas<WorldPosition>())
            {
                chemoreception.Line.SetLineEnd(chemoreception.TargetEntity.Get<WorldPosition>().Position);
            }
        }
    }

    private void UpdateOrCreateGuidanceLine(int index,
        Entity potentialTargetEntity, Color colour, Vector3 lineStart, Vector3 lineEnd, bool visible)
    {
        if (index >= chemoreceptionLines.Count)
        {
            // The lines are created here and added as children of the stage because if they were in the microbe,
            // then rotation and movement of it would cause implementation difficulties
            var line = guidanceLineScene.Instantiate<GuidanceLine>();

            AddChild(line);
            chemoreceptionLines.Add((line, potentialTargetEntity));
            chemoreceptionLines[index].Line.SetLineEnd(lineEnd, false);
        }
        else
        {
            chemoreceptionLines[index] = (chemoreceptionLines[index].Line, potentialTargetEntity);
            chemoreceptionLines[index].Line.SetLineEnd(lineEnd);
        }

        chemoreceptionLines[index].Line.Colour = colour;
        chemoreceptionLines[index].Line.LineStart = lineStart;
        chemoreceptionLines[index].Line.Visible = visible;
    }

    private bool IsPlayerAlive()
    {
        try
        {
            return HasPlayer && !Player.Get<Health>().Dead;
        }
        catch (Exception e)
        {
            GD.PrintErr("Couldn't read player health: " + e);
            return false;
        }
    }

    private void OnPlayerGameteMerged(Entity playerGamete, Entity otherGamete, Vector3 location)
    {
        if (gametesMerging)
        {
            // Player gametes are already being merged
            GD.Print("Player gametes are already being merged, ignoring a new callback");
            WorldSimulation.DestroyEntity(playerGamete);
            WorldSimulation.DestroyEntity(otherGamete);
            return;
        }

        if (!playerGamete.Has<GameteCell>() || !otherGamete.Has<GameteCell>())
        {
            GD.PrintErr("Gametes merge callback called on things that aren't gametes");
            return;
        }

        // Player gamete merged so change camera to be there and then automatically enter the editor
        gametesMerging = true;
        gameteMergeLocation = location;
        mergingGamete1 = playerGamete;
        mergingGamete2 = otherGamete;
        gameteMergingTimer = 0;
        oldCameraZoomBeforeMerge = Camera.CameraHeight;
        oldCameraPosBeforeMerge = Camera.Position;

        // As we can't easily load or save these entities, we will just destroy them on save if someone saves during
        // this animation.
        WorldSimulation.ReportEntityDyingSoon(mergingGamete1);
        WorldSimulation.ReportEntityDyingSoon(mergingGamete2);

        // Take control of the camera until the editor is exited
        WorldSimulation.CameraFollowSystem.Disabled = true;

        // Stop the movement of the two gamete physics bodies so that they do not move during the merge animation
        try
        {
            ref var playerPhysics = ref playerGamete.Get<Physics>();
            if (playerPhysics.IsBodyEffectivelyEnabled())
                WorldSimulation.PhysicalWorld.SetOnlyBodyVelocity(playerPhysics.Body!, Vector3.Zero);

            ref var otherPhysics = ref otherGamete.Get<Physics>();
            if (otherPhysics.IsBodyEffectivelyEnabled())
                WorldSimulation.PhysicalWorld.SetOnlyBodyVelocity(otherPhysics.Body!, Vector3.Zero);
        }
        catch (Exception e)
        {
            GD.PrintErr("Failed to stop gamete movement on animation start to enter the editor: ", e);
        }
    }

    private void OnStopGameteMerge()
    {
        if (gametesMerging)
        {
            gametesMerging = false;
            WorldSimulation.CameraFollowSystem.Disabled = false;
        }
    }

    private void UpdateGameteMergeAnimation(double delta)
    {
        gameteMergingTimer += (float)delta;
        float animationProgress = Math.Clamp(gameteMergingTimer / Constants.GAMETE_FUSION_ANIMATION_DURATION, 0, 1);

        Camera.UpdateCameraPosition(delta, oldCameraPosBeforeMerge.Lerp(gameteMergeLocation, animationProgress));

        // Zoom in the camera during the animation
        Camera.CameraHeight = float.Lerp(oldCameraZoomBeforeMerge, Camera.MinCameraHeight + 5, animationProgress);

        if (animationProgress >= 1.0f)
        {
            if (!MovingToEditor)
            {
                GD.Print("Gamete animation done, starting move to editor");
                MovingToEditor = true;
                OnStartMoveToEditor();
                HUD.EnsureGameIsUnpausedForEditor();
                TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeOut, 0.3f, MoveToEditor, false);
            }
        }
    }

    private void DespawnPlayerGametes()
    {
        OnStopGameteMerge();

        WorldSimulation.EntitySystem.Query<GameteCell>(new QueryDescription().WithAll<GameteCell>(),
            (entity, ref gamete) =>
            {
                if (gamete.IsPlayer)
                {
                    WorldSimulation.DestroyEntity(entity);
                }
            });
    }

    private void ClearResolvedTolerancesCache()
    {
        lock (resolvedTolerancesCache)
        {
            resolvedTolerancesCache.Clear();
        }

        lock (resolvedMulticellularTolerances)
        {
            resolvedMulticellularTolerances.Clear();
        }

        lock (resolvedSpeciesRadii)
        {
            resolvedSpeciesRadii.Clear();
        }
    }

    private void SetupPlayerForGlucoseCollecting()
    {
        // Reduce player glucose amount to have enough storage space to collect stuff
        if (!HasAlivePlayer)
        {
            GD.PrintErr("Cannot adjust player glucose as no alive player exists");
            return;
        }

        var compounds = Player.Get<CompoundStorage>().Compounds;

        var glucoseMax = compounds.GetCapacityForCompound(Compound.Glucose);

        var excess = compounds.GetCompoundAmount(Compound.Glucose) -
            (glucoseMax - Constants.TUTORIAL_GLUCOSE_MAKE_EMPTY_SPACE_AT_LEAST);

        if (excess > 0)
            compounds.TakeCompound(Compound.Glucose, excess);
    }

    private void SendProductionTypesToAchievements(ref BioProcesses processor)
    {
        float photosynthesisProduction = 0;
        float radiationProduction = 0;
        float glucoseUsage = 0;

        foreach (var process in processor.ProcessStatistics!.Processes)
        {
            var statistics = process.Value;
            if (!statistics.Enabled || statistics.CurrentSpeed <= 0.001f)
                continue;

            bool sunlight = false;
            bool radiation = false;

            foreach (var input in statistics.Inputs)
            {
                if (input.Key == Compound.Glucose)
                    glucoseUsage += input.Value;

                if (input.Key == Compound.Radiation && input.Value > 0)
                    radiation = true;
            }

            foreach (var input in statistics.EnvironmentalInputs)
            {
                if (input.Key == Compound.Sunlight && input.Value > 0)
                    sunlight = true;
            }

            if (sunlight)
            {
                foreach (var output in statistics.Outputs)
                {
                    if (output.Key == Compound.Glucose)
                        photosynthesisProduction += output.Value;
                }
            }

            if (radiation)
            {
                foreach (var output in statistics.Outputs)
                {
                    if (output.Key == Compound.ATP)
                        radiationProduction += output.Value;
                }
            }
        }

        ref var storage = ref Player.Get<CompoundStorage>();

        // Only report a food source when the player is not totally struggling for ATP
        if (storage.Compounds.GetCompoundAmount(Compound.ATP) > 2)
        {
            if (radiationProduction > 1)
            {
                AchievementEvents.ReportPlayerUsesRadiation();
            }

            // Photosynthesis is pretty low for even plants
            if (photosynthesisProduction > 0.15 && storage.Compounds.GetCompoundAmount(Compound.Glucose) >
                0.5f * storage.Compounds.GetCapacityForCompound(Compound.Glucose))
            {
                AchievementEvents.ReportPlayerPhotosynthesisGlucoseBalance(photosynthesisProduction -
                    glucoseUsage);
            }
        }
    }

    private void UpdateMulticellularAchievements(int colonySize)
    {
        if (MovingToEditor || !HasAlivePlayer ||
            GameWorld.PlayerSpecies is not MulticellularSpecies multicellularSpecies ||
            !Player.Has<MulticellularGrowth>())
        {
            ResetSporePosition();
            return;
        }

        // This method didn't end up needing the current colony size, but it is kept in case we need it in the future
        _ = colonySize;

        ref var growth = ref Player.Get<MulticellularGrowth>();
        int lostCells = growth.LostPartsOfBodyPlan?.Count ?? 0;

        // The regrowth queue removes the cell currently being replaced before it has grown back.
        if (growth.ResumeBodyPlanAfterReplacingLost != null)
            ++lostCells;

        playerMostLostCellsDuringLife = Math.Max(playerMostLostCellsDuringLife, lostCells);

        // This is where just a flesh wound achievement configuration is
        int playerConfiguredCellCount = multicellularSpecies.GameplayCells.Count;
        var bodyLossThreshold = playerConfiguredCellCount / 3;
        if (playerMostLostCellsDuringLife > 0 && playerMostLostCellsDuringLife >= bodyLossThreshold &&
            playerConfiguredCellCount >= 10)
        {
            playerSurvivedMajorBodyLoss = true;
        }

        if (growth.IsASpore)
        {
            var position = Player.Get<WorldPosition>().Position;
            if (!originalSporePositionValid)
            {
                originalSporePosition = position;
                originalSporePositionValid = true;
            }

            AchievementEvents.ReportInLookOfAHome((int)position.DistanceTo(originalSporePosition));
        }
        else
        {
            ResetSporePosition();
        }
    }

    private void CheckMulticellularReproductionAchievements(bool sexualReproduction)
    {
        if (GameWorld.PlayerSpecies is not MulticellularSpecies species)
            return;

        if (sexualReproduction)
            AchievementEvents.ReportMicroscopicBirdsAndBees();

        if (species.ModifiableGameplayCells.Count >= 10 &&
            MulticellularAchievementConditions.UsesOnlyGlucoseForEnergy(species))
        {
            AchievementEvents.ReportYouAnimal();
        }

        if (playerSurvivedMajorBodyLoss && Player.Has<MulticellularGrowth>())
        {
            ref var growth = ref Player.Get<MulticellularGrowth>();
            if (growth.IsFullyGrownMulticellular && (growth.LostPartsOfBodyPlan?.Count ?? 0) == 0)
                AchievementEvents.ReportJustAFleshWound();
        }
    }

    private void ResetMulticellularAchievementLife()
    {
        playerSurvivedMajorBodyLoss = false;
        playerMostLostCellsDuringLife = 0;
        ResetSporePosition();
    }

    private void ResetSporePosition()
    {
        originalSporePosition = Vector3.Zero;
        originalSporePositionValid = false;
    }

    private void TranslationsForFeaturesToReimplement()
    {
        // TODO: reimplement the microbe features that depend on these translations
        Localization.Translate("SUCCESSFUL_KILL");
        Localization.Translate("SUCCESSFUL_SCAVENGE");
        Localization.Translate("ESCAPE_ENGULFING");
    }

    private void OnLoadPreviousEditorSave()
    {
        if (foundPreviousEditorSave == null)
        {
            GD.PrintErr("No save found to load");
            return;
        }

        GD.Print("Beginning to load previous editor save: ", foundPreviousEditorSave);

        var save = foundPreviousEditorSave;

        TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeOut, 0.5f,
            () => { Invoke.Instance.Queue(() => SaveHelper.LoadSave(save)); }, false);

        foundPreviousEditorSave = null;
    }

    private void OnCancelLoadAdvice()
    {
        GD.Print("Permanently cancelling load save advice");
        loadSaveAdviseSuppressed = true;
    }
}
