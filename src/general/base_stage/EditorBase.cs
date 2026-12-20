using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using AutoEvo;
using Godot;
using SharedBase.Archive;

/// <summary>
///   Base, common class with shared editor functionality. Note that most editor functionality is done by
///   <see cref="EditorComponentBase{TEditor}"/> derived types.
/// </summary>
/// <typeparam name="TAction">Editor action type the action history uses in this editor</typeparam>
/// <typeparam name="TStage">Class of the stage this editor returns to</typeparam>
/// <remarks>
///   <para>
///     The overall structure of the editor system is such that there is a class derived from this that is attached
///     to the editor scene root Node. That then contains editor components as children which implement most of the
///     editing functionality, the editor-derived class mostly acts as glue logic and sets things up.
///   </para>
///   <para>
///     When inheriting from this class, the inheriting class should have attributes:
///     <code>
///       [JsonObject(IsReference = true)]
///       [SceneLoadedClass("res://PATH/TO/SCENE.tscn")]
///     </code>
///   </para>
///   <para>
///     This base class also contains some editor GUI logic (that was in its own class). It turns out that the GUI
///     class with the editor components refactor wouldn't end up with much of anything in it, as such for convenience
///     those few operations are merged into this class.
///   </para>
/// </remarks>
[GodotAbstract]
public partial class EditorBase<TAction, TStage> : NodeWithInput, IEditor, ILoadableGameState,
    IGodotEarlyNodeResolve, IArchivable
    where TAction : EditorAction
    where TStage : Node, IReturnableGameState, IArchivable
{
    protected const ushort SERIALIZATION_VERSION_BASE = 1;

#pragma warning disable CA2213
    protected Node world = null!;

    [Export]
    protected MicrobeEditorTabButtons? editorTabSelector;
#pragma warning restore CA2213

    /// <summary>
    ///   Where all user actions will  be registered
    /// </summary>
    protected EditorActionHistory<TAction> history = null!;

    protected bool ready;

    protected RunResults? autoEvoResults;

    protected LocalizedStringBuilder? autoEvoExternal;

    protected EditorTab selectedEditorTab = EditorTab.Report;

    /// <summary>
    ///   True if auto save should trigger ASAP
    /// </summary>
    protected bool wantsToSave;

    // TODO: switch this to a get-only property
    /// <summary>
    ///   This is protected only so that this is loaded from a save. No derived class should modify this
    /// </summary>
    protected GameProperties? currentGame;

    private readonly List<EditorCombinableActionData> actionCache = new();

#pragma warning disable CA2213
    [Export]
    private Control editorGUIBaseNode = null!;
#pragma warning restore CA2213

    private double? mutationPointsCache;

    /// <summary>
    ///   The fraction of daylight the editor is previewing things at
    /// </summary>
    private float dayLightFraction = 1.0f;

    /// <summary>
    ///   Used to prevent duplicate sequence starts
    /// </summary>
    private bool waitingForEditorReady;

    protected EditorBase()
    {
    }

    /// <summary>
    ///   Base Node where all dynamically created world Nodes in the editor should go. Optionally grouped under
    ///   a one higher level of parent nodes so that different editor components can have their things visible at
    ///   different times
    /// </summary>
    public Node3D RootOfDynamicallySpawned { get; private set; } = null!;

    public virtual MainGameState GameState => throw new GodotAbstractPropertyNotOverriddenException();

    public bool TransitionFinished { get; protected set; }

    public double MutationPoints
    {
        get => mutationPointsCache ?? CalculateMutationPointsLeft();
        set
        {
            _ = value;
            DirtyMutationPointsCache();
        }
    }

    public bool FreeBuilding { get; protected set; }

    public RunResults? PreviousAutoEvoResults => autoEvoResults;

    public GameProperties CurrentGame
    {
        get => currentGame ?? throw new InvalidOperationException("Editor not initialized with current game yet");
        set => currentGame = value;
    }

    /// <summary>
    ///   Accesses the current tutorial data
    /// </summary>
    public TutorialState TutorialState => CurrentGame.TutorialState ??
        throw new InvalidOperationException("Editor doesn't have current game set yet");

    /// <summary>
    ///   If set the editor returns to this stage. The CurrentGame
    ///   should be shared with this stage. If not set returns to a newly created instance of the stage
    /// </summary>
    public TStage? ReturnToStage { get; set; }

    /// <summary>
    ///   True when the editor view is active and the user can perform an action (for example place an organelle)
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Hover hexes and models are only shown if this is true. This is saved to make this work better when the
    ///     player was in the cell editor tab and saved.
    ///   </para>
    /// </remarks>
    public bool ShowHover { get; set; }

    public Node GameStateRoot => this;

    public bool IsLoadedFromSave { get; set; }

    public bool NodeReferencesResolved { get; private set; }

    public float DayLightFraction
    {
        get => dayLightFraction;
        set
        {
            if (dayLightFraction == value)
                return;

            dayLightFraction = value;

            ApplyComponentLightLevels();
        }
    }

    public bool EditorReady
    {
        get => ready;
        set => ready = value;
    }

    public virtual bool CanCancelAction => throw new GodotAbstractPropertyNotOverriddenException();

    public virtual Species EditedBaseSpecies => throw new GodotAbstractPropertyNotOverriddenException();

    public virtual ushort CurrentArchiveVersion => throw new GodotAbstractPropertyNotOverriddenException();
    public virtual ArchiveObjectType ArchiveObjectType => throw new GodotAbstractPropertyNotOverriddenException();
    public bool CanBeReferencedInArchive => true;

    protected virtual string MusicCategory => throw new GodotAbstractPropertyNotOverriddenException();

    protected virtual MainGameState ReturnToState => throw new GodotAbstractPropertyNotOverriddenException();

    protected virtual string? TipsCategoryOverrideForLoading => null;

    protected virtual string EditorLoadingMessage => throw new GodotAbstractPropertyNotOverriddenException();

    /// <summary>
    ///   True when there is an inprogress action that prevents other actions from being done (and tab changes)
    /// </summary>
    protected virtual bool HasInProgressAction => throw new GodotAbstractPropertyNotOverriddenException();

    /// <summary>
    ///   How much time passes each editor cycle
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     TODO: select which units will be used for the master elapsed time counter
    ///   </para>
    /// </remarks>
    protected virtual double EditorTimeStep => 1;

    public override void _Ready()
    {
        base._Ready();
        ResolveNodeReferences();

        TransitionFinished = false;

        OnEnterEditor();
    }

    public void ResolveNodeReferences()
    {
        if (NodeReferencesResolved)
            return;

        NodeReferencesResolved = true;

        world = GetNode("EditorWorld");
        RootOfDynamicallySpawned = world.GetNode<Node3D>("DynamicallySpawned");

        ResolveDerivedTypeNodeReferences();
    }

    public override void _EnterTree()
    {
        base._EnterTree();

        AchievementsManager.OnPlayerHasCheatedEvent += OnCheatsUsed;
        CheatManager.OnInfiniteMPChanged += OnInfiniteMPCheatChanged;

        PauseMenu.Instance.Connect(PauseMenu.SignalName.MakeSave, new Callable(this, nameof(SaveGame)));
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        AchievementsManager.OnPlayerHasCheatedEvent -= OnCheatsUsed;
        CheatManager.OnInfiniteMPChanged -= OnInfiniteMPCheatChanged;

        // As we will no longer return to the stage, we need to free it if we have it
        // This might be disposed if this was loaded from a save, and we loaded another save
        try
        {
            if (IsLoadedFromSave)
            {
                // When loaded from save, the stage needs to be attached as a scene for the callbacks that reattach
                // children to run; otherwise some objects won't be correctly deleted
                if (ReturnToStage != null)
                    SceneManager.Instance.AttachAndDetachScene(ReturnToStage);
            }

            if (ReturnToStage?.GetParent() != null)
                GD.PrintErr("ReturnToStage has a parent when editor is wanting to free it");

            // This ensures that the stage is freed before the native library shutdown if the game is quitting
            if (ReturnToStage != null)
                SceneManager.QueueFreeDetachedScene(ReturnToStage);
        }
        catch (ObjectDisposedException)
        {
            GD.Print("Editor's return to stage is already disposed");
        }

        PauseMenu.Instance.Disconnect(PauseMenu.SignalName.MakeSave, new Callable(this, nameof(SaveGame)));
    }

    public override void _Process(double delta)
    {
        // If we are fading in, we do not want to try to trigger anything else
        if (waitingForEditorReady)
            return;

        if (!EditorReady)
        {
            if (!CurrentGame.GameWorld.IsAutoEvoFinished())
            {
                LoadingScreen.Instance.Show(EditorLoadingMessage, ReturnToState,
                    Localization.Translate("WAITING_FOR_AUTO_EVO") + " " +
                    CurrentGame.GameWorld.GetAutoEvoRun().Status, TipsCategoryOverrideForLoading);
                return;
            }

            // Editor ready gets set by this callback so that expected actions run before other code can see the editor
            // being ready
            waitingForEditorReady = true;
            TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeOut, 0.5f, OnEditorReady, false, false);
        }

        // Auto save after the editor entry is complete
        if (TransitionFinished && wantsToSave)
        {
            if (!CurrentGame.FreeBuild)
                PerformAutoSave();

            wantsToSave = false;
        }

        UpdateEditor(delta);
    }

    public virtual void WriteToArchive(ISArchiveWriter writer)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    public void OnFinishLoading(Save save)
    {
        // Handle the stage to return to specially, as it also needs to run the code
        // for fixing the stuff in order to return there
        // TODO: this could be probably moved now to just happen when it enters the scene first time
        ReturnToStage?.OnFinishLoading(save);

        // We don't use a loading screen when loaded from a save, so handle hiding the loading screen here
        GD.Print("Hiding loading screen for editor as we were loaded from a save");
        TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeOut, 0.5f, () => LoadingScreen.Instance.Hide(),
            false, false);
        TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeIn, 0.5f,
            () => { PauseMenu.Instance.ReportEnterGameState(GameState, CurrentGame); }, false, false);
    }

    /// <summary>
    ///   Tries to start editor apply results and exit
    /// </summary>
    /// <returns>True if started. False if something is not good and the editor can't be exited currently.</returns>
    public virtual bool OnFinishEditing(List<EditorUserOverride>? overrides = null)
    {
        // Prevent exiting when the transition hasn't finished
        if (!TransitionFinished)
            return false;

        // Can't finish an organism edit if an action is in progress
        if (CanCancelAction)
        {
            OnActionBlockedWhileMoving();
            return false;
        }

        overrides ??= new List<EditorUserOverride>();

        foreach (var editorComponent in GetAllEditorComponents())
        {
            if (!editorComponent.CanFinishEditing(overrides))
            {
                GD.Print(editorComponent.GetType().Name, " editor component is not allowing editing to finish yet");
                return false;
            }
        }

        if (EditedBaseSpecies == null)
            throw new InvalidOperationException("Editor not initialized, missing edited species");

        PauseMenu.Instance.ReportStageTransition();
        TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeOut, 0.3f, OnEditorExitTransitionFinished,
            false);

        return true;
    }

    public void NotifyUndoRedoStateChanged()
    {
        foreach (var editorComponent in GetAllEditorComponents())
        {
            editorComponent.UpdateUndoRedoButtons(history.CanUndo(), history.CanRedo());
        }
    }

    /// <summary>
    ///   Sets the visibility of placed cell parts, editor forward arrow, etc. for all editor components
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Individual editor parts may have a SetEditorWorldTabSpecificObjectVisibility
    ///     method to be able to set the visibility per editor component
    ///   </para>
    /// </remarks>
    public virtual void SetEditorObjectVisibility(bool shown)
    {
        RootOfDynamicallySpawned.Visible = shown;
    }

    public void DirtyMutationPointsCache()
    {
        mutationPointsCache = null;
    }

    public void HideTabBar()
    {
        if (editorTabSelector == null)
        {
            GD.PrintErr("Tab bar not initialized");
            return;
        }

        editorTabSelector.Visible = false;
    }

    public void ShowTabBar(bool animate, double delay = 0)
    {
        if (editorTabSelector == null)
        {
            GD.PrintErr("Tab bar not initialized");
            return;
        }

        if (editorTabSelector.Visible)
            return;

        if (!animate)
        {
            editorTabSelector.Visible = true;
            return;
        }

        // Play a quick animation (made with tween to ensure positioning is always correct)
        var tween = CreateTween();
        tween.SetEase(Tween.EaseType.InOut);
        tween.SetTrans(Tween.TransitionType.Quad);

        var target = editorTabSelector.Position;
        var from = target - new Vector2(0, editorTabSelector.Size.Y + 5);

        if (delay > 0)
        {
            // Need to do this kind of hack to ensure the button doesn't briefly become visible at the final position
            tween.TweenProperty(editorTabSelector, "position", from, 0.01f);

            tween.TweenProperty(editorTabSelector, "visible", true, delay);
            tween.TweenProperty(editorTabSelector, "position", target, 0.6f).From(from);
        }
        else
        {
            editorTabSelector.Visible = true;
            tween.TweenProperty(editorTabSelector, "position", target, 0.6f).From(from);
        }
    }

    public void ShowTabBarAfterTutorial()
    {
        ShowTabBar(true, 0.5);
    }

    public bool HexPlacedThisSession<THex, TContext>(THex hex)
        where THex : class, IActionHex, IArchivable
        where TContext : IArchivable
    {
        return history.HexPlacedThisSession<THex, TContext>(hex);
    }

    [RunOnKeyDown("e_redo")]
    public virtual void Redo()
    {
        if (HasInProgressAction)
            return;

        var action = history.ActionToRedo();

        if (history.Redo())
        {
            if (action != null)
            {
                TutorialState.SendEvent(TutorialEventType.EditorRedo, new EditorActionEventArgs(action), this);
            }
            else
            {
                GD.PrintErr("Somehow performed an action that was null when redoing");
            }

            OnRedoPerformed();
        }

        NotifyUndoRedoStateChanged();
    }

    [RunOnKeyDown("e_undo")]
    public virtual void Undo()
    {
        if (HasInProgressAction)
            return;

        var action = history.ActionToUndo();

        if (history.Undo())
        {
            if (action != null)
            {
                TutorialState.SendEvent(TutorialEventType.EditorUndo, new EditorActionEventArgs(action), this);
            }
            else
            {
                GD.PrintErr("Somehow undid an action that was null when undoing");
            }

            OnUndoPerformed();
        }

        NotifyUndoRedoStateChanged();
    }

    [RunOnKeyDown("g_quick_save")]
    public void QuickSave()
    {
        // Can only save once the editor is ready
        if (EditorReady)
        {
            GD.Print("quick saving ", GetType().Name);
            PerformQuickSave();
        }
    }

    [RunOnKeyDown("g_toggle_gui")]
    public void ToggleGUI()
    {
        editorGUIBaseNode.Visible = !editorGUIBaseNode.Visible;
    }

    public virtual bool CancelCurrentAction()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    public virtual double WhatWouldActionsCost(IEnumerable<EditorCombinableActionData> actions)
    {
        // We need to know the current amount of MP to compare the difference
        if (mutationPointsCache == null)
            CalculateMutationPointsLeft();

        history.GetPerformedActionData(actionCache);

        foreach (var action in actions)
        {
            AddContextToAction(action);
            actionCache.Add(action);
        }

        var result = CalculateUsedMutationPoints(actionCache);
        actionCache.Clear();

        // Need to compare with already used count, so we need to do this calculation to get that
        // Freebuild doesn't calculate MP, so it is always 0 here.
        double alreadyUsed;
        if (mutationPointsCache == null)
        {
            // If set to 0, this would show a huge number as the total cost of everything, so instead we set it
            // to itself to get a 0-cost result
            alreadyUsed = result;
        }
        else
        {
            alreadyUsed = Constants.BASE_MUTATION_POINTS - mutationPointsCache!.Value;
        }

        // Need to adjust the result from absolute cost to relative cost
        return result - alreadyUsed;
    }

    public virtual bool EnqueueAction(TAction action)
    {
        // A sanity-check for an action to not let ot proceed if we don't have enough mutation points
        // It's required to call WhatWouldActionsCost as that will set the right context data
        if (!CheckEnoughMPForAction(WhatWouldActionsCost(action.Data)))
            return false;

        if (HasInProgressAction)
        {
            GD.Print("Editor action blocked due to an in-progress action");
            OnActionBlockedWhileMoving();
            return false;
        }

        history.AddAction(action);

        NotifyUndoRedoStateChanged();

        DirtyMutationPointsCache();

        return true;
    }

    public bool EnqueueAction(ReversibleAction action)
    {
        return EnqueueAction((TAction)action);
    }

    public virtual void AddContextToAction(CombinableActionData editorActions)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    public bool CanAffordAction(double cost)
    {
        return MutationPointsHelpers.CanAffordAction(MutationPoints, cost, FreeBuilding);
    }

    public bool CheckEnoughMPForAction(double cost)
    {
        if (!CanAffordAction(cost))
        {
            // Flash the MP bar and play sound
            OnInsufficientMP();
            return false;
        }

        return true;
    }

    public virtual void OnInsufficientMP(bool playSound = true)
    {
        foreach (var editorComponent in GetAllEditorComponents())
        {
            if (editorComponent.Visible)
            {
                editorComponent.OnInsufficientMP(playSound);
                break;
            }
        }
    }

    public virtual void OnActionBlockedWhileMoving()
    {
        foreach (var editorComponent in GetAllEditorComponents())
        {
            if (editorComponent.Visible)
            {
                editorComponent.OnActionBlockedWhileAnotherIsInProgress();
                break;
            }
        }
    }

    public virtual void OnInvalidAction()
    {
        foreach (var editorComponent in GetAllEditorComponents())
        {
            if (editorComponent.Visible)
            {
                editorComponent.OnInvalidAction();
                break;
            }
        }
    }

    public virtual void OnValidAction(IEnumerable<CombinableActionData> actions)
    {
        foreach (var editorComponent in GetAllEditorComponents())
        {
            if (editorComponent.Visible)
            {
                editorComponent.OnValidAction(actions);
                break;
            }
        }
    }

    public bool RequestFinishEditingWithOverride(List<EditorUserOverride> userOverrides)
    {
        if (userOverrides.Count < 1)
            throw new ArgumentException("empty list of overrides", nameof(userOverrides));

        foreach (var editorComponent in GetAllEditorComponents())
        {
            if (!editorComponent.CanFinishEditing(userOverrides))
            {
                GD.Print(editorComponent.GetType().Name,
                    " editor component is still not allowing editing to finish yet");
                return false;
            }
        }

        return OnFinishEditing(userOverrides);
    }

    public void OpenSpeciesInfoFor(Species species)
    {
        PauseMenu.Instance.OpenToSpeciesPage(species);
    }

    public void OpenSpeciesInfoFor(uint speciesId)
    {
        PauseMenu.Instance.OpenToSpeciesPage(speciesId);
    }

    public double CalculateNextGenerationTimePoint()
    {
        if (currentGame == null)
            throw new InvalidOperationException("Editor not initialized, missing current game");

        return currentGame.GameWorld.CalculateNextTimeStep(EditorTimeStep);
    }

    protected virtual void ResolveDerivedTypeNodeReferences()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual void InitEditorGUI(bool fresh)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual void InitEditor(bool fresh)
    {
        if (fresh)
        {
            // Auto save is wanted once possible
            wantsToSave = true;
        }

        InitEditorGUI(fresh);

        // Detect broken save being loaded (auto-evo likely has failed which is why it wasn't saved)
        if (!fresh && autoEvoResults == null)
            ShowNoAutoEvoResultsAfterLoad();

        NotifyUndoRedoStateChanged();

        // TODO: dynamic MP changes
        // NotifySymmetryButtonState();

        // Set the right active tab if it isn't the default or we loaded a save
        ApplyEditorTab();

        if (fresh)
        {
            SetupEditedSpecies();

            // For now, we only show a loading screen if auto-evo is not ready yet
            if (!CurrentGame.GameWorld.IsAutoEvoFinished())
            {
                EditorReady = false;
                LoadingScreen.Instance.Show(EditorLoadingMessage, ReturnToState,
                    CurrentGame.GameWorld.GetAutoEvoRun().Status, TipsCategoryOverrideForLoading);

                CurrentGame.GameWorld.FinishAutoEvoRunAtFullSpeed();

                TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeIn, 0.5f, null, false, false);
            }
            else
            {
                OnEditorReady();
            }

            if (CurrentGame.FreeBuild)
            {
                GD.Print("Editor going to freebuild mode because player has activated freebuild");
                FreeBuilding = true;
            }
            else
            {
                // Make sure freebuilding doesn't get stuck on
                FreeBuilding = false;
            }
        }
        else
        {
            if (!EditorReady || CurrentGame == null)
                throw new InvalidOperationException("loaded editor isn't in the ready state, or missing current game");

            // Make absolutely sure the current game doesn't have an auto-evo run
            CurrentGame.GameWorld.ResetAutoEvoRun();

            // Make sure non-default tab button is highlighted right if we loaded a save where the tab was changed
            editorTabSelector?.SetCurrentTab(selectedEditorTab);

            // Just assume that a transition is finished (even though one may still be running after save load is
            // complete). This should be fine as it will just be skipped if the player immediately exits the editor
            // to the stage
            TransitionFinished = true;
        }

        if (CurrentGame == null)
            throw new Exception($"Editor setup which was just ran didn't setup {nameof(CurrentGame)}");

        if (EditedBaseSpecies == null)
            throw new Exception($"Editor setup which was just ran didn't setup {nameof(EditedBaseSpecies)}");

        PauseMenu.Instance.SetNewSaveNameFromSpeciesName();

        ApplyComponentLightLevels();
    }

    /// <summary>
    ///   Called after the editor GUI has been initialized when a loaded save has no auto-evo results to display.
    /// </summary>
    protected virtual void ShowNoAutoEvoResultsAfterLoad()
    {
    }

    protected virtual void WriteBasePropertiesToArchive(ISArchiveWriter writer)
    {
        writer.WriteObjectOrNull(CurrentGame);
        writer.WriteObject(history);
        writer.WriteObjectOrNull(autoEvoResults);
        writer.WriteObjectOrNull(autoEvoExternal);
        writer.Write((int)selectedEditorTab);
        writer.Write(dayLightFraction);
        writer.Write(FreeBuilding);
        writer.WriteObjectOrNull(ReturnToStage);
        writer.Write(ShowHover);

        // TODO: saving this seems pretty strange, but this is marked as a JsonProperty
        writer.Write(EditorReady);
    }

    protected virtual void ReadBasePropertiesFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > SERIALIZATION_VERSION_BASE or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION_BASE);

        IsLoadedFromSave = true;

        CurrentGame = reader.ReadObject<GameProperties>();
        history = reader.ReadObject<EditorActionHistory<TAction>>();
        autoEvoResults = reader.ReadObjectOrNull<RunResults>();
        autoEvoExternal = reader.ReadObjectOrNull<LocalizedStringBuilder>();
        selectedEditorTab = (EditorTab)reader.ReadInt32();
        dayLightFraction = reader.ReadFloat();
        FreeBuilding = reader.ReadBool();
        ReturnToStage = reader.ReadObjectOrNull<TStage>();
        ShowHover = reader.ReadBool();

        // This should always result in true, so not exactly sure what the benefit of saving this is
        EditorReady = reader.ReadBool();
    }

    protected bool ForwardEditorComponentFinishRequest(List<EditorUserOverride>? userOverrides)
    {
        if (userOverrides == null)
        {
            return OnFinishEditing();
        }

        return RequestFinishEditingWithOverride(userOverrides);
    }

    protected virtual IEnumerable<IEditorComponent> GetAllEditorComponents()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    /// <summary>
    ///   Sets up the editor when entering
    /// </summary>
    protected virtual void OnEnterEditor()
    {
        // Clear old stuff in the world
        RootOfDynamicallySpawned.FreeChildren();

        if (!IsLoadedFromSave)
        {
            history = new EditorActionHistory<TAction>();

            // Start a new game if no game has been started
            if (currentGame == null)
            {
                if (ReturnToStage != null)
                    throw new Exception("stage to return to should have set our current game");

                GD.Print("Starting a new game for ", GetType().Name);
                CurrentGame = StartNewGameForEditor();
            }
        }
        else
        {
            UpdateHistoryCallbackTargets(history);
        }

        // A cheat command can be executed before this editor has entered the scene. In that case the editor misses
        // the cheat event, so copy the global achievement state once the editor has a game to update.
        if (AchievementsManager.HasUsedCheats && !CurrentGame.CheatsUsed)
        {
            GD.Print("Copying cheats used state to current game on editor entry");
            CurrentGame.ReportCheatsUsed();
        }

        InitEditor(!IsLoadedFromSave);
        SendFreebuildStatusToComponents();

        StartMusic();
    }

    protected virtual void UpdateHistoryCallbackTargets(ActionHistory<TAction> actionHistory)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    /// <summary>
    ///   Called once auto-evo results are ready
    /// </summary>
    protected virtual void OnEditorReady()
    {
        EditorReady = true;
        waitingForEditorReady = false;
        LoadingScreen.Instance.Hide();

        PauseMenu.Instance.ReportEnterGameState(GameState, CurrentGame);

        GD.Print("Elapsing time on editor entry");
        ElapseEditorEntryTime();
        UpdatePatchDetails();

        // Get a summary before applying results in order to get comparisons to the previous populations
        var run = CurrentGame.GameWorld.GetAutoEvoRun();

        if (run.Results != null)
        {
            // External effects need to be finalized now before we use them for printing summaries or anything like
            // that
            run.CalculateAndApplyFinalExternalEffectSizes();

            var safetyPatch = CurrentGame.GameWorld.Map.CurrentPatch ??
                CurrentGame.GameWorld.Map.Patches.Values.First();

            // If the player made it to the editor, it is intended that the player has not lost the game, so ensure
            // the player species is not without population (and would thus get marked as extinct)
            if (run.Results.EnsureIsNotExtinct(CurrentGame.GameWorld.PlayerSpecies, safetyPatch))
            {
                GD.Print("Rescued player species population from extinction thanks to making it to the editor");
            }

            run.Results.RegisterNewSpeciesForSummary(CurrentGame.GameWorld);

            // Store results for more advanced visualizations
            autoEvoResults = run.Results;
            run.Results.StorePreviousPopulations(CurrentGame.GameWorld.Map);

            // Generate text parts of the report
            autoEvoExternal = run.MakeSummaryOfExternalEffects();

            run.Results.LogResultsToTimeline(CurrentGame.GameWorld, run.ExternalEffects);
        }
        else
        {
            autoEvoExternal = null;
            autoEvoResults = null;
        }

        ApplyAutoEvoResults();

        FadeIn();

        foreach (var editorComponent in GetAllEditorComponents())
        {
            editorComponent.OnEditorReady();
        }

        // Sanity-check the species status for easier problem reporting during development
        if (CurrentGame.GameWorld.PlayerSpecies.IsExtinct ||
            CurrentGame.GameWorld.Map.GetSpeciesGlobalSimulationPopulation(CurrentGame.GameWorld.PlayerSpecies) < 1)
        {
            GD.PrintErr("Player species is extinct when starting the editor. This should not happen!");
            GD.PrintErr("Something has incorrectly killed off the player species" +
                "even though the player survived to the editor");

#if DEBUG
            if (Debugger.IsAttached)
                Debugger.Break();
#endif
        }
    }

    protected void SetEditorTab(EditorTab tab)
    {
        if (HasInProgressAction)
        {
            // Make sure button status is reset so that it doesn't look like the wrong tab button is now active
            editorTabSelector?.SetCurrentTab(selectedEditorTab);

            ToolTipManager.Instance.ShowPopup(Localization.Translate("ACTION_BLOCKED_WHILE_ANOTHER_IN_PROGRESS"),
                1.5f);
            return;
        }

        selectedEditorTab = tab;

        ApplyEditorTab();
        editorTabSelector?.SetCurrentTab(selectedEditorTab);
    }

    protected virtual void ApplyEditorTab()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected void ExitPressed()
    {
        GUICommon.Instance.PlayButtonPressSound();
        SceneManager.Instance.QuitThrive();
    }

    protected IEditorComponent? GetActiveEditorComponent()
    {
        // Assume the first visible editor component is the active one
        foreach (var editorComponent in GetAllEditorComponents())
        {
            if (editorComponent.Visible)
                return editorComponent;
        }

        return null;
    }

    protected virtual void OnUndoPerformed()
    {
        DirtyMutationPointsCache();
    }

    protected virtual void OnRedoPerformed()
    {
        DirtyMutationPointsCache();
    }

    protected virtual void UpdateEditor(double delta)
    {
        if (mutationPointsCache == null)
        {
            // This calls OnMutationPointsChanged anyway, so we call this directly here to save a duplicate callback
            // dispatch to editor components
            CalculateMutationPointsLeft();
        }
    }

    protected virtual void ElapseEditorEntryTime()
    {
        CurrentGame.GameWorld.OnTimePassed(EditorTimeStep);
    }

    /// <summary>
    ///   This method should be called after <see cref="ElapseEditorEntryTime"/> so that any changes to the patches
    ///   caused by patch events will be updated (such as the background)
    /// </summary>
    protected virtual void UpdatePatchDetails()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual void PerformAutoSave()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual void PerformQuickSave()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual void SaveGame(string name)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual GameProperties StartNewGameForEditor()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual void SendFreebuildStatusToComponents()
    {
        foreach (var editorComponent in GetAllEditorComponents())
        {
            editorComponent.NotifyFreebuild(FreeBuilding);
        }
    }

    protected virtual void SetupEditedSpecies()
    {
        // Derived types must initialize the species data before calling us
        var species = EditedBaseSpecies;
        if (species == null)
        {
            throw new InvalidOperationException(
                $"Derived editor types must setup edited species before calling {nameof(SetupEditedSpecies)}");
        }

        species.Generation += 1;

        foreach (var editorComponent in GetAllEditorComponents())
        {
            editorComponent.OnEditorSpeciesSetup(species);
        }
    }

    protected void OnMutationPointsChanged()
    {
        foreach (var editorComponent in GetAllEditorComponents())
        {
            editorComponent.OnMutationPointsChanged(MutationPoints);
        }
    }

    protected virtual double CalculateUsedMutationPoints(List<EditorCombinableActionData> performedActionData)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    /// <summary>
    ///   Applies the changes done and exits the editor back to <see cref="ReturnToStage"/>
    /// </summary>
    protected virtual void OnEditorExitTransitionFinished()
    {
        MakeSureEditorReturnIsGood();

        GD.Print(GetType().Name, ": applying changes to edited Species");

        foreach (var editorComponent in GetAllEditorComponents())
        {
            GD.Print(editorComponent.GetType().Name, ": applying changes of component");
            editorComponent.OnFinishEditing();
        }

        OnAppliedEdits();

        CurrentGame.GameWorld.UnlockProgress.ClearRecentlyUnlocked();

        var stage = ReturnToStage!;

        // This needs to be reset here to not free this when we exit the tree
        ReturnToStage = null;

        SceneManager.Instance.SwitchToScene(stage);

        stage.OnReturnFromEditor();
    }

    /// <summary>
    ///   Allows doing special actions after edits are applied in this editor
    /// </summary>
    protected virtual void OnAppliedEdits()
    {
    }

    protected virtual void OnCheatsUsed()
    {
        if (!EditorReady)
        {
            Invoke.Instance.QueueForObject(ApplyCheatsUsedFlag, this);
            return;
        }

        ApplyCheatsUsedFlag();
    }

    protected void OnOpenPauseMenu()
    {
        PauseMenu.Instance.Open();
    }

    protected void OnOpenPauseMenuToHelp()
    {
        PauseMenu.Instance.OpenToHelp();
    }

    private void MakeSureEditorReturnIsGood()
    {
        if (currentGame == null)
            throw new Exception("Editor must have active game when returning to the stage");

        if (ReturnToStage == null)
        {
            GD.Print("Creating new stage of type ", typeof(TStage).Name, " as there isn't one yet");

            var scene = SceneManager.Instance.LoadScene(typeof(TStage).GetCustomAttribute<SceneLoadedClassAttribute>());

            ReturnToStage = (TStage)scene.Instantiate();
            ReturnToStage.CurrentGame = CurrentGame;
        }
    }

    private void ApplyAutoEvoResults()
    {
        var run = CurrentGame.GameWorld.GetAutoEvoRun();
        GD.Print("Applying auto-evo results. Auto-evo run took: ", run.RunDuration);
        run.ApplyAllResults(FreeBuilding);

        // Add the current generation to history before resetting Auto-Evo
        CurrentGame.GameWorld.AddCurrentGenerationToHistory();

        // Clear the run to make the cell stage start a new run when we go back there
        CurrentGame.GameWorld.ResetAutoEvoRun();
    }

    /// <summary>
    ///   Calculates the remaining MP from the action history
    /// </summary>
    /// <returns>The remaining MP</returns>
    private double CalculateMutationPointsLeft()
    {
        if (FreeBuilding || CheatManager.InfiniteMP)
            return Constants.BASE_MUTATION_POINTS;

        history.GetPerformedActionData(actionCache);
        mutationPointsCache = Constants.BASE_MUTATION_POINTS - CalculateUsedMutationPoints(actionCache);
        actionCache.Clear();

        if (mutationPointsCache.Value is < Constants.ALLOWED_MP_OVERSHOOT or > Constants.BASE_MUTATION_POINTS)
        {
            GD.PrintErr("Invalid MP amount: ", mutationPointsCache,
                " This should only happen if the user disabled the Infinite MP cheat while having mutated too much.");
        }

        OnMutationPointsChanged();

        return mutationPointsCache.Value;
    }

    private void OnInfiniteMPCheatChanged(object? sender, EventArgs args)
    {
        // The cached MP is from before the cheat changed, so it must be recalculated
        DirtyMutationPointsCache();

        // When the cheat is on, MP isn't cached so UpdateEditor won't notify about the change. So that needs to be
        // done here. When the cheat is turned off, the next editor update recalculates MP and notifies the change.
        if (CheatManager.InfiniteMP)
            OnMutationPointsChanged();
    }

    private void ApplyComponentLightLevels()
    {
        foreach (var editorComponent in GetAllEditorComponents())
        {
            editorComponent.OnLightLevelChanged(dayLightFraction);
        }
    }

    /// <summary>
    ///   Starts a fade in transition
    /// </summary>
    private void FadeIn()
    {
        TransitionManager.Instance.AddSequence(ScreenFade.FadeType.FadeIn, 0.5f, () => TransitionFinished = true,
            false);
    }

    private void StartMusic()
    {
        Jukebox.Instance.PlayCategory(MusicCategory);
    }

    private void ApplyCheatsUsedFlag()
    {
        if (CurrentGame == null)
            throw new InvalidOperationException("Current game has not been set even though it should be initialized");

        if (CurrentGame.CheatsUsed)
            return;

        GD.Print("Detected player used cheats for the first time in this game (in the editor)");
        CurrentGame.ReportCheatsUsed();
    }
}
