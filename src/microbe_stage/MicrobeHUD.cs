using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Arch.Core;
using Arch.Core.Extensions;
using Components;
using Godot;
using SharedBase.Archive;

/// <summary>
///   Manages the microbe HUD
/// </summary>
public partial class MicrobeHUD : CreatureStageHUDBase<MicrobeStage>
{
    public const ushort SERIALIZATION_VERSION = 2;

    [Export(PropertyHint.ColorNoAlpha)]
    public Color IngestedMatterBarFillColour = new(0.88f, 0.49f, 0.49f);

#pragma warning disable CA2213
    [Export]
    public PackedScene WinBoxScene = null!;

    // These are category keys for MouseHoverPanel
    private const string COMPOUNDS_CATEGORY = "compounds";
    private const string SPECIES_CATEGORY = "species";
    private const string FLOATING_CHUNKS_CATEGORY = "chunks";
    private const string AGENTS_CATEGORY = "agents";

    private const double SHOW_REVERT_POPUP_FOR = 80;

    private readonly Dictionary<CompoundDefinition, InspectedEntityLabel> hoveredCompoundControls = new();

    /// <summary>
    ///   Because of how <see cref="ChildObjectCache{TKey, TNode}"/> works, process stats instances need to remain
    ///   consistent to reduce update frequency.
    /// </summary>
    private readonly Dictionary<BioProcess, SummedProcessStatistics> organismProcesses = new();

    private readonly List<BioProcess> tempProcesses = new();

    [Export]
    private ActionButton bindingModeHotkey = null!;

    [Export]
    private ActionButton unbindAllHotkey = null!;

    [Export]
    private ActionButton siderophoreHotkey = null!;

    [Export]
    private ActionButton germinateSporeHotkey = null!;

    [Export]
    private Button multicellularButton = null!;

    /// <summary>
    ///   This is actually now the prototype confirmation before becoming macroscopic
    /// </summary>
    [Export]
    private CustomWindow multicellularConfirmPopup = null!;

    [Export]
    private CustomWindow previousSaveLoadAdvicePopup = null!;

    [Export]
    private Button macroscopicButton = null!;

    [Export]
    private HeatAccumulationBar heatAccumulationBar = null!;

    private CompoundProgressBar ingestedMatterBar = null!;

    private CustomWindow? winBox;
#pragma warning restore CA2213

    /// <summary>
    ///   If not null, the signaling agent radial menu is open for the given microbe, which should be the player
    /// </summary>
    private Entity? signalingAgentMenuOpenForMicrobe;

    private int? playerColonySize;

    private bool playerWasDigested;

    private bool pendingGameteShot;

    private bool showingRevertPrompt;
    private double timeShowingRevertPopup;

    /// <summary>
    ///   Whether or not the player has the <see cref="StrainAffected"/> component, if not an error will be printed
    ///   and updating the bar will be ignored
    /// </summary>
    private bool playerMissingStrainAffected;

    private float previousTemperature = float.NaN;

    [Signal]
    public delegate void OnToggleEngulfButtonPressedEventHandler();

    [Signal]
    public delegate void OnFireToxinButtonPressedEventHandler();

    [Signal]
    public delegate void OnSecreteSlimeButtonPressedEventHandler();

    [Signal]
    public delegate void OnMucocystButtonPressedEventHandler();

    [Signal]
    public delegate void OnSiderophoreButtonPressedEventHandler();

    [Signal]
    public delegate void OnToggleBindingButtonPressedEventHandler();

    [Signal]
    public delegate void OnUnbindAllButtonPressedEventHandler();

    [Signal]
    public delegate void OnEjectEngulfedButtonPressedEventHandler();

    [Signal]
    public delegate void OnSprintButtonPressedEventHandler();

    [Signal]
    public delegate void OnGerminateSporeButtonPressedEventHandler();

    [Signal]
    public delegate void OnAcceptRevertToEditorEventHandler();

    [Signal]
    public delegate void OnDismissRevertToEditorEventHandler();

    public override ushort CurrentArchiveVersion => SERIALIZATION_VERSION;
    public override ArchiveObjectType ArchiveObjectType => (ArchiveObjectType)ThriveArchiveObjectType.MicrobeHUD;

    protected override string UnPauseHelpText => Localization.Translate("PAUSE_PROMPT");

    public override void _Ready()
    {
        base._Ready();

        var barScene = GD.Load<PackedScene>("res://src/microbe_stage/gui/CompoundProgressBar.tscn");

        ingestedMatterBar = CompoundProgressBar.Create(barScene,
            GD.Load<Texture2D>("res://assets/textures/gui/bevel/IngestedMatter.svg"),
            new LocalizedString("INGESTED_MATTER"), 0, 1);
        ingestedMatterBar.FillColour = IngestedMatterBarFillColour;

        compoundsPanel.AddPrimaryBar(ingestedMatterBar);
        ingestedMatterBar.Visible = false;

        mouseHoverPanel.AddCategory(COMPOUNDS_CATEGORY, new LocalizedString("COMPOUNDS_COLON"));
        mouseHoverPanel.AddCategory(SPECIES_CATEGORY, new LocalizedString("SPECIES_COLON"));
        mouseHoverPanel.AddCategory(FLOATING_CHUNKS_CATEGORY, new LocalizedString("FLOATING_CHUNKS_COLON"));
        mouseHoverPanel.AddCategory(AGENTS_CATEGORY, new LocalizedString("AGENTS_COLON"));

        foreach (var compound in SimulationParameters.Instance.GetCloudCompounds())
        {
            var hoveredCompoundControl = mouseHoverPanel.AddItem(
                COMPOUNDS_CATEGORY, compound.Name, compound.LoadedIcon);
            hoveredCompoundControls.Add(compound, hoveredCompoundControl);
        }

        multicellularButton.Visible = false;
        macroscopicButton.Visible = false;
    }

    public override void _EnterTree()
    {
        base._EnterTree();
        Localization.Instance.OnTranslationsChanged += OnTranslationsChanged;
        Settings.Instance.AlternativeTimescale.OnChanged += OnAlternativeTimescaleChanged;
    }

    public override void _ExitTree()
    {
        base._ExitTree();
        pendingGameteShot = false;
        Localization.Instance.OnTranslationsChanged -= OnTranslationsChanged;
        Settings.Instance.AlternativeTimescale.OnChanged -= OnAlternativeTimescaleChanged;
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        if (stage == null)
            return;

        if (stage.HasPlayer)
        {
            UpdateMulticellularButton(stage.Player);
            UpdateMacroscopicButton(stage.Player);

            UpdateHeatHelperWidget(stage.Player);

            UpdateProcessPanelStatus(stage.Player);

            UpdateProcessPanelExternalSpeedModifier(stage.WorldSimulation.WorldTimeScale);
        }
        else
        {
            multicellularButton.Visible = false;
            macroscopicButton.Visible = false;
            heatAccumulationBar.Visible = false;
        }

        if (!PauseManager.Instance.Paused)
        {
            timeShowingRevertPopup += delta;

            if (pendingGameteShot)
            {
                pendingGameteShot = false;

                if (!editorButton.Disabled && !stage.MovingToEditor && stage.HasAlivePlayer &&
                    stage.PlayerUsesSexualReproduction())
                {
                    ShootGamete(stage);
                }
            }
        }

        if (timeShowingRevertPopup > SHOW_REVERT_POPUP_FOR)
        {
            timeShowingRevertPopup = 0;

            if (showingRevertPrompt || previousSaveLoadAdvicePopup.Visible)
            {
                GD.Print("Hiding load previous save question as it's been open for a while");
                showingRevertPrompt = false;
                previousSaveLoadAdvicePopup.Close();
            }
        }
    }

    public override void ShowReproductionDialog()
    {
        if (stage == null || !stage.PlayerUsesSexualReproduction())
        {
            base.ShowReproductionDialog();
            return;
        }

        // Special logic for sexual reproduction
        if (!editorButton.Disabled || stage?.HasPlayer != true || stage.MovingToEditor)
            return;

        // TODO: a shorter sound?
        GUICommon.Instance.PlayCustomSound(MicrobePickupOrganelleSound);

        editorButton.ShowReproductionDialog();

        HUDMessages.ShowMessage(Localization.Translate("NOTICE_READY_TO_SHOOT_GAMETE"), DisplayDuration.Long);

        editorButton.SetGameteStyle();
    }

    public override void EditorButtonPressed()
    {
        if (editorButton.Disabled)
        {
            base.EditorButtonPressed();
            return;
        }

        if (stage == null)
        {
            GD.PrintErr("No stage set on editor button press");
            return;
        }

        if (stage.HasAlivePlayer && stage.PlayerUsesSexualReproduction())
        {
            // If the player is using sexual reproduction, shoot a gamete instead of entering the editor
            if (PauseManager.Instance.Paused)
            {
                // Except if paused, then queue shooting a gamete
                pendingGameteShot = true;
                return;
            }

            ShootGamete(stage);
            return;
        }

        base.EditorButtonPressed();
    }

    public void ClearSignalingCommandsOnEditorExitIfNecessary(Entity player)
    {
        if (!player.Has<CommandSignaler>())
            return;

        ref var signaler = ref player.Get<CommandSignaler>();
        ref var organelles = ref player.Get<OrganelleContainer>();

        if (player.Has<MicrobeColony>())
        {
            ref var colony = ref player.Get<MicrobeColony>();

            colony.GetColonySpecialOrganelles(out _, out _, out _, out var hasSignalingAgent);

            if (hasSignalingAgent)
            {
                return;
            }
        }
        else if (organelles.HasSignalingAgent)
        {
            return;
        }

        packControlRadial.Hide();
        signalingAgentMenuOpenForMicrobe = null;

        signaler.QueuedSignalingCommand = MicrobeSignalCommand.None;
    }

    public void ShowSignalingCommandsMenu(Entity player)
    {
        if (!player.IsAliveAndHas<CommandSignaler>())
        {
            GD.PrintErr("Can't show signaling commands for entity with no signaler component");
            return;
        }

        if (packControlRadial.Visible)
        {
            GD.PrintErr("Radial menu is already open for signaling commands");
            return;
        }

        var choices = new List<(string Text, int Id)>
        {
            (Localization.Translate("SIGNAL_COMMAND_NONE"), (int)MicrobeSignalCommand.None),
            (Localization.Translate("SIGNAL_COMMAND_FOLLOW"), (int)MicrobeSignalCommand.FollowMe),
            (Localization.Translate("SIGNAL_COMMAND_TO_ME"), (int)MicrobeSignalCommand.MoveToMe),
            (Localization.Translate("SIGNAL_COMMAND_FLEE"), (int)MicrobeSignalCommand.FleeFromMe),
            (Localization.Translate("SIGNAL_COMMAND_AGGRESSION"), (int)MicrobeSignalCommand.BecomeAggressive),
        };

        if (player.Has<MulticellularSpeciesMember>())
        {
            var species = player.Get<MulticellularSpeciesMember>().Species;

            if (species.ReproductionMethod is MulticellularReproductionMethod.SexualIsogamy
                or MulticellularReproductionMethod.SexualAnisogamy)
            {
                choices.Add((Localization.Translate("SIGNAL_COMMAND_CALL_MATE"), (int)MicrobeSignalCommand.CallMate));
                choices.Add((Localization.Translate("SIGNAL_COMMAND_FIRE_GAMETES"),
                    (int)MicrobeSignalCommand.ShootGamete));
            }
        }

        packControlRadial.Radial.CenterText = Localization.Translate("SIGNAL_TO_EMIT");

        signalingAgentMenuOpenForMicrobe = player;
        packControlRadial.ShowWithItems(choices);
    }

    public MicrobeSignalCommand? SelectSignalCommandIfOpen()
    {
        // Return nothing if not open
        if (!packControlRadial.Visible)
            return null;

        var item = packControlRadial.Radial.HoveredItem;

        packControlRadial.Hide();

        if (item == null)
            return null;

        return (MicrobeSignalCommand)item.Value;
    }

    /// <summary>
    ///   Applies a signaling command to microbe. This is here as the user can actively select a radial menu item
    /// </summary>
    /// <param name="command">The command to apply</param>
    /// <param name="microbe">The target microbe</param>
    public void ApplySignalCommand(MicrobeSignalCommand? command, Entity microbe)
    {
        microbe.Get<CommandSignaler>().QueuedSignalingCommand = command;
        signalingAgentMenuOpenForMicrobe = null;
    }

    public void ToggleWinBox()
    {
        if (winBox != null)
        {
            winExtinctBoxHolder.Hide();
            winBox.DetachAndQueueFree();
            return;
        }

        winExtinctBoxHolder.Show();

        winBox = WinBoxScene.Instantiate<CustomWindow>();
        winExtinctBoxHolder.AddChild(winBox);
        winBox.Show();

        winBox.GetNode<Timer>("Timer").Connect(Timer.SignalName.Timeout, new Callable(this, nameof(ToggleWinBox)));
    }

    public override void ApplySpeedMode(bool fastModeEnabled)
    {
        if (stage == null)
        {
            GD.PrintErr("Can't apply speed mode without stage set");
            return;
        }

        // Make sure the GUI state is consistent with the current speed
        bottomLeftBar.SpeedModePressed = fastModeEnabled;

        UpdateSpeedMode();
    }

    public void UpdateSpeedMode()
    {
        if (Math.Abs(CheatManager.SimulationFactor - 1) > 0.01f)
        {
            stage?.WorldSimulation.WorldTimeScale = CheatManager.SimulationFactor;
        }
        else
        {
            var resultingModifier = bottomLeftBar.SpeedModePressed ? Settings.Instance.AlternativeTimescale.Value : 1;

            stage?.WorldSimulation.WorldTimeScale = resultingModifier;
        }
    }

    public override bool GetCurrentSpeedMode()
    {
        if (stage == null)
            return false;

        return bottomLeftBar.SpeedModePressed;
    }

    public void ShowSaveLoadAdvise()
    {
        if (!showingRevertPrompt)
        {
            showingRevertPrompt = true;
            timeShowingRevertPopup = 0;
            previousSaveLoadAdvicePopup.Show();
        }
    }

    public override void WritePropertiesToArchive(ISArchiveWriter writer)
    {
        writer.Write(SERIALIZATION_VERSION_CREATURE);
        WriteBasePropertiesToArchive(writer);

        writer.Write(bottomLeftBar.SpeedModePressed);
    }

    public override void ReadPropertiesFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION);

        // The base version is different from ours
        ReadBasePropertiesFromArchive(reader, reader.ReadUInt16());

        if (version > 1)
            bottomLeftBar.SpeedModePressed = reader.ReadBool();
    }

    protected override void UpdateFossilisationButtonStates()
    {
        var fossils = FossilisedSpecies.CreateListOfFossils(false);

        foreach (var button in fossilisationButtonLayer.GetChildren().OfType<FossilisationButton>())
        {
            var species = button.AttachedEntity.Get<SpeciesMember>().Species;
            var alreadyFossilised =
                FossilisedSpecies.IsSpeciesAlreadyFossilised(species.FormattedName, fossils);

            SetupFossilisationButtonVisuals(button, alreadyFossilised);
        }
    }

    protected override void ShowFossilisationButtons()
    {
        var fossils = FossilisedSpecies.CreateListOfFossils(false);

        stage!.WorldSimulation.EntitySystem.Query(
            new QueryDescription().WithAny<MicrobeSpeciesMember, MulticellularSpeciesMember>(),
            (Entity entity, ref SpeciesMember member) =>
            {
                // Skip colony members and only show it on the main cell.
                // Note that this also affects the microbe stage colonies, but it would be a bit harder to make sure
                // those still had the buttons, but anyway the main cell in such colonies is also of the species other
                // colony members are, so everything still works.
                if (entity.Has<MicrobeColonyMember>())
                    return;

                var species = member.Species;

                var button = FossilisationButtonScene.Instantiate<FossilisationButton>();
                button.AttachedEntity = entity;
                button.IsMicrobeStage = true;
                button.Connect(FossilisationButton.SignalName.OnFossilisationDialogOpened, new Callable(this,
                    nameof(ShowFossilisationDialog)));

                var alreadyFossilised =
                    FossilisedSpecies.IsSpeciesAlreadyFossilised(species.FormattedName, fossils);

                SetupFossilisationButtonVisuals(button, alreadyFossilised);

                fossilisationButtonLayer.AddChild(button);
            });
    }

    protected override void ReadPlayerHitpoints(out float hp, out float maxHealth)
    {
        ref var health = ref stage!.Player.Get<Health>();

        hp = health.CurrentHealth;
        maxHealth = health.MaxHealth;
    }

    protected override float ReadTemperature(BiomeConditions? biome)
    {
        if (stage is { HasAlivePlayer: true })
        {
            var position = stage.Player.Get<WorldPosition>();

            return stage.WorldSimulation.SampleTemperatureAt(position.Position);
        }

        if (biome == null)
            return -1;

        return base.ReadTemperature(biome);
    }

    protected override void UpdateHealth(float delta)
    {
        if (stage == null)
            throw new InvalidOperationException("UpdateHealth called before stage is set");

        var playerAlive = false;
        var playerEngulfed = false;

        if (stage.HasPlayer)
        {
            ref var health = ref stage.Player.Get<Health>();
            ref var engulfable = ref stage.Player.Get<Engulfable>();

            playerAlive = !health.Dead;
            playerEngulfed = engulfable.PhagocytosisStep != PhagocytosisPhase.None;

            // Reset engulfed status to avoid the "devoured" text unnecessarily
            if (!playerEngulfed)
                playerWasDigested = false;
        }

        // Normal health update if there is a player and the player was not digesting
        if (stage.HasPlayer && playerAlive &&
            stage.Player.Get<Engulfable>().PhagocytosisStep is PhagocytosisPhase.None or PhagocytosisPhase.Ingestion)
        {
            playerWasDigested = false;
            healthBar.TintProgress = DefaultHealthBarColour;
            base.UpdateHealth(delta);
            return;
        }

        float hp = 0;

        string hpText = playerWasDigested ?
            Localization.Translate("DEVOURED") :
            hp.ToString(CultureInfo.CurrentCulture);

        if (stage.HasPlayer && !playerAlive && playerEngulfed)
        {
            hpText = Localization.Translate("DEVOURED");
            playerWasDigested = true;
            FlashHealthBar(new Color(0.96f, 0.5f, 0.27f), delta);
        }
        else if (stage.HasPlayer && (playerEngulfed || playerWasDigested))
        {
            // Update to the player's current digested progress, unless the player does not exist
            var percentageValue = Localization.Translate("PERCENTAGE_VALUE");

            // Show the digestion progress to the player
            hp = 1 - stage.Player.Get<Engulfable>().DigestedAmount;
            maxHP = Constants.FULLY_DIGESTED_LIMIT;
            hpText = percentageValue.FormatSafe(MathF.Round((1 - hp) * 100));
            playerWasDigested = true;
            FlashHealthBar(new Color(0.96f, 0.5f, 0.27f), delta);
        }

        healthBar.MaxValue = maxHP;
        GUICommon.SmoothlyUpdateBar(healthBar, hp, delta);
        hpLabel.Text = hpText;
        hpLabel.TooltipText = hpText;
    }

    protected override CompoundBag? GetPlayerUsefulCompounds()
    {
        if (stage?.HasPlayer != true)
            return null;

        if (!stage.Player.Has<CompoundStorage>())
            return null;

        return stage.Player.Get<CompoundStorage>().Compounds;
    }

    protected override float? ReadPlayerStrainFraction()
    {
        if (!stage!.Player.IsAliveAndHas<StrainAffected>())
        {
            // This should never trigger as long as this method is called only when the player is alive.
            // But this legacy error-checking code might as well be kept.
            if (!playerMissingStrainAffected)
            {
                GD.PrintErr("Player is missing StrainAffected component");
                playerMissingStrainAffected = true;
            }

            return null;
        }

        return stage.Player.Get<StrainAffected>().CalculateStrainFraction();
    }

    protected override bool CanSprint()
    {
        if (!stage!.HasAlivePlayer)
            return false;

        ref var control = ref stage.Player.Get<MicrobeControl>();
        return !control.OutOfSprint;
    }

    protected override bool IsUseful(Compound compound)
    {
        if (!stage!.Player.Has<MicrobeColony>())
        {
            return stage.Player.Get<CompoundStorage>().Compounds.IsUseful(compound);
        }

        return stage.Player.Get<MicrobeColony>().GetCompounds().IsUsefulInAnyCompoundBag(compound);
    }

    protected override void UpdateBarVisibility()
    {
        base.UpdateBarVisibility();

        ingestedMatterBar.Visible = GetPlayerUsedIngestionCapacity() > 0;

        var playerStorage = GetPlayerStorage();

        foreach (var (compound, bar) in CompoundBars)
        {
            if (bar.Visible)
                continue;

            if (SimulationParameters.GetCompound(compound).AlwaysAbsorbable
                && playerStorage.GetCompoundAmount(compound) > MathUtils.EPSILON)
            {
                bar.Visible = true;
            }
        }
    }

    protected override bool ShouldShowAgentsPanel()
    {
        if (!stage!.Player.Has<MicrobeColony>())
        {
            return GetPlayerUsefulCompounds()!.AreAnySpecificallySetUseful(AllAgents);
        }

        return stage.Player.Get<MicrobeColony>().GetCompounds().AnyIsUsefulInAnyCompoundBag(AllAgents);
    }

    protected override ICompoundStorage GetPlayerStorage()
    {
        if (!stage!.Player.Has<MicrobeColony>())
        {
            return stage.Player.Get<CompoundStorage>().Compounds;
        }

        return stage.Player.Get<MicrobeColony>().GetCompounds();
    }

    protected override void UpdateCompoundBars(float delta)
    {
        base.UpdateCompoundBars(delta);

        float maxSize;
        if (stage!.Player.Has<MicrobeColony>())
        {
            maxSize = stage.Player.Get<MicrobeColony>().CalculateTotalEngulfStorageSize();
        }
        else
        {
            maxSize = stage.Player.Get<Engulfer>().EngulfStorageSize;
        }

        ingestedMatterBar.UpdateValue(GetPlayerUsedIngestionCapacity(), maxSize);
    }

    protected override IEnumerable<IProcessDisplayInfo> GetPlayerProcessStatistics()
    {
        foreach (var process in organismProcesses)
        {
            process.Value.Clear();
            process.Value.Marked = false;
        }

        if (stage!.Player.TryGet<MicrobeColony>(out var colony))
        {
            foreach (var colonyMember in colony.ColonyMembers)
            {
                if (colonyMember.TryGet<BioProcesses>(out var stats) && stats.ProcessStatistics != null)
                {
                    foreach (var process in stats.ProcessStatistics.Processes)
                    {
                        AddStatisticsToProcesses(process.Value, organismProcesses);
                    }
                }
                else
                {
                    GD.PrintErr(
                        "Colony member process statistics are uninitialized, can't display them in the process panel");
                }
            }
        }
        else if (stage!.Player.TryGet<BioProcesses>(out var stats) && stats.ProcessStatistics != null)
        {
            foreach (var process in stats.ProcessStatistics.Processes)
            {
                AddStatisticsToProcesses(process.Value, organismProcesses);
            }
        }
        else
        {
            GD.PrintErr("Player process statistics are uninitialized, can't display them in the process panel");
        }

        // Clear unmarked items
        foreach (var entry in organismProcesses)
        {
            if (!entry.Value.Marked)
                tempProcesses.Add(entry.Key);
        }

        if (tempProcesses.Count > 0)
        {
            foreach (var process in tempProcesses)
            {
                if (!organismProcesses.Remove(process))
                    GD.PrintErr("Expected process remove failed");
            }

            tempProcesses.Clear();
        }

        return organismProcesses.Values;
    }

    protected override void CalculatePlayerReproductionProgress(Dictionary<Compound, float> gatheredCompounds,
        Dictionary<Compound, float> totalNeededCompounds)
    {
        stage!.Player.Get<OrganelleContainer>().CalculateReproductionProgress(
            ref stage.Player.Get<ReproductionStatus>(), ref stage.Player.Get<SpeciesMember>(),
            stage.Player, stage.Player.Get<CompoundStorage>().Compounds, stage.GameWorld.WorldSettings,
            gatheredCompounds, totalNeededCompounds);
    }

    protected override void UpdateAbilitiesHotBar()
    {
        var player = stage!.Player;

        ref var organelles = ref player.Get<OrganelleContainer>();
        ref var cellProperties = ref player.Get<CellProperties>();
        ref var control = ref player.Get<MicrobeControl>();
        ref var species = ref player.Get<SpeciesMember>();

        bool showToxin;
        bool showSlime;
        bool showMucocyst;
        bool showSiderophore;
        bool showSignaling;

        bool engulfing;
        bool usingMucocyst;
        bool isDigesting = false;

        // Multicellularity is not checked here (only colony membership) as that is also not checked when firing toxins
        if (player.Has<MicrobeColony>())
        {
            ref var colony = ref player.Get<MicrobeColony>();

            colony.GetColonySpecialOrganelles(out showToxin, out showSlime, out showMucocyst, out showSignaling);

            showSiderophore = false;

            engulfing = colony.ColonyState == MicrobeState.Engulf;

            // We don't set the mucocyst state on the colony as it has quite strict requirements,
            // so we need to loop them specifically (below this simple check that doesn't really find anything)
            usingMucocyst = colony.ColonyState == MicrobeState.MucocystShield;

            for (int i = 0; i < colony.ColonyMembers.Length; ++i)
            {
                var member = colony.ColonyMembers[i];
                if (member.Get<Engulfer>().EngulfedObjects is { Count: > 0 })
                {
                    isDigesting = true;
                }

                if (member.Get<MicrobeControl>().State == MicrobeState.MucocystShield)
                {
                    usingMucocyst = true;
                }
            }
        }
        else
        {
            showToxin = organelles.AgentVacuoleCount > 0;
            showSlime = organelles.SlimeJets is { Count: > 0 };
            showMucocyst = organelles.MucocystCount > 0;
            showSiderophore = organelles.IronBreakdownEfficiency > 0 && stage.WorldSettings.ExperimentalFeatures;
            showSignaling = organelles.HasSignalingAgent;

            engulfing = control.State == MicrobeState.Engulf;
            usingMucocyst = control.State == MicrobeState.MucocystShield;

            ref var engulfer = ref stage.Player.Get<Engulfer>();

            if (engulfer.EngulfedObjects is { Count: > 0 })
                isDigesting = true;
        }

        // Read the engulf state from the colony as the player cell might be unable to engulf but some
        // member might be able to
        UpdateBaseAbilitiesBar(cellProperties.CanEngulfInColony(player), showToxin, showSlime,
            showSignaling, showMucocyst, true, engulfing, isDigesting, usingMucocyst, control.Sprinting);

        siderophoreHotkey.Visible = showSiderophore;

        bindingModeHotkey.Visible = organelles.CanBind(ref species);

        // Not a forced unbinding, so we pass false to prevent the player from disbanding their multicellular body
        unbindAllHotkey.Visible = organelles.CanUnbind(ref species, player, false);

        bindingModeHotkey.ButtonPressed = control.State == MicrobeState.Binding;

        if (player.TryGet<MulticellularGrowth>(out var growth))
        {
            germinateSporeHotkey.Visible = growth.IsASpore;
        }
        else
        {
            germinateSporeHotkey.Visible = false;
        }

        if (unbindAllHotkey.ActionNameAsStringName != null)
            unbindAllHotkey.ButtonPressed = Input.IsActionPressed(unbindAllHotkey.ActionNameAsStringName);

        bottomLeftBar.HeatViewAvailable = organelles.HeatCollection > 0;
    }

    protected override void UpdateHoverInfo(float delta)
    {
        stage!.HoverInfo.Process(delta);

        // Show hovered compound information in GUI
        foreach (var compound in hoveredCompoundControls)
        {
            var compoundControl = compound.Value;
            stage.HoverInfo.HoveredCompounds.TryGetValue(compound.Key, out float amount);

            // It is not useful to show trace amounts of a compound, so those are skipped
            if (amount < Constants.COMPOUND_DENSITY_CATEGORY_VERY_LITTLE)
            {
                compoundControl.Visible = false;
                continue;
            }

            compoundControl.SetText(compound.Key.Name);
            compoundControl.SetDescription(GetCompoundDensityCategory(amount) ?? Localization.Translate("N_A"));
            compoundControl.SetDescriptionColor(GetCompoundDensityCategoryColor(amount));
            compoundControl.Visible = true;
        }

        // Refresh list
        mouseHoverPanel.ClearEntries(SPECIES_CATEGORY);
        mouseHoverPanel.ClearEntries(FLOATING_CHUNKS_CATEGORY);
        mouseHoverPanel.ClearEntries(AGENTS_CATEGORY);

        foreach (var entity in stage.HoverInfo.Entities)
        {
            if (!entity.IsAliveAndHas<ReadableName>())
                continue;

            string category;

            if (entity.Has<SpeciesMember>())
            {
                category = SPECIES_CATEGORY;
            }
            else if (entity.Has<ToxinDamageSource>())
            {
                category = AGENTS_CATEGORY;
            }
            else
            {
                // Assume this is a chunk, chunks don't have really good identifying component on them
                category = FLOATING_CHUNKS_CATEGORY;
            }

            var item = mouseHoverPanel.AddItem(category, entity.Get<ReadableName>().Name.ToString());

            if (entity.Has<PlayerMarker>())
            {
                item.SetDescription(Localization.Translate("PLAYER"));
            }
            else if (entity.TryGet<Health>(out var health))
            {
                item.SetDescription($"{MathF.Round(health.CurrentHealth, 1)}/{MathF.Round(health.MaxHealth, 1)}");
            }
        }
    }

    private void ShootGamete(MicrobeStage currentStage)
    {
        pendingGameteShot = false;
        GUICommon.Instance.PlayButtonPressSound();
        currentStage.PlayerShootGamete();

        // Disable the button until the player has enough resources to shoot again
        editorButton.Disabled = true;
    }

    private void OnAlternativeTimescaleChanged(float value)
    {
        ApplySpeedMode(GetCurrentSpeedMode());
    }

    /// <summary>
    ///   Sets a button's texture and hint based on its status of fossilisation
    /// </summary>
    private void SetupFossilisationButtonVisuals(FossilisationButton button, bool alreadyFossilised)
    {
        // Display a faded button with a different hint if the species has been fossilised.
        button.AlreadyFossilised = alreadyFossilised;
        button.TooltipText = alreadyFossilised ?
            Localization.Translate("FOSSILISATION_HINT_ALREADY_FOSSILISED") :
            Localization.Translate("FOSSILISATION_HINT");
    }

    private void OnRadialItemSelected(int itemId)
    {
        if (signalingAgentMenuOpenForMicrobe != null)
        {
            ApplySignalCommand((MicrobeSignalCommand)itemId, signalingAgentMenuOpenForMicrobe.Value);
            return;
        }

        GD.PrintErr("Unexpected radial menu item selection signal");
    }

    private float GetPlayerUsedIngestionCapacity()
    {
        if (stage!.Player.Has<MicrobeColony>())
            return stage.Player.Get<MicrobeColony>().CalculateUsedEngulfingCapacity();

        return stage.Player.Get<Engulfer>().UsedEngulfingCapacity;
    }

    private void UpdateMulticellularButton(Entity player)
    {
        if (stage == null)
            throw new InvalidOperationException("Can't update multicellular button without stage set");

        if (!player.Has<MicrobeColony>())
        {
            multicellularButton.Visible = false;
            return;
        }

        if (stage.Player.Get<SpeciesMember>().Species is not MicrobeSpecies || stage.CurrentGame!.FreeBuild)
        {
            multicellularButton.Visible = false;
            return;
        }

        multicellularButton.Visible = true;

        ref var colony = ref player.Get<MicrobeColony>();

        var newColonySize = colony.ColonyMembers.Length;

        if (stage.MovingToEditor)
        {
            multicellularButton.Disabled = true;
        }
        else
        {
            bool canBecomeMulticellular = newColonySize >= Constants.COLONY_SIZE_REQUIRED_FOR_MULTICELLULAR;
            multicellularButton.Disabled = !canBecomeMulticellular;

            if (stage.CurrentGame.TutorialState.Enabled && canBecomeMulticellular)
            {
                stage.CurrentGame.TutorialState.SendEvent(TutorialEventType.MicrobeBecomeMulticellularAvailable,
                    EventArgs.Empty, this);
            }
        }

        UpdateColonySize(newColonySize);
    }

    private void UpdateColonySize(int newColonySize)
    {
        if (newColonySize != playerColonySize)
        {
            playerColonySize = newColonySize;
            UpdateColonySizeForMulticellular();
            UpdateColonySizeForMacroscopic();
        }
    }

    private void UpdateColonySizeForMulticellular()
    {
        if (playerColonySize == null)
            return;

        multicellularButton.Text = Localization.Translate("BECOME_MULTICELLULAR")
            .FormatSafe(playerColonySize, Constants.COLONY_SIZE_REQUIRED_FOR_MULTICELLULAR);
    }

    private void UpdateMacroscopicButton(Entity player)
    {
        if (stage == null)
            throw new InvalidOperationException("Can't update macroscopic button without stage set");

        if (!player.Has<MicrobeColony>())
        {
            macroscopicButton.Visible = false;
            return;
        }

        var species = player.Get<SpeciesMember>().Species as MulticellularSpecies;

        if (species == null || stage.CurrentGame!.FreeBuild)
        {
            macroscopicButton.Visible = false;
            return;
        }

        macroscopicButton.Visible = true;

        if (!species.IsReadyForMacroscopic)
        {
            macroscopicButton.Text = Localization.Translate("BECOME_MACROSCOPIC_MISSING_CONDITIONS");
            macroscopicButton.TooltipText = Localization.Translate("MOVE_TO_MACROSCOPIC_TOOLTIP_MISSING_REQUIREMENTS");
            macroscopicButton.Disabled = true;
            return;
        }

        ref var colony = ref player.Get<MicrobeColony>();

        var newColonySize = colony.ColonyMembers.Length;

        macroscopicButton.TooltipText = Localization.Translate("MOVE_TO_MACROSCOPIC_TOOLTIP");

        if (stage.MovingToEditor)
        {
            macroscopicButton.Disabled = true;
        }
        else
        {
            macroscopicButton.Disabled = newColonySize < Constants.COLONY_SIZE_REQUIRED_FOR_MACROSCOPIC;
        }

        UpdateColonySize(newColonySize);
    }

    private void UpdateProcessPanelStatus(Entity player)
    {
        processPanel.IsMicrobe = !player.Has<MicrobeColony>();
    }

    private void UpdateColonySizeForMacroscopic()
    {
        if (playerColonySize == null)
            return;

        macroscopicButton.Text = Localization.Translate("BECOME_MACROSCOPIC")
            .FormatSafe(playerColonySize, Constants.COLONY_SIZE_REQUIRED_FOR_MACROSCOPIC);
    }

    private void UpdateHeatHelperWidget(in Entity player)
    {
        if (stage == null)
            return;

        if (!player.IsAliveAndHas<CellProperties>())
            return;

        ref var organelles = ref player.Get<OrganelleContainer>();

        if (organelles.HeatCollection < 1)
        {
            heatAccumulationBar.Visible = false;
            return;
        }

        heatAccumulationBar.Visible = true;

        ref var cellProperties = ref player.Get<CellProperties>();

        heatAccumulationBar.UpdateHeat(Math.Max(cellProperties.Temperature, 0), ReadTemperature(null),
            Constants.THERMOPLAST_MIN_ATP_TEMPERATURE, Constants.OPTIMAL_THERMOPLAST_TEMPERATURE,
            Constants.THERMOPLAST_MAX_ATP_TEMPERATURE, Constants.THERMOPLAST_GUI_MAX_TEMPERATURE);

        if (!float.IsNaN(previousTemperature))
        {
            // Only show good indicator when temperature is going up, and it is within the ATP generation range
            heatAccumulationBar.UpdateIndicator(cellProperties.Temperature > previousTemperature + 0.00001f &&
                cellProperties.Temperature >= Constants.THERMOPLAST_MIN_ATP_TEMPERATURE);
        }

        previousTemperature = cellProperties.Temperature;
    }

    private void OnBecomeMacroscopicCanceled()
    {
        // The game should have been paused already but just in case
        if (Paused)
        {
            PauseButtonPressed(false);
        }
    }

    private void OnBecomeMulticellularPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        if (stage == null)
        {
            GD.PrintErr("Stage has disappeared");
            return;
        }

        if (!stage.HasPlayer || playerColonySize is null or < Constants.COLONY_SIZE_REQUIRED_FOR_MULTICELLULAR)
        {
            GD.Print("Player is no longer eligible to move to multicellular stage");
            return;
        }

        // To prevent being clicked twice
        multicellularButton.Disabled = true;
        editorButton.Disabled = true;

        EnsureGameIsUnpausedForEditor();

        TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeOut, 0.3f, stage.MoveToMulticellular, false);

        stage.MovingToEditor = true;
        stage.OnStartMoveToEditor();
    }

    private void OnBecomeMacroscopicPressed()
    {
        if (!Paused)
        {
            PauseButtonPressed(true);
        }
        else
        {
            GUICommon.Instance.PlayButtonPressSound();
        }

        multicellularConfirmPopup.PopupCenteredShrink();
    }

    private void OnBecomeMacroscopicConfirmed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        if (stage == null)
        {
            GD.PrintErr("Stage has disappeared");
            return;
        }

        if (!stage.HasPlayer || stage.Player.Get<SpeciesMember>().Species is not MulticellularSpecies ||
            playerColonySize is null or < Constants.COLONY_SIZE_REQUIRED_FOR_MACROSCOPIC)
        {
            GD.Print("Player is no longer eligible to move to macroscopic stage");
            return;
        }

        GD.Print("Becoming macroscopic. NOTE: game is moving to prototype parts of the game, " +
            "expect non-finished and buggy things!");

        // To prevent being clicked twice
        macroscopicButton.Disabled = true;
        editorButton.Disabled = true;

        EnsureGameIsUnpausedForEditor();

        TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeOut, 0.3f, stage.MoveToMacroscopic, false);

        stage.MovingToEditor = true;
        stage.OnStartMoveToEditor();
    }

    private void OnEngulfmentPressed()
    {
        EmitSignal(SignalName.OnToggleEngulfButtonPressed);
    }

    private void OnFireToxinPressed()
    {
        EmitSignal(SignalName.OnFireToxinButtonPressed);
    }

    private void OnBindingModePressed()
    {
        EmitSignal(SignalName.OnToggleBindingButtonPressed);
    }

    private void OnUnbindAllPressed()
    {
        EmitSignal(SignalName.OnUnbindAllButtonPressed);
    }

    private void OnSecreteSlimePressed()
    {
        EmitSignal(SignalName.OnSecreteSlimeButtonPressed);
    }

    private void OnMucocystPressed()
    {
        EmitSignal(SignalName.OnMucocystButtonPressed);
    }

    private void OnSiderophorePressed()
    {
        EmitSignal(SignalName.OnSiderophoreButtonPressed);
    }

    private void OnEjectEngulfedPressed()
    {
        EmitSignal(SignalName.OnEjectEngulfedButtonPressed);
    }

    private void OnSprintPressed()
    {
        EmitSignal(SignalName.OnSprintButtonPressed);
    }

    private void OnGerminateSporePressed()
    {
        EmitSignal(SignalName.OnGerminateSporeButtonPressed);
    }

    private void OnTranslationsChanged()
    {
        UpdateColonySizeForMulticellular();
        UpdateColonySizeForMacroscopic();
    }

    private void ToggleProcessPressed(ChemicalEquation equation, bool enabled)
    {
        if (!stage!.HasAlivePlayer || !stage.Player.Has<BioProcesses>())
            return;

        if (equation.EquationFromProcess == null)
        {
            GD.PrintErr("Equation has no process set for process speed control in player");
            return;
        }

        if (stage.Player.Has<MicrobeColony>())
        {
            ref var colony = ref stage.Player.Get<MicrobeColony>();

            foreach (var colonyMember in colony.ColonyMembers)
            {
                ref var bioProcesses = ref colonyMember.Get<BioProcesses>();
                ToggleProcessOnEntity(equation, enabled, ref bioProcesses);
            }
        }
        else
        {
            ref var bioProcesses = ref stage.Player.Get<BioProcesses>();
            ToggleProcessOnEntity(equation, enabled, ref bioProcesses);

            if (enabled)
            {
                stage?.CurrentGame?.TutorialState.SendEvent(TutorialEventType.ProcessPanelProcessEnabled,
                    EventArgs.Empty, this);
            }
        }
    }

    private void ToggleProcessOnEntity(ChemicalEquation equation, bool enabled, ref BioProcesses bioProcesses)
    {
        var activeProcesses = bioProcesses.ActiveProcesses;

        if (activeProcesses == null)
            return;

        var processesCount = activeProcesses.Count;

        for (int i = 0; i < processesCount; ++i)
        {
            // Update speed of the process controlled by the GUI control that signaled this change
            if (equation.EquationFromProcess!.MatchesUnderlyingProcess(activeProcesses[i].Process))
            {
                var process = activeProcesses[i];
                process.SpeedMultiplier = enabled ? 1 : 0;
                activeProcesses[i] = process;
            }
        }
    }

    private void AddStatisticsToProcesses(SingleProcessStatistics stats,
        Dictionary<BioProcess, SummedProcessStatistics> processes)
    {
        if (!processes.TryGetValue(stats.Process.Process, out var value))
        {
            value = new SummedProcessStatistics(stats.Process);
            processes.Add(stats.Process.Process, value);
        }

        value.SumWithStatistics(stats);
        value.Marked = true;
    }

    private void OnRevertPromptClosed()
    {
        if (showingRevertPrompt)
        {
            showingRevertPrompt = false;
            EmitSignal(SignalName.OnDismissRevertToEditor);
        }
    }

    private void OnAcceptRevertPrompt()
    {
        showingRevertPrompt = false;
        EmitSignal(SignalName.OnAcceptRevertToEditor);
        previousSaveLoadAdvicePopup.Close();
    }
}
