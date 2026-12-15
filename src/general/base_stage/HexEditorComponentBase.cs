using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SharedBase.Archive;

/// <summary>
///   Editor component that specialises in hex-based stuff editing
/// </summary>
/// <typeparam name="TEditor">Type of editor this class can be put in</typeparam>
/// <typeparam name="TCombinedAction">Type of editor action this class works with</typeparam>
/// <typeparam name="TAction">Type of single action this works with</typeparam>
/// <typeparam name="THexMove">Type of hex move action</typeparam>
/// <typeparam name="TContext">Extra action context data this manages on actions</typeparam>
[GodotAbstract]
public partial class HexEditorComponentBase<TEditor, TCombinedAction, TAction, THexMove, TContext> :
    EditorComponentWithActionsBase<TEditor, TCombinedAction>, IConditionalInputReceiver
    where TEditor : class, IHexEditor, IEditorWithActions
    where TCombinedAction : CombinedEditorAction
    where TAction : EditorAction
    where THexMove : class, IActionHex, IArchivable
    where TContext : IArchivable
{
    public const ushort SERIALIZATION_VERSION_HEX = 1;

    /// <summary>
    ///   The hexes that are positioned under the cursor to show where the player is about to place something.
    /// </summary>
    protected readonly List<MeshInstance3D> HoverHexes = new();

    /// <summary>
    ///   The sample models that are positioned to show what the player is about to place.
    /// </summary>
    protected readonly List<SceneDisplayer> HoverModels = new();

    /// <summary>
    ///   This is the hexes for the edited thing that are placed; this is the already placed hexes
    /// </summary>
    protected readonly List<MeshInstance3D> PlacedHexes = new();

    /// <summary>
    ///   The hexes that have been changed by a hovering hex and need to be reset to old material.
    /// </summary>
    protected readonly Dictionary<MeshInstance3D, Material> HoverOverriddenMaterials = new();

    /// <summary>
    ///   This is the placed-down version of models, compare to <see cref="HoverModels"/>
    /// </summary>
    protected readonly List<SceneDisplayer> PlacedModels = new();

#pragma warning disable CA2213

    /// <summary>
    ///   Object camera is over. Used to move the camera around
    /// </summary>
    [Export]
    protected Node3D cameraFollow = null!;

    /// <summary>
    ///   Should only be null immediately after a save load.
    /// </summary>
    [Export]
    protected MicrobeCamera? camera;

    [Export]
    protected MeshInstance3D editorArrow = null!;

    [Export]
    protected MeshInstance3D editorGrid = null!;

    [Export]
    protected Control? hexPositionEffectsContainer;

    [Export]
    protected Font hexEffectFont = null!;

    protected Material invalidMaterial = null!;
    protected Material validMaterial = null!;
    protected Material oldMaterial = null!;
    protected Material islandMaterial = null!;

    protected PackedScene hexScene = null!;
    protected PackedScene modelScene = null!;

    protected AudioStream hexPlacementSound = null!;

    [Export]
    protected Control floatingLabelContainer = null!;
#pragma warning restore CA2213

    protected string? activeActionName;

    /// <summary>
    ///   This is a global assessment if the currently being placed thing / action is valid (if not all hover hexes
    ///   are shown as invalid)
    /// </summary>
    protected bool isPlacementProbablyValid;

    /// <summary>
    ///   This is used to keep track of used hover hexes
    /// </summary>
    protected int usedHoverHex;

    protected int usedHoverModel;

    protected int placementRotation;

    private readonly List<FloatingLabel> createdFloatingLabels = new();

    private readonly NodePath positionZReference = new("position:z");

    private readonly List<HexAdjacencyDrawElement> hexDrawList = new();

    private readonly Dictionary<Color, LabelSettings> growthOrderLabelsByColour = new();

    // This is different from the other Godot resources as this is private and they are protected
#pragma warning disable CA2213
    [Export]
    private CustomConfirmationDialog islandPopup = null!;

    [Export]
    private LabelSettings growthOrderLabelSettings = null!;
#pragma warning restore CA2213

    private HexEditorSymmetry symmetry = HexEditorSymmetry.None;

    private IEnumerable<(Hex Hex, int Orientation)>? mouseHoverPositions;

    private Vector3 cameraPosition;

    /// <summary>
    ///   Where the user started panning with the mouse. Null if the user is not panning with the mouse
    /// </summary>
    private Vector3? mousePanningStart;

    protected HexEditorComponentBase()
    {
    }

    /// <summary>
    ///   The symmetry setting of the editor.
    /// </summary>
    public HexEditorSymmetry Symmetry
    {
        get => symmetry;
        set => symmetry = value;
    }

    /// <summary>
    ///   Hex that is in the process of being moved, but a new location hasn't been selected yet.
    ///   If null, nothing is in the process of moving.
    /// </summary>
    public THexMove? MovingPlacedHex { get; protected set; }

    /// <summary>
    ///   Camera position. Y-position should always be 0
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is a separate property instead of using <see cref="AssignOnlyChildItemsOnDeserializeAttribute"/>
    ///     as this component derived scenes don't have the camera paths set (as they are on the higher level).
    ///     This approach also allows different editor components to remember where they placed the camera.
    ///   </para>
    /// </remarks>
    public Vector3 CameraPosition
    {
        get => cameraPosition;
        set
        {
            cameraPosition = value;
            UpdateCamera();
        }
    }

    public float CameraHeight { get; protected set; } = Constants.EDITOR_DEFAULT_CAMERA_HEIGHT;

    public IEnumerable<(Hex Hex, int Orientation)>? MouseHoverPositions
    {
        get => mouseHoverPositions;
        set
        {
            if (mouseHoverPositions == null && value == null)
                return;

            if (mouseHoverPositions != null && value != null && mouseHoverPositions.SequenceEqual(value))
                return;

            mouseHoverPositions = value;

#if DEBUG
            if (mouseHoverPositions != null)
            {
                // Make sure no duplicates
                var temp = mouseHoverPositions.ToList();
                for (int i = 0; i < temp.Count; ++i)
                {
                    for (int j = i + 1; j < temp.Count; ++j)
                    {
                        if (temp[i].Hex == temp[j].Hex)
                        {
                            throw new InvalidOperationException(
                                $"Duplicate hex {temp[i].Hex} found in mouse hover positions");
                        }
                    }
                }
            }
#endif

            UpdateMutationPointsBar();
        }
    }

    /// <summary>
    ///   If true, a hex move is in progress and can be canceled
    /// </summary>
    public bool CanCancelMove => MovingPlacedHex != null;

    public override bool CanCancelAction => CanCancelMove;

    public virtual bool HasIslands => throw new GodotAbstractPropertyNotOverriddenException();

    /// <summary>
    ///   Editors can have multiple hex editor components where all but one are hidden. Hidden components must not
    ///   consume key presses as otherwise, for example, the key camera panning stops working in the visible one.
    /// </summary>
    public bool ReceivesKeyPresses => Visible;

    protected virtual bool ShowFloatingLabels => false;

    protected virtual bool ForceHideHover => throw new GodotAbstractPropertyNotOverriddenException();

    public override void _Ready()
    {
        // Take a clone of these settings so that we can allow them to change
        growthOrderLabelSettings = (LabelSettings)growthOrderLabelSettings.Duplicate();

        base._Ready();

        camera!.Connect(MicrobeCamera.SignalName.OnZoomChanged, new Callable(this, nameof(OnZoomChanged)));

        if (hexPositionEffectsContainer != null)
        {
            // This is hidden just in the Godot Editor for clarity, so always show it in the game
            hexPositionEffectsContainer.Visible = true;
            hexPositionEffectsContainer.Connect(CanvasItem.SignalName.Draw, Callable.From(DrawHexPositionEffects));
        }

        LoadHexMaterials();
        LoadScenes();
        LoadAudioStreams();

        UpdateCamera();
    }

    public override void Init(TEditor owningEditor, bool fresh)
    {
        base.Init(owningEditor, fresh);

        if (camera == null)
        {
            throw new InvalidOperationException(
                "This editor component was loaded from a save and is not fully functional");
        }

        if (fresh)
        {
            placementRotation = 0;

            ResetSymmetryButton();
        }

        UpdateSymmetryIcon();

        // For now, we never reuse editors, so it isn't worth the trouble to have code to properly clear these
        if (HoverHexes.Count > 0 || HoverModels.Count > 0 || HoverOverriddenMaterials.Count > 0)
            throw new InvalidOperationException("This editor has already been initialized (hexes not empty)");

        // Create new hover hexes. See the TODO comment in _Process
        // This seems really cluttered, there must be a better way.
        for (int i = 0; i < Constants.MAX_HOVER_HEXES; ++i)
        {
            HoverHexes.Add(CreateEditorHex());
        }

        for (int i = 0; i < Constants.MAX_SYMMETRY; ++i)
        {
            HoverModels.Add(CreatePreviewModelHolder());
        }

        // The world is reset each time, so these are gone. We throw an exception if that's not the case as that
        // indicates a programming bug
        if (PlacedHexes.Count > 0 || PlacedModels.Count > 0)
            throw new InvalidOperationException("This editor has already been initialized (placed hexes not empty)");
    }

    public override void _Process(double delta)
    {
        base._Process(delta);

        // We move all the hexes and the hover hexes to 0,0,0 so that
        // the editor is free to replace them wherever
        // TODO: it would be way better if we didn't have to do this and instead only updated
        // the hover hexes and models when there is some change to them
        foreach (var hex in HoverHexes)
        {
            hex.Position = new Vector3(0, 0, 0);
            hex.Visible = false;
        }

        foreach (var model in HoverModels)
        {
            model.Position = new Vector3(0, 0, 0);
            model.Visible = false;
        }

        // This is also highly non-optimal to update the hex locations
        // and materials all the time

        // Reset the material of hexes that have been hovered over
        foreach (var entry in HoverOverriddenMaterials)
        {
            entry.Key.MaterialOverride = entry.Value;
        }

        HoverOverriddenMaterials.Clear();

        usedHoverHex = 0;
        usedHoverModel = 0;

        if (!Visible)
            return;

        editorGrid.Position = camera!.CursorWorldPos;
        editorGrid.Visible = Editor.ShowHover && !ForceHideHover;

        camera.UpdateCameraPosition(delta, cameraFollow.GlobalPosition);

        UpdateFloatingLabelPositions();

        ResetHexAdjacencyDisplay();
    }

    public override void WritePropertiesToArchive(ISArchiveWriter writer)
    {
        writer.Write(SERIALIZATION_VERSION_BASE);
        base.WritePropertiesToArchive(writer);

        writer.Write(activeActionName);
        writer.Write(placementRotation);
        writer.Write((int)Symmetry);
        writer.WriteObjectOrNull(MovingPlacedHex);
        writer.Write(CameraPosition);
        writer.Write(CameraHeight);
    }

    public override void ReadPropertiesFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > SERIALIZATION_VERSION_HEX or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION_HEX);

        base.ReadPropertiesFromArchive(reader, reader.ReadUInt16());

        activeActionName = reader.ReadString();
        placementRotation = reader.ReadInt32();
        Symmetry = (HexEditorSymmetry)reader.ReadInt32();
        MovingPlacedHex = reader.ReadObjectOrNull<THexMove>();
        CameraPosition = reader.ReadVector3();
        CameraHeight = reader.ReadFloat();

        // A bit of a hack to make sure our camera doesn't lose its zoom level
        camera!.IsLoadedFromSave = true;
    }

    public void ResetSymmetryButton()
    {
        componentBottomLeftButtons.ResetSymmetry();
        symmetry = 0;
    }

    /// <summary>
    ///   Set tab-specific editor world object visibility
    /// </summary>
    /// <param name="shown">True if they should be visible</param>
    public virtual void SetEditorWorldTabSpecificObjectVisibility(bool shown)
    {
        SetEditorWorldGuideObjectVisibility(shown);

        if (!shown)
        {
            foreach (var hoverHex in HoverHexes)
            {
                hoverHex.Visible = false;
            }

            foreach (var hoverModel in HoverModels)
            {
                hoverModel.Visible = false;
            }
        }

        foreach (var placedHex in PlacedHexes)
        {
            placedHex.Visible = shown;
        }

        foreach (var placedModel in PlacedModels)
        {
            placedModel.Visible = shown;
        }
    }

    public virtual void SetEditorWorldGuideObjectVisibility(bool shown)
    {
        editorArrow.Visible = shown;
        editorGrid.Visible = shown;
    }

    public void UpdateCamera()
    {
        if (camera == null)
            return;

        camera.CameraHeight = CameraHeight;
        cameraFollow.Position = CameraPosition;
    }

    /// <summary>
    ///   Queues an update of the background shown in the editor
    /// </summary>
    public void UpdateBackgroundImage(Patch patch)
    {
        camera!.QueueBackground(SimulationParameters.Instance.GetBackground(patch.Background));
    }

    [RunOnKeyDown("e_primary")]
    public virtual bool PerformPrimaryAction()
    {
        if (!Visible)
            return false;

        if (MovingPlacedHex != null)
        {
            GetMouseHex(out int q, out int r);
            PerformMove(q, r);
        }
        else
        {
            if (string.IsNullOrEmpty(activeActionName))
                return true;

            PerformActiveAction();
        }

        return true;
    }

    [RunOnAxisGroup]
    [RunOnAxis(new[] { "e_pan_up", "e_pan_down" }, new[] { -1.0f, 1.0f })]
    [RunOnAxis(new[] { "e_pan_left", "e_pan_right" }, new[] { -1.0f, 1.0f })]
    public bool PanCameraWithKeys(double delta, float upDown, float leftRight)
    {
        if (!Visible)
            return false;

        if (mousePanningStart != null)
            return true;

        var movement = new Vector3(leftRight, 0, upDown);
        MoveCamera(movement.Normalized() * (float)delta * CameraHeight);
        return true;
    }

    [RunOnKey("e_pan_mouse", CallbackRequiresElapsedTime = false, OnlyUnhandled = false)]
    public bool PanCameraWithMouse(double dummy)
    {
        _ = dummy;

        // TODO: somehow this doesn't seem to experience the same bug as there is in EditorCamera3D where this needs a
        // workaround
        if (!Visible)
            return false;

        if (mousePanningStart == null)
        {
            mousePanningStart = camera!.CursorWorldPos;
        }
        else
        {
            var mousePanDirection = mousePanningStart.Value - camera!.CursorWorldPos;
            MoveCamera(mousePanDirection);
        }

        return false;
    }

    [RunOnKeyUp("e_pan_mouse", OnlyUnhandled = false, RunWhilePaused = true)]
    public bool ReleasePanCameraWithMouse()
    {
        mousePanningStart = null;
        return false;
    }

    [RunOnKeyDown("e_reset_camera")]
    public bool ResetCamera()
    {
        if (!Visible)
            return false;

        CameraPosition = new Vector3(0, 0, 0);
        UpdateCamera();

        camera!.ResetHeight();
        return true;
    }

    [RunOnKeyDown("e_rotate_right")]
    public virtual bool RotateRight()
    {
        if (!Visible)
            return false;

        placementRotation = (placementRotation + 1) % 6;
        return true;
    }

    [RunOnKeyDown("e_rotate_left")]
    public virtual bool RotateLeft()
    {
        if (!Visible)
            return false;

        --placementRotation;

        if (placementRotation < 0)
            placementRotation = 5;

        return true;
    }

    /// <summary>
    ///   Cancels the current editor action
    /// </summary>
    /// <returns>True when the input is consumed</returns>
    [RunOnKeyDown("e_cancel_current_action", Priority = 1)]
    public virtual bool CancelCurrentAction()
    {
        if (!Visible)
            return false;

        if (MovingPlacedHex != null)
        {
            OnCurrentActionCanceled();

            return true;
        }

        return false;
    }

    /// <summary>
    ///   Begin hex movement under the cursor
    /// </summary>
    [RunOnKeyDown("e_move")]
    public bool StartHexMoveAtCursor()
    {
        if (!Visible)
            return false;

        // Can't move anything while already moving one (or another pending action)
        if (MovingPlacedHex != null || CanCancelAction)
        {
            Editor.OnActionBlockedWhileMoving();
            return true;
        }

        GetMouseHex(out int q, out int r);

        var hex = GetHexAt(new Hex(q, r));

        if (hex == null)
            return true;

        StartHexMove(hex);
        return true;
    }

    public void StartHexMove(THexMove? selectedHex)
    {
        if (MovingPlacedHex != null || CanCancelAction)
        {
            // Already moving something! some code went wrong
            throw new InvalidOperationException(
                "Can't begin hex move while another in progress (or another in-progress action)");
        }

        if (selectedHex == null)
        {
            GD.PrintErr("Skipping hex move start as the target has disappeared");
            return;
        }

        MovingPlacedHex = selectedHex;

        OnMoveActionStarted();
        OnActionStatusChanged();
    }

    public void StartHexMoveWithSymmetry(IEnumerable<THexMove> selectedHexes)
    {
        // TODO: implement: https://github.com/Revolutionary-Games/Thrive/issues/3318
        throw new NotImplementedException();

        // TODO: this needs to handle the case where the enumerable is empty (as that is a possible edge case when the
        // player is slightly exploiting the hex popup menu)

        /*
        if (MovingOrganelles != null)
        {
            // Already moving something! some code went wrong
            throw new InvalidOperationException("Can't begin organelle move while another in progress");
        }
        MovingOrganelles = new List<OrganelleTemplate?>();
        foreach (var organelle in selectedOrganelles)
        {
            MovingOrganelles.Add(organelle);
            if (organelle != null)
                     editedMicrobeOrganelles.Remove(organelle);
        }

        if (MovingOrganelles.Count == 0)
        {
            MovingOrganelles = null;
            return;
        }

        // Disable undo/redo/symmetry button while moving (enabled after finishing move)
        Editor.NotifyUndoRedoStateChanged();
        Editor.NotifySymmetryAllowedStateChanged();
        */
    }

    public void RemoveHex(Hex hex)
    {
        var actions = new List<TAction>();
        int alreadyDeleted = 0;

        RunWithSymmetry(hex.Q, hex.R, (q, r, _, _) =>
        {
            var removed = TryCreateRemoveHexAtAction(new Hex(q, r), ref alreadyDeleted);

            if (removed != null)
                actions.Add(removed);
        });

        if (actions.Count < 1)
            return;

        var combinedAction = CreateCombinedAction(actions);

        EnqueueAction(combinedAction);
    }

    /// <summary>
    ///   Remove the hex under the cursor (if there is one)
    /// </summary>
    [RunOnKeyDown("e_delete")]
    public bool RemoveHexAtCursor()
    {
        // Don't react to key press when not visible
        if (!Visible)
            return false;

        GetMouseHex(out int q, out int r);

        Hex mouseHex = new Hex(q, r);

        var hex = GetHexAt(mouseHex);

        if (hex == null)
            return true;

        RemoveHex(mouseHex);
        return true;
    }

    public override bool CanFinishEditing(IEnumerable<EditorUserOverride> userOverrides)
    {
        if (!base.CanFinishEditing(userOverrides))
            return false;

        // Can't exit the editor with disconnected organelles
        if (HasIslands)
        {
            islandPopup.PopupCenteredShrink();
            return false;
        }

        return true;
    }

    public override void OnValidAction(IEnumerable<CombinableActionData> actions)
    {
        var anyPlacement = typeof(HexPlacementActionData<,>);
        var anyMove = typeof(HexMoveActionData<,>);

        foreach (var data in actions)
        {
            var type = data.GetType();
            if (type.IsAssignableToGenericType(anyPlacement) || type.IsAssignableToGenericType(anyMove))
            {
                PlayHexPlacementSound();
                break;
            }
        }
    }

    public void PlayHexPlacementSound()
    {
        GUICommon.Instance.PlayCustomSound(hexPlacementSound, 0.7f);
    }

    /// <summary>
    ///   Updates the forward pointing arrow to not overlap the edited species. Should be called on any layout change.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is public so that editors with multiple tabs can make the arrow fix itself after switching tabs
    ///   </para>
    /// </remarks>
    public void UpdateArrow(bool animateMovement = true)
    {
        var arrowPosition = CalculateEditorArrowZPosition() - Constants.EDITOR_ARROW_OFFSET;

        if (animateMovement)
        {
            var tween = CreateTween();
            tween.SetTrans(Tween.TransitionType.Expo);
            tween.SetEase(Tween.EaseType.Out);

            tween.TweenProperty(editorArrow, positionZReference, arrowPosition,
                Constants.EDITOR_ARROW_INTERPOLATE_SPEED);
        }
        else
        {
            editorArrow.Position = new Vector3(0, 0, arrowPosition);
        }
    }

    protected void UpdateVisualLightLevel(float dayLightFraction, Patch currentPatch)
    {
        var maxLightLevel = currentPatch.Biome.GetCompound(Compound.Sunlight, CompoundAmountType.Biome).Ambient;
        var templateMaxLightLevel =
            currentPatch.GetCompoundAmountForDisplay(Compound.Sunlight, CompoundAmountType.Template);

        // Currently, patches whose templates have zero sunlight can be given non-zero sunlight as an instance. But
        // nighttime shaders haven't been created for these patches (specifically the sea floor) so for now we can't
        // reduce light level in such patches without things looking bad. So we have to check the template light level
        // is non-zero too.
        if (maxLightLevel > 0.0f && templateMaxLightLevel > 0.0f)
        {
            camera!.LightLevel = dayLightFraction;
        }
        else
        {
            // Don't change lighting for patches without day/night effects
            camera!.LightLevel = 1.0f;
        }
    }

    protected MeshInstance3D CreateEditorHex()
    {
        var hex = (MeshInstance3D)hexScene.Instantiate();
        Editor.RootOfDynamicallySpawned.AddChild(hex);
        return hex;
    }

    /// <summary>
    ///   Makes sure that there are enough hover hexes for the requested number of simultaneous uses.
    /// </summary>
    /// <param name="requiredCount">The total number of hover hexes that need to be available.</param>
    protected void EnsureHoverHexes(int requiredCount)
    {
        while (HoverHexes.Count < requiredCount)
        {
            HoverHexes.Add(CreateEditorHex());
        }
    }

    protected SceneDisplayer CreatePreviewModelHolder()
    {
        var node = (SceneDisplayer)modelScene.Instantiate();
        Editor.RootOfDynamicallySpawned.AddChild(node);
        return node;
    }

    protected virtual void LoadHexMaterials()
    {
        invalidMaterial = GD.Load<Material>("res://src/microbe_stage/editor/InvalidHex.material");
        validMaterial = GD.Load<Material>("res://src/microbe_stage/editor/ValidHex.material");
        oldMaterial = GD.Load<Material>("res://src/microbe_stage/editor/OldHex.material");
        islandMaterial = GD.Load<Material>("res://src/microbe_stage/editor/IslandHex.material");
    }

    protected virtual void LoadScenes()
    {
        hexScene = GD.Load<PackedScene>("res://src/microbe_stage/editor/EditorHex.tscn");
        modelScene = GD.Load<PackedScene>("res://src/general/SceneDisplayer.tscn");
    }

    protected virtual void LoadAudioStreams()
    {
        hexPlacementSound = GD.Load<AudioStream>("res://assets/sounds/soundeffects/gui/click_place_success.ogg");
    }

    protected override bool EnqueueAction(TCombinedAction action)
    {
        if (!Editor.CheckEnoughMPForAction(Editor.WhatWouldActionsCost(action.Data)))
            return false;

        if (CanCancelAction)
        {
            if (!DoesActionEndInProgressAction(action))
            {
                // Play sound
                Editor.OnActionBlockedWhileMoving();
                return false;
            }

            OnPendingActionWillSucceed();
        }

        Editor.EnqueueAction(action);
        Editor.OnValidAction(action.Data);
        UpdateSymmetryButton();
        return true;
    }

    protected virtual TCombinedAction CreateCombinedAction(IEnumerable<EditorAction> actions)
    {
        return (TCombinedAction)new CombinedEditorAction(actions);
    }

    protected override void OnActionStatusChanged()
    {
        base.OnActionStatusChanged();

        // TODO: change this to go through the editor object for consistency
        UpdateSymmetryButton();
    }

    protected void OnSymmetryPressed()
    {
        if (symmetry == HexEditorSymmetry.SixWaySymmetry)
        {
            ResetSymmetryButton();
        }
        else if (symmetry == HexEditorSymmetry.None)
        {
            symmetry = HexEditorSymmetry.XAxisSymmetry;
        }
        else if (symmetry == HexEditorSymmetry.XAxisSymmetry)
        {
            symmetry = HexEditorSymmetry.FourWaySymmetry;
        }
        else if (symmetry == HexEditorSymmetry.FourWaySymmetry)
        {
            symmetry = HexEditorSymmetry.SixWaySymmetry;
        }

        Symmetry = symmetry;
        UpdateSymmetryIcon();
    }

    /// <summary>
    ///   Called once when the mouse enters the background.
    /// </summary>
    protected void OnHexEditorMouseEntered()
    {
        if (!Visible)
            return;

        Editor.ShowHover = true;
        UpdateMutationPointsBar();
    }

    /// <summary>
    ///   Called when the mouse is no longer hovering the background.
    /// </summary>
    protected void OnHexEditorMouseExited()
    {
        Editor.ShowHover = false;
        UpdateMutationPointsBar();
    }

    /// <summary>
    ///   To get MouseEnter/Exit the CellEditor needs MouseFilter != Ignore.
    ///   Controls with MouseFilter != Ignore always handle mouse events.
    ///   So to get MouseClicks via the normal InputManager, this must be forwarded.
    ///   This is needed to respect the current Key Settings.
    /// </summary>
    /// <param name="inputEvent">The event the user fired</param>
    protected void OnHexEditorGuiInput(InputEvent inputEvent)
    {
        if (!Editor.ShowHover)
            return;

        InputManager.ForwardInput(inputEvent);
    }

    /// <summary>
    ///   Returns the hex position the mouse is over
    /// </summary>
    protected void GetMouseHex(out int q, out int r)
    {
        // Get the position of the cursor in the plane that the microbes is floating in
        var cursorPos = camera!.CursorWorldPos;

        // Convert to the hex the cursor is currently located over.
        var hex = Hex.CartesianToAxial(cursorPos);

        q = hex.Q;
        r = hex.R;
    }

    /// <summary>
    ///   Runs the given callback for all symmetry positions and rotations
    /// </summary>
    /// <param name="q">The base q</param>
    /// <param name="r">The base r value of the coordinate</param>
    /// <param name="callback">
    ///   The callback that is called based on symmetry, parameters are: q, r, rotation, isMain
    /// </param>
    /// <param name="overrideSymmetry">If set, overrides the current symmetry</param>
    protected void RunWithSymmetry(int q, int r, Action<int, int, int, bool> callback,
        HexEditorSymmetry? overrideSymmetry = null)
    {
        overrideSymmetry ??= Symmetry;

        switch (overrideSymmetry)
        {
            case HexEditorSymmetry.None:
            {
                callback(q, r, placementRotation, true);
                break;
            }

            case HexEditorSymmetry.XAxisSymmetry:
            {
                callback(q, r, placementRotation, true);

                if (q != -1 * q || r != r + q)
                {
                    callback(-1 * q, r + q, 6 + (-1 * placementRotation), false);
                }

                break;
            }

            case HexEditorSymmetry.FourWaySymmetry:
            {
                callback(q, r, placementRotation, true);

                if (q != -1 * q || r != r + q)
                {
                    callback(-1 * q, r + q, 6 + (-1 * placementRotation), false);
                    callback(-1 * q, -1 * r, (placementRotation + 3) % 6, false);
                    callback(q, -1 * (r + q), 9 + (-1 * placementRotation) % 6, false);
                }
                else
                {
                    callback(-1 * q, -1 * r, (placementRotation + 3) % 6, false);
                }

                break;
            }

            case HexEditorSymmetry.SixWaySymmetry:
            {
                callback(q, r, placementRotation, true);
                callback(-1 * r, r + q, (placementRotation + 1) % 6, false);
                callback(-1 * (r + q), q, (placementRotation + 2) % 6, false);
                callback(-1 * q, -1 * r, (placementRotation + 3) % 6, false);
                callback(r, -1 * (r + q), (placementRotation + 4) % 6, false);
                callback(r + q, -1 * q, (placementRotation + 5) % 6, false);
                break;
            }
        }
    }

    protected override void OnCurrentActionCanceled()
    {
        base.OnCurrentActionCanceled();

        // TODO: switch to this going through the editor
        UpdateSymmetryButton();
    }

    protected virtual void OnPendingActionWillSucceed()
    {
        MovingPlacedHex = null;

        // Move succeeded; Update the cancel button visibility, so it is not hidden because the move has completed
        OnActionStatusChanged();
    }

    /// <summary>
    ///   Handles positioning hover hexes at the coordinates to show what is about to be places. Handles conflicts with
    ///   already placed hexes. <see cref="isPlacementProbablyValid"/> should be set to an initial good value before
    ///   calling this.
    /// </summary>
    /// <param name="q">Q coordinate</param>
    /// <param name="r">R coordinate</param>
    /// <param name="toBePlacedHexes">
    ///   List of hexes to show at the coordinates, need to have at least one to do anything useful
    /// </param>
    /// <param name="canPlace">
    ///   True if the editor logic thinks this is a valid placement (selects material for used hover hexes)
    /// </param>
    /// <param name="hadDuplicate">Set to true if an already placed hex was conflicted with</param>
    protected void RenderHoveredHex(int q, int r, IEnumerable<Hex> toBePlacedHexes, bool canPlace,
        out bool hadDuplicate)
    {
        hadDuplicate = false;

        foreach (var hex in toBePlacedHexes)
        {
            int posQ = hex.Q + q;
            int posR = hex.R + r;

            var pos = Hex.AxialToCartesian(new Hex(posQ, posR));

            bool duplicate = false;

            // Skip if there is a placed organelle here already
            foreach (var placed in PlacedHexes)
            {
                if ((pos - placed.Position).LengthSquared() < 0.001f)
                {
                    duplicate = true;

                    if (!canPlace)
                    {
                        // This check is here so that if there are multiple hover hexes overlapping this hex, then
                        // we do actually remember the original material
                        if (!HoverOverriddenMaterials.ContainsKey(placed))
                        {
                            // Store the material to put it back later
                            HoverOverriddenMaterials[placed] = placed.MaterialOverride;
                        }

                        // Mark as invalid
                        placed.MaterialOverride = GetInvalidOverlapMaterial(HoverOverriddenMaterials[placed]);

                        hadDuplicate = true;
                    }

                    break;
                }
            }

            // Or if there is already a hover hex at this position
            for (int i = 0; i < usedHoverHex; ++i)
            {
                if ((pos - HoverHexes[i].Position).LengthSquared() < 0.001f)
                {
                    duplicate = true;
                    break;
                }
            }

            if (duplicate)
                continue;

            EnsureHoverHexes(usedHoverHex + 1);
            var hoverHex = HoverHexes[usedHoverHex++];

            hoverHex.Position = pos;
            hoverHex.Visible = true;

            hoverHex.MaterialOverride = GetHoverHexMaterial(canPlace);
        }
    }

    /// <summary>
    ///   Selects the material for a hover preview hex before it is displayed.
    /// </summary>
    protected virtual Material GetHoverHexMaterial(bool canPlace)
    {
        return canPlace ? validMaterial : invalidMaterial;
    }

    /// <summary>
    ///   Selects the invalid material for an overlapped placed hex, given its original material.
    /// </summary>
    protected virtual Material GetInvalidOverlapMaterial(Material originalMaterial)
    {
        return invalidMaterial;
    }

    /// <summary>
    ///   Updates placed hexes, optionally customising each material during the same pass.
    /// </summary>
    /// <param name="hexes">Items and their local hexes to display</param>
    /// <param name="islands">Base positions to mark as disconnected</param>
    /// <param name="forceHide">Whether to hide all placed hexes</param>
    /// <param name="customiseMaterial">
    ///   Receives the absolute hex position and default material, and returns the material to apply
    /// </param>
    protected void UpdateAlreadyPlacedHexes(
        IEnumerable<(Hex BasePosition, IReadOnlyList<Hex> Hexes, bool PlacedThisSession)> hexes, List<Hex> islands,
        bool forceHide = false, Func<Hex, Material, Material>? customiseMaterial = null)
    {
        int nextFreeHex = 0;

        foreach (var (position, itemHexes, placedThisSession) in hexes)
        {
            foreach (var hex in itemHexes)
            {
                var pos = Hex.AxialToCartesian(hex + position);

                if (nextFreeHex >= PlacedHexes.Count)
                {
                    // New hex needed
                    PlacedHexes.Add(CreateEditorHex());
                }

                var hexNode = PlacedHexes[nextFreeHex++];

                Material material;
                if (islands.Contains(position))
                {
                    material = islandMaterial;
                }
                else if (placedThisSession)
                {
                    material = validMaterial;
                }
                else
                {
                    material = oldMaterial;
                }

                hexNode.MaterialOverride = customiseMaterial?.Invoke(hex + position, material) ?? material;

                // As we set the correct material, we don't need to remember to restore it any more
                HoverOverriddenMaterials.Remove(hexNode);

                hexNode.Position = pos;

                hexNode.Visible = !forceHide;
            }
        }

        // Delete excess entities
        while (nextFreeHex < PlacedHexes.Count)
        {
            var excessHex = PlacedHexes[PlacedHexes.Count - 1];

            // The hex is being deleted, so its hover material doesn't need restoring any more
            HoverOverriddenMaterials.Remove(excessHex);

            excessHex.DetachAndQueueFree();
            PlacedHexes.RemoveAt(PlacedHexes.Count - 1);
        }
    }

    /// <summary>
    ///   Font configuration for floating labels in the editor.
    /// </summary>
    /// <param name="colour">Colour of the font</param>
    protected virtual LabelSettings GetFloatingLabelSettings(Color colour)
    {
        if (colour == Colors.White)
            return growthOrderLabelSettings;

        // Otherwise we need to generate a new label settings to apply a colour
        if (growthOrderLabelsByColour.TryGetValue(colour, out var customizedColour))
            return customizedColour;

        customizedColour = (LabelSettings)growthOrderLabelSettings.Duplicate();
        customizedColour.FontColor = colour;
        growthOrderLabelsByColour.Add(colour, customizedColour);

        return customizedColour;
    }

    /// <summary>
    ///   Updates floating labels which can be used by inheriting classes for arbitrary purposes (like growth order)
    /// </summary>
    protected void UpdateFloatingLabelConfiguration(
        IEnumerable<(Vector3 TargetPosition, string Text, Color TextColor)> labels)
    {
        // Setup tracking for what gets used
        foreach (var label in createdFloatingLabels)
        {
            label.Active = false;
        }

        int currentLabelId = 0;

        foreach (var label in labels)
        {
            FloatingLabel graphicalLabel;

            if (currentLabelId >= createdFloatingLabels.Count)
            {
                graphicalLabel = new FloatingLabel();
                floatingLabelContainer.AddChild(graphicalLabel);
                createdFloatingLabels.Add(graphicalLabel);
            }
            else
            {
                graphicalLabel = createdFloatingLabels[currentLabelId];
            }

            graphicalLabel.Active = true;
            graphicalLabel.Visible = true;

            graphicalLabel.TargetPosition = label.TargetPosition;
            graphicalLabel.Text = label.Text;
            graphicalLabel.LabelSettings = GetFloatingLabelSettings(label.TextColor);

            ++currentLabelId;
        }

        // Hide unused labels
        for (int i = currentLabelId; i < createdFloatingLabels.Count; ++i)
        {
            createdFloatingLabels[i].Visible = false;
        }

        UpdateFloatingLabelPositions();
    }

    protected virtual void PerformActiveAction()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual bool DoesActionEndInProgressAction(TCombinedAction action)
    {
        // Allow only move actions with an in-progress move
        return action.Data.Any(d => d is HexMoveActionData<THexMove, TContext>);
    }

    /// <summary>
    ///   Checks if the target position is valid to place hex.
    /// </summary>
    /// <param name="position">Position to check</param>
    /// <param name="rotation">
    ///   The rotation to check for the hex (only makes sense when placing a group of hexes)
    /// </param>
    /// <param name="hex">The move data to try to move to the position</param>
    /// <returns>True if valid</returns>
    protected virtual bool IsMoveTargetValid(Hex position, int rotation, THexMove hex)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual void OnMoveActionStarted()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual void PerformMove(int q, int r)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual THexMove? GetHexAt(Hex position)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual TAction? TryCreateRemoveHexAtAction(Hex location, ref int alreadyDeleted)
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected virtual float CalculateEditorArrowZPosition()
    {
        throw new GodotAbstractMethodNotOverriddenException();
    }

    protected void UpdateSymmetryButton()
    {
        componentBottomLeftButtons.SymmetryEnabled = !CanCancelAction;
    }

    protected void ResetHexAdjacencyDisplay()
    {
        if (hexPositionEffectsContainer == null)
            return;

        bool reset = false;

        foreach (var element in hexDrawList)
        {
            if (element.Used)
            {
                reset = true;
                element.Used = false;
            }
        }

        if (reset)
            hexPositionEffectsContainer.QueueRedraw();
    }

    protected void DisplayHexAdjacencyEffect(Hex targetHex, Hex sourceHex, string text, Color arrowColour)
    {
        if (hexPositionEffectsContainer == null)
        {
            GD.PrintErr("Hex position effects container is null so draw request is being ignored");
            return;
        }

        bool alreadyHandled = false;

        foreach (var existing in hexDrawList)
        {
            if (!existing.Used)
            {
                alreadyHandled = true;

                existing.Update(targetHex, sourceHex, text, arrowColour);
                break;
            }
        }

        if (!alreadyHandled)
        {
            hexDrawList.Add(new HexAdjacencyDrawElement(targetHex, sourceHex, text, arrowColour) { Used = true });
        }

        hexPositionEffectsContainer.QueueRedraw();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            positionZReference.Dispose();

            // Let go of customized label settings.
            // This seems to sometimes be null in unit tests.
            if (growthOrderLabelSettings != null!)
            {
                growthOrderLabelSettings.Dispose();
                foreach (var customized in growthOrderLabelsByColour.Values)
                {
                    customized.Dispose();
                }
            }

            growthOrderLabelsByColour.Clear();
        }

        base.Dispose(disposing);
    }

    private void UpdateFloatingLabelPositions()
    {
        if (!ShowFloatingLabels)
        {
            floatingLabelContainer.Visible = false;
            return;
        }

        floatingLabelContainer.Visible = true;

        int count = createdFloatingLabels.Count;
        for (int i = 0; i < count; ++i)
        {
            var label = createdFloatingLabels[i];

            if (!label.Active)
                continue;

            label.Visible = true;
            label.Position = camera!.UnprojectPosition(label.TargetPosition);
        }
    }

    private void DrawHexPositionEffects()
    {
        if (hexPositionEffectsContainer == null)
            return;

        const int arrowWidth = 3;
        const float arrowHandLength = 11.0f;
        const float arrowHandAngle = (float)Math.PI / 4;
        const int textSize = 20;

        foreach (var element in hexDrawList)
        {
            if (!element.Used)
                continue;

            var position1 = camera!.UnprojectPosition(Hex.AxialToCartesian(element.SourceHex));

            // Draw lines where those are set
            if (element.SourceHex != element.TargetHex)
            {
                var position2 = camera!.UnprojectPosition(Hex.AxialToCartesian(element.TargetHex));
                hexPositionEffectsContainer.DrawLine(position1, position2, element.ArrowColour, arrowWidth, true);

                // Draw the arrow hands
                var direction = (position2 - position1).Normalized();
                var backwards = -direction;

                var arrowTip = position2 + backwards * (arrowWidth / 2.2f);

                var arrowHand1 = arrowTip + backwards.Rotated(arrowHandAngle) * arrowHandLength;
                var arrowHand2 = arrowTip + backwards.Rotated(-arrowHandAngle) * arrowHandLength;

                hexPositionEffectsContainer.DrawLine(arrowTip, arrowHand1, element.ArrowColour, arrowWidth, true);
                hexPositionEffectsContainer.DrawLine(arrowTip, arrowHand2, element.ArrowColour, arrowWidth, true);
            }

            // Draw text if set
            if (!string.IsNullOrEmpty(element.Text))
            {
                // Offset the horizontal position so that it matches the centre of the position
                var textWidth = hexEffectFont.GetStringSize(element.Text, HorizontalAlignment.Left, -1, textSize);

                // The Y-position seems trickier. Might need to get like the font baseline here or something, but this
                // math works well enough
                textWidth.Y = -textWidth.Y * 0.5f;

                hexPositionEffectsContainer.DrawString(hexEffectFont, position1 - textWidth * 0.5f,
                    element.Text, HorizontalAlignment.Left, -1, textSize);
            }
        }
    }

    /// <summary>
    ///   Moves the camera in a direction (note that height (y-axis) should not be used)
    /// </summary>
    /// <param name="vector">The direction to move the camera</param>
    private void MoveCamera(Vector3 vector)
    {
        CameraPosition += vector;
    }

    private void OnZoomChanged(float zoom)
    {
        // The camera is shared between hex editor tabs. Only the active tab should remember its changes.
        if (Visible)
            CameraHeight = zoom;
    }

    // TODO: make this method trigger automatically on Symmetry assignment
    private void UpdateSymmetryIcon()
    {
        componentBottomLeftButtons.SetSymmetry(symmetry);
    }

    /// <summary>
    ///   A simple label displaying any arbitrary info, e.g. growth order
    /// </summary>
    protected partial class FloatingLabel : Label
    {
        public bool Active { get; set; } = true;

        public Vector3 TargetPosition { get; set; }
    }

    private class HexAdjacencyDrawElement(Hex targetHex, Hex sourceHex, string text, Color arrowColour)
    {
        public Hex TargetHex { get; set; } = targetHex;
        public Hex SourceHex { get; set; } = sourceHex;
        public string Text { get; set; } = text;
        public Color ArrowColour { get; set; } = arrowColour;

        public bool Used { get; set; }

        public void Update(Hex to, Hex from, string text, Color color)
        {
            Used = true;
            TargetHex = to;
            SourceHex = from;
            Text = text;
            ArrowColour = color;
        }
    }
}
