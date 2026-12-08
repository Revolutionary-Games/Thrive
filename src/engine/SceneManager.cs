using System;
using System.Collections.Generic;
using Godot;
using LauncherThriveShared;

/// <summary>
///   Singleton managing changing game scenes
/// </summary>
[GodotAutoload]
public partial class SceneManager : Node
{
    /// <summary>
    ///   Instance IDs of detached scenes that have been queued for freeing. Godot processes the deletion queue only
    ///   after the scene tree is deleted on shutdown, so these need to be freed manually before native resources are
    ///   released. IDs are stored instead of references to not keep the managed data of freed scenes alive.
    /// </summary>
    private static readonly List<ulong> QueuedDetachedScenes = new();

    private static SceneManager? instance;

    private static bool alreadyQuit;
    private static bool shouldQuitSoon;

#pragma warning disable CA2213
    private Node internalRootNode = null!;

    private PostShutdownActions shutdownActions;
#pragma warning restore CA2213

    private SceneManager()
    {
        shutdownActions = new PostShutdownActions();

        if (Engine.IsEditorHint())
            return;

        instance = this;
    }

    public static SceneManager Instance => instance ?? throw new InstanceNotLoadedYetException();

    public static bool QuitOrQuitting => alreadyQuit || shouldQuitSoon;

    public static void QuitDueToProblem(Node callingNode)
    {
        NotifyEarlyQuit();
        GD.PrintErr("Closing Thrive \"normally\" due to a detected problem");

        if (instance == null)
        {
            callingNode.GetTree().Quit();
        }
        else
        {
            instance.GetTree().Quit();
        }

        alreadyQuit = true;
    }

    /// <summary>
    ///   Notify that <see cref="QuitDueToProblem"/> is going to be called soon
    /// </summary>
    public static void NotifyEarlyQuit()
    {
        shouldQuitSoon = true;
    }

    /// <summary>
    ///   Queues a scene that is not attached to the scene tree to be freed. Unlike a plain
    ///   <see cref="Node.QueueFree"/>, this ensures that the scene is freed before the native libraries are shut down
    ///   if the game is closed before the deletion queue is processed.
    /// </summary>
    /// <param name="scene">The detached scene to free</param>
    public static void QueueFreeDetachedScene(Node scene)
    {
        QueuedDetachedScenes.RemoveAll(id => !IsInstanceIdValid(id));

        scene.QueueFree();
        QueuedDetachedScenes.Add(scene.GetInstanceId());
    }

    /// <summary>
    ///   Immediately frees all scenes queued with <see cref="QueueFreeDetachedScene"/> that still exist. Only meant
    ///   to be called on game shutdown.
    /// </summary>
    public static void FreeQueuedDetachedScenes()
    {
        foreach (var id in QueuedDetachedScenes)
        {
            if (InstanceFromId(id) is Node scene)
                scene.Free();
        }

        QueuedDetachedScenes.Clear();
    }

    public override void _Ready()
    {
        if (Engine.IsEditorHint())
            return;

        internalRootNode = GetTree().Root;

        // Need to do this with a delay to avoid a problem with the node setup
        Invoke.Instance.Perform(() =>
        {
            internalRootNode.AddChild(shutdownActions);
            EnsureShutdownIsLastChild();
        });
    }

    /// <summary>
    ///   Switches to a game state
    /// </summary>
    /// <param name="state">The game state to switch to, this automatically looks up the right scene</param>
    /// <returns>The scene that was switched to</returns>
    public Node SwitchToScene(MainGameState state)
    {
        var scene = LoadScene(state).Instantiate();
        SwitchToScene(scene);

        return scene;
    }

    public Node SwitchToScene(string scenePath)
    {
        var scene = LoadScene(scenePath).Instantiate();
        SwitchToScene(scene);

        return scene;
    }

    /// <summary>
    ///   Switched to a new scene
    /// </summary>
    /// <param name="newSceneRoot">The new scene root</param>
    /// <param name="keepOldRoot">If true the old root is preserved (not freed)</param>
    /// <returns>
    ///   When keeping the old root, this will be a reference to the old scene. When not null this must be switched
    ///   back to later or freed manually by the code calling this.
    /// </returns>
    public Node? SwitchToScene(Node newSceneRoot, bool keepOldRoot = false)
    {
        var oldRoot = GetTree().CurrentScene;
        GetTree().CurrentScene = null;

        if (oldRoot != null)
        {
            internalRootNode.RemoveChild(oldRoot);
        }

        internalRootNode.AddChild(newSceneRoot);
        GetTree().CurrentScene = newSceneRoot;
        ModLoader.ModInterface.TriggerOnSceneChanged(newSceneRoot);

        EnsureShutdownIsLastChild();

        if (!keepOldRoot)
        {
            oldRoot?.QueueFree();
            return null;
        }

        return oldRoot;
    }

    /// <summary>
    ///   Switches a scene to the main menu
    /// </summary>
    public void ReturnToMenu()
    {
        var scene = LoadScene("res://src/general/MainMenu.tscn");

        var mainMenu = (MainMenu)scene.Instantiate();

        mainMenu.IsReturningToMenu = true;

        SwitchToScene(mainMenu);
    }

    /// <summary>
    ///   Adds the specified scene to the scene tree and then removes it
    /// </summary>
    public void AttachAndDetachScene(Node scene)
    {
        AttachScene(scene);
        DetachScene(scene);
    }

    public void AttachScene(Node scene)
    {
        internalRootNode.AddChild(scene);

        EnsureShutdownIsLastChild();
    }

    public void DetachScene(Node scene)
    {
        internalRootNode.RemoveChild(scene);
    }

    /// <summary>
    ///   Detaches the current scene without attaching a new one
    /// </summary>
    public void DetachCurrentScene()
    {
        var oldRoot = GetTree().CurrentScene;
        GetTree().CurrentScene = null;

        if (oldRoot != null)
        {
            internalRootNode.RemoveChild(oldRoot);
        }

        oldRoot?.QueueFree();
    }

    public PackedScene LoadScene(MainGameState state)
    {
        switch (state)
        {
            case MainGameState.MicrobeStage:
                return LoadScene("res://src/microbe_stage/MicrobeStage.tscn");
            case MainGameState.MicrobeEditor:
                return LoadScene("res://src/microbe_stage/editor/MicrobeEditor.tscn");
            case MainGameState.MulticellularEditor:
                return LoadScene("res://src/multicellular_stage/editor/MulticellularEditor.tscn");
            case MainGameState.MacroscopicStage:
                return LoadScene("res://src/macroscopic_stage/MacroscopicStage.tscn");
            case MainGameState.MacroscopicEditor:
                return LoadScene("res://src/macroscopic_stage/editor/MacroscopicEditor.tscn");
            case MainGameState.SocietyStage:
                return LoadScene("res://src/society_stage/SocietyStage.tscn");
            case MainGameState.IndustrialStage:
                return LoadScene("res://src/industrial_stage/IndustrialStage.tscn");
            case MainGameState.SpaceStage:
                return LoadScene("res://src/space_stage/SpaceStage.tscn");
            case MainGameState.AscensionCeremony:
                return LoadScene("res://src/ascension_stage/AscensionCeremony.tscn");
            default:
                throw new ArgumentException("unknown scene path for given game state");
        }
    }

    public PackedScene LoadScene(string scenePath)
    {
        return GD.Load<PackedScene>(scenePath);
    }

    public PackedScene LoadScene(SceneLoadedClassAttribute? sceneLoaded)
    {
        if (string.IsNullOrEmpty(sceneLoaded?.ScenePath))
        {
            throw new ArgumentException(
                "The specified class to load a scene for didn't have SceneLoadedClassAttribute");
        }

        return LoadScene(sceneLoaded.ScenePath);
    }

    /// <summary>
    ///   Use this method when closing the game. This is needed to do the necessary actions when quitting.
    /// </summary>
    public void QuitThrive()
    {
        if (!alreadyQuit)
            GD.Print(ThriveLauncherSharedConstants.USER_REQUESTED_QUIT);

        GetTree().Quit();

        alreadyQuit = true;
    }

    public void QuitDueToError()
    {
        if (!alreadyQuit)
            GD.PrintErr("Exiting Thrive due to a serious error");

        GetTree().Quit();

        alreadyQuit = true;
    }

    public bool QuittingRequested()
    {
        return alreadyQuit;
    }

    [Command("load", true, "Switches to the specified game state.")]
    private static void CommandLoadScene(MainGameState state)
    {
        CheatManager.OnCheatsDisabled();
        AchievementsManager.ReportNewGameStarted(true);

        Instance.SwitchToScene(state);
    }

    [Command("load", true, "Switches to the specified scene, given its resource path.")]
    private static bool CommandLoadScene(string scenePath)
    {
        if (string.IsNullOrEmpty(scenePath))
        {
            GD.PrintErr("Please specify a scene path");
            return false;
        }

        if (!ResourceLoader.Exists(scenePath))
        {
            // This is either a starter alias or the path does not exist. Let's try to match the starter aliases.
            // Process the parameter to check for starter aliases. If it ends with Stage, strip it off ignoring case
            // since it will be appended later anyway.
            if (scenePath.EndsWith("Stage", StringComparison.OrdinalIgnoreCase))
            {
                scenePath = scenePath.Substring(0, scenePath.Length - 5);
            }

            if (scenePath.Length > 0)
            {
                // To lowercase, then first letter to uppercase. Afterwards append "Stage" and build full starter
                // string.
                // For example, "load aware" will go "aware -> Aware -> AwareStage" and then produce the starter path.
                scenePath = char.ToUpperInvariant(scenePath[0]) + scenePath.Substring(1).ToLowerInvariant();
                scenePath += "Stage";
                scenePath = $"res://src/stage_starters/{scenePath}Starter.tscn";
            }

            GD.Print($"Trying to load starter from alias: {scenePath}");

            // Check if the alias exists
            if (scenePath.Length == 0 || !ResourceLoader.Exists(scenePath))
            {
                GD.PrintErr("Load command: the specified starter alias or resource path does not exist.");
                return false;
            }
        }

        CheatManager.OnCheatsDisabled();
        AchievementsManager.ReportNewGameStarted(true);

        var newScene = Instance.SwitchToScene(scenePath);

        (newScene as SimpleStageStarter)?.IsStartedUsingCheats = true;
        (newScene as ComplexStageStarterBase)?.IsStartedUsingCheats = true;

        return true;
    }

    /// <summary>
    ///   Ensures the shutdown node is last in tree order; this is needed for it to actually execute last
    /// </summary>
    private void EnsureShutdownIsLastChild()
    {
        var index = internalRootNode.GetChildCount();

        internalRootNode.MoveChild(shutdownActions, index);
    }
}
