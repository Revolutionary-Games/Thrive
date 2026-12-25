namespace Systems;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using Arch.Buffer;
using Arch.Core;
using Arch.Core.Extensions;
using Arch.System;
using Components;
using Godot;
using Xoshiro.PRNG32;
using World = Arch.Core.World;

/// <summary>
///   Handles starting pulling in <see cref="Engulfable"/> to <see cref="Engulfer"/> entities and also expelling
///   things engulfers don't want to eat. Handles the endosome graphics as well.
/// </summary>
/// <remarks>
///   <para>
///     In an optimal ECS design this would be a much more general system, but due to being ported from the old
///     microbe code, this is heavily dependent on microbes being the engulfers. If this was done with a brand-new
///     design, this code wouldn't be this good to have so many assumptions about the types of engulfers.
///   </para>
/// </remarks>
[WritesToComponent(typeof(Engulfable))]
[WritesToComponent(typeof(Physics))]
[WritesToComponent(typeof(RenderPriorityOverride))]
[WritesToComponent(typeof(CompoundAbsorber))]
[WritesToComponent(typeof(UnneededCompoundVenter))]
[WritesToComponent(typeof(SpatialInstance))]
[WritesToComponent(typeof(AttachedToEntity))]
[WritesToComponent(typeof(MicrobeColony))]
[WritesToComponent(typeof(MicrobeAI))]
[WritesToComponent(typeof(TemporaryEndosymbiontInfo))]
[WritesToComponent(typeof(DamageCooldown))]
[WritesToComponent(typeof(TimedLife))]
[WritesToComponent(typeof(StrainAffected))]
[WritesToComponent(typeof(MulticellularGrowth))]
[ReadsComponent(typeof(CollisionManagement))]
[ReadsComponent(typeof(MicrobePhysicsExtraData))]
[ReadsComponent(typeof(OrganelleContainer))]
[ReadsComponent(typeof(MicrobeEventCallbacks))]
[ReadsComponent(typeof(WorldPosition))]
[ReadsComponent(typeof(EntityRadiusInfo))]
[ReadsComponent(typeof(SpeciesMember))]
[ReadsComponent(typeof(EntityMaterial))]
[ReadsComponent(typeof(MicrobeColonyMember))]
[RunsAfter(typeof(ColonyCompoundDistributionSystem))]
[RunsAfter(typeof(PilusDamageSystem))]
[RunsAfter(typeof(MicrobeVisualsSystem))]
[RunsBefore(typeof(SpatialAttachSystem))]
[RunsBefore(typeof(MulticellularGrowthSystem))]
[RuntimeCost(10)]
[RunsOnMainThread]
public partial class EngulfingSystem : BaseSystem<World, float>
{
    /// <summary>
    ///   Cache to re-use bulk transport animation objects
    /// </summary>
    private static readonly Queue<Engulfable.BulkTransportAnimation> UnusedTransportAnimations = new();

#pragma warning disable CA2213
    private readonly PackedScene endosomeScene;
#pragma warning restore CA2213

    private readonly IWorldSimulation worldSimulation;
    private readonly ISpawnSystem spawnSystem;

    private readonly XoShiRo128plus random = new();

    /// <summary>
    ///   Holds <see cref="Endosome"/> graphics instances. The second level dictionary maps from the engulfed
    ///   entity to the endosome that is placed on it to visually show it being engulfed.
    /// </summary>
    private readonly Dictionary<Entity, Dictionary<Entity, Endosome>> entityEngulfingEndosomeGraphics = new();

    // Temporary variables to handle deleting unused endosome graphics without temporary lists
    private readonly List<Entity> usedTopLevelEngulfers = new();
    private readonly List<Entity> topLevelEngulfersToDelete = new();
    private readonly List<KeyValuePair<Entity, Entity>> usedEngulfedObjects = new();
    private readonly List<KeyValuePair<Entity, Entity>> engulfedObjectsToDelete = new();

    /// <summary>
    ///   Used to avoid a temporary list allocation
    /// </summary>
    private readonly List<Entity> tempEntitiesToEject = new();

    /// <summary>
    ///   Used to keep track of entities that just began to be engulfed. Transport animation and other operations
    ///   are skipped on these for one update to avoid a problem where the attached component is not created yet.
    /// </summary>
    private readonly HashSet<Entity> beginningEngulfedObjects = new();

    // TODO: caching for Endosome scenes (will need to report as intentionally orphaned nodes)

    /// <summary>
    ///   Temporary storage for some expelled object expire time calculations, used to avoid allocating an extra
    ///   list per update.
    /// </summary>
    private readonly List<KeyValuePair<Entity, float>> tempWorkSpaceForTimeReduction = new();

    private GameWorld? gameWorld;

    private bool endosomeDebugAlreadyPrinted;

    public EngulfingSystem(IWorldSimulation worldSimulation, ISpawnSystem spawnSystem, World world) :
        base(world)
    {
        this.worldSimulation = worldSimulation;
        this.spawnSystem = spawnSystem;
        endosomeScene = GD.Load<PackedScene>("res://src/microbe_stage/Endosome.tscn");
    }

    public static bool AddAlreadyEngulfedObject(ref Engulfer engulfer, in Entity engulferEntity,
        ref Engulfable engulfable, in Entity engulfableEntity)
    {
        if (!IngestEngulfableFromOtherEntity(ref engulfer, engulferEntity, ref engulfable, engulfableEntity))
        {
            GD.PrintErr("Failed to add already engulfed object to another engulfer");
            return false;
        }

        return true;
    }

    public void SetWorld(GameWorld world)
    {
        gameWorld = world;
    }

    /// <summary>
    ///   Eject all engulfables of a destroyed entity (if it is an engulfer). Or if the entity is an engulfable
    ///   force-eject if from an engulfer if it is inside any.
    /// </summary>
    public void OnEntityDestroyed(in Entity entity)
    {
        if (entity.Has<Engulfable>())
        {
            ref var engulfable = ref entity.Get<Engulfable>();

            if (engulfable.HostileEngulfer.IsAliveAndHas<Engulfer>())
            {
                // Force eject from the engulfer
                ForceEjectSingleEngulfable(ref engulfable.HostileEngulfer.Get<Engulfer>(),
                    engulfable.HostileEngulfer, entity);
            }
        }

        if (!entity.Has<Engulfer>())
            return;

        EjectEngulfablesOnDeath(entity);
    }

    public override void BeforeUpdate(in float delta)
    {
        if (gameWorld == null)
            throw new InvalidOperationException("GameWorld not set");
    }

    public override void AfterUpdate(in float delta)
    {
        beginningEngulfedObjects.Clear();

        // Delete unused endosome graphics. First, mark unused things
        foreach (var entry in entityEngulfingEndosomeGraphics)
        {
            // This cannot use a basic .Contains call here as that would allocate a lot of memory as this runs
            // a bunch on each game update
            bool contains = false;

            int topLevelCount = usedTopLevelEngulfers.Count;

            for (int i = 0; i < topLevelCount; ++i)
            {
                if (usedTopLevelEngulfers[i] == entry.Key)
                {
                    contains = true;
                    break;
                }
            }

            if (!contains)
            {
                topLevelEngulfersToDelete.Add(entry.Key);
                continue;
            }

            foreach (var childEntry in entry.Value)
            {
                var key = new KeyValuePair<Entity, Entity>(entry.Key, childEntry.Key);

                int usedEngulfedCount = usedEngulfedObjects.Count;

                contains = false;

                for (int i = 0; i < usedEngulfedCount; ++i)
                {
                    var usedEngulfedObject = usedEngulfedObjects[i];

                    // There's no normal compare operator available (which is why this memberwise comparison is
                    // needed), so this may have been what caused the .Contains calls to blow up the memory here
                    if (usedEngulfedObject.Key == key.Key && usedEngulfedObject.Value == key.Value)
                    {
                        contains = true;
                        break;
                    }
                }

                if (!contains)
                {
                    engulfedObjectsToDelete.Add(key);
                }
            }
        }

        usedTopLevelEngulfers.Clear();
        usedEngulfedObjects.Clear();

        // Then delete them
        foreach (var toDelete in topLevelEngulfersToDelete)
        {
            // Delete this entire top-level entry
            var data = entityEngulfingEndosomeGraphics[toDelete];

            foreach (var endosome in data.Values)
            {
                DeleteEndosome(endosome);
            }

            entityEngulfingEndosomeGraphics.Remove(toDelete);
        }

        // Single child object deletions instead of top level deletions
        foreach (var toDelete in engulfedObjectsToDelete)
        {
            var container = entityEngulfingEndosomeGraphics[toDelete.Key];

            if (container.TryGetValue(toDelete.Value, out var endosome))
            {
                if (!container.Remove(toDelete.Value))
                    GD.PrintErr("Failed to remove endosome from entity list it was just deleted from");

                DeleteEndosome(endosome);
            }
            else
            {
                GD.PrintErr("Failed to get endosome to delete");
            }
        }

        topLevelEngulfersToDelete.Clear();
        engulfedObjectsToDelete.Clear();
    }

    internal bool CheckStartEngulfingOnCandidate(ref CellProperties cellProperties,
        ref Engulfer engulfer, ref SpeciesMember speciesMember, in Entity entity, in Entity engulfable)
    {
        var engulfCheckResult = cellProperties.CanEngulfObject(ref speciesMember, ref engulfer, engulfable);

        if (!engulfable.Has<Engulfable>())
        {
            GD.PrintErr("Cannot start engulfing entity that passed engulf check as it is missing " +
                "engulfable component");
            return false;
        }

        if (engulfCheckResult == EngulfCheckResult.Ok)
        {
            // TODO: add some way for this to detect delay-added components so that this can't conflict with the
            // binding system
            lock (AttachedToEntityHelpers.EntityAttachRelationshipModifyLock)
            {
                ref var engulfableComponent = ref engulfable.Get<Engulfable>();

                if (engulfableComponent.PhagocytosisStep != PhagocytosisPhase.None)
                {
                    throw new InvalidOperationException(
                        "Detected something that is currently engulfed as being engulfable");
                }

                return IngestEngulfable(ref engulfer, ref cellProperties, entity, ref engulfableComponent,
                    engulfable);
            }
        }

        if (engulfCheckResult == EngulfCheckResult.IngestedMatterFull)
        {
            if (entity.Has<MicrobeEventCallbacks>())
            {
                ref var callbacks = ref entity.Get<MicrobeEventCallbacks>();

                callbacks.OnEngulfmentStorageFull?.Invoke(entity);

                entity.SendNoticeIfPossible(() =>
                    new SimpleHUDMessage(Localization.Translate("NOTICE_ENGULF_STORAGE_FULL")));
            }
        }
        else if (engulfCheckResult == EngulfCheckResult.TargetTooBig)
        {
            if (entity.Has<MicrobeEventCallbacks>())
            {
                entity.SendNoticeIfPossible(() =>
                    new SimpleHUDMessage(Localization.Translate("NOTICE_ENGULF_SIZE_TOO_SMALL")));
            }
        }

        return false;
    }

    /// <summary>
    ///   Ingestion variant for taking an object that is engulfed by a different engulfer and adding it to this
    ///   engulfer. Needs to match the core operations in the fresh-ingest variant otherwise things will go very
    ///   wrong.
    /// </summary>
    /// <returns>True on success</returns>
    private static bool IngestEngulfableFromOtherEntity(ref Engulfer engulfer, in Entity engulferEntity,
        ref Engulfable engulfable, in Entity targetEntity, float animationSpeed = 3)
    {
        if (!targetEntity.IsAliveAndHas<AttachedToEntity>())
        {
            GD.PrintErr($"Engulfable to move to different engulfer doesn't have {nameof(AttachedToEntity)} component");
            return false;
        }

        if (!engulferEntity.Has<CellProperties>())
        {
            GD.PrintErr("This ingest engulfable from other only works on cell type engulfers");
            return false;
        }

        ref var engulferCellProperties = ref engulferEntity.Get<CellProperties>();

        if (engulferCellProperties.CreatedMembrane == null)
        {
            GD.PrintErr("Failing to take over another engulfable as membrane is not generated yet");
            return false;
        }

        ref var targetSpatial = ref targetEntity.Get<SpatialInstance>();

        if (!CalculateEngulfableRadius(targetEntity, out var targetRadius))
        {
            GD.PrintErr("Failed to calculate engulfable radius of an engulfable to be moved to us");
            return false;
        }

        if (engulfable.PhagocytosisStep == PhagocytosisPhase.None)
        {
            GD.Print("Taking over an engulfable that is not in engulfed state, this is probably going " +
                "to do something wrong");
        }

        float radius = engulferCellProperties.CreatedMembrane.EncompassingCircleRadius;

        if (engulferCellProperties.IsBacteria)
            radius *= Constants.BACTERIA_CELL_SCALE;

        // TODO: check that the positioning and animating make sense here, it should as this is only used for
        // recursively engulfed objects that should already be inside the engulfer, but re-checking this
        // functionality after the ECS conversion would be good.
        ref var targetEntityPosition = ref targetEntity.Get<WorldPosition>();
        ref var engulferPosition = ref engulferEntity.Get<WorldPosition>();

        AddEngulfableToEngulferDataList(ref engulfer, engulferEntity, ref engulfable, targetEntity);

        // Additional compounds have already been set by the original ingestion action

        var engulfableFinalPosition = CalculateEngulfableTargetPosition(ref engulferCellProperties,
            ref engulferPosition, radius, ref targetEntityPosition, ref targetSpatial, targetEntity, targetRadius,
            new XoShiRo128plus(), out var relativePosition, out var boundingBoxSize);

        Vector3 originalScale;

        if (engulfable.OriginalScale != Vector3.Zero)
        {
            originalScale = engulfable.OriginalScale;
        }
        else
        {
            GD.PrintErr("Engulfable moved between engulfers has no original scale stored");

#if DEBUG
            if (Debugger.IsAttached)
                Debugger.Break();
#endif

            originalScale = Vector3.One;
        }

        CreateEngulfableTransport(ref engulfable, engulfableFinalPosition, originalScale, boundingBoxSize);

        var initialEndosomeScale = CalculateInitialEndosomeScale();

        // If the other body is already attached this needs to handle that correctly

        var attached = AdjustExistingAttachedComponentForEngulfed(engulferEntity, ref targetEntityPosition,
            targetEntity, relativePosition);

        StartBulkTransport(ref engulfable, ref attached, animationSpeed, initialEndosomeScale);

        // Update render priority in this special case (normal case goes through OnBecomeEngulfed)
        if (targetEntity.Has<RenderPriorityOverride>() && engulferEntity.Has<RenderPriorityOverride>())
        {
            var engulferPriority = engulferEntity.Get<RenderPriorityOverride>().RenderPriority;

            ref var renderPriority = ref targetEntity.Get<RenderPriorityOverride>();

            // Make the render priority of our organelles be on top of the highest possible render priority
            // of the hostile engulfer's organelles
            renderPriority.RenderPriority = engulferPriority + Constants.HEX_MAX_RENDER_PRIORITY + 2;
            renderPriority.RenderPriorityApplied = false;

            // The above doesn't take recursive engulfing into account, but that's probably fine enough in this case
        }

        // Physics should be already handled

        return true;
    }

    private static bool CalculateEngulfableRadius(in Entity targetEntity, out float targetRadius)
    {
        targetRadius = 1;

        if (targetEntity.Has<CellProperties>())
        {
            ref var targetCellProperties = ref targetEntity.Get<CellProperties>();

            // Skip for now if the target membrane is not ready
            if (targetCellProperties.CreatedMembrane == null)
                return false;

            targetRadius = targetCellProperties.CreatedMembrane.EncompassingCircleRadius;

            if (targetCellProperties.IsBacteria)
                targetRadius *= Constants.BACTERIA_CELL_SCALE;
        }
        else if (targetEntity.Has<EntityRadiusInfo>())
        {
            targetRadius = targetEntity.Get<EntityRadiusInfo>().Radius;
        }
        else
        {
            GD.PrintErr("Unknown radius of engulfed object, won't know how far in it needs to be pulled");
        }

        return true;
    }

    private static void AddEngulfableToEngulferDataList(ref Engulfer engulfer, Entity engulferEntity,
        ref Engulfable engulfable, Entity targetEntity)
    {
        engulfable.HostileEngulfer = engulferEntity;
        engulfable.PhagocytosisStep = PhagocytosisPhase.Ingestion;

        engulfer.EngulfedObjects ??= new List<Entity>();
        engulfer.EngulfedObjects.Add(targetEntity);

        // Update used engulfing space, this will be re-calculated by the digestion system (as used space changes
        // as digestion progresses)
        engulfer.UsedEngulfingCapacity += engulfable.AdjustedEngulfSize;
    }

    private static Vector3 CalculateEngulfableTargetPosition(ref CellProperties engulferCellProperties,
        ref WorldPosition engulferPosition, float radius, ref WorldPosition targetEntityPosition,
        ref SpatialInstance targetSpatial, Entity targetEntity, float targetRadius, Random random,
        out Vector3 relativePosition, out Vector3 boundingBoxSize)
    {
        // Below is for figuring out where to place the object attempted to be engulfed inside the cytoplasm,
        // calculated accordingly to hopefully minimize any part of the object sticking out the membrane.
        // Note: extremely long and thin objects might still stick out

        var targetRadiusNormalized = Math.Clamp(targetRadius / radius, 0.0f, 1.0f);

        // This needs to convert the relative vector from world space to engulfer local space as this is used
        // as the attached component position, so it is applied relative to the engulfer and its rotation
        relativePosition =
            engulferPosition.Rotation.Inverse() * (targetEntityPosition.Position - engulferPosition.Position);

        var nearestPointOfMembraneToTarget =
            engulferCellProperties.CreatedMembrane!.GetVectorTowardsNearestPointOfMembrane(relativePosition.X,
                relativePosition.Z);

        // The point nearest to the membrane calculation doesn't take being bacteria into account
        if (engulferCellProperties.IsBacteria)
            nearestPointOfMembraneToTarget *= Constants.BACTERIA_CELL_SCALE;

        // From the calculated nearest point of membrane above we then linearly interpolate it by the engulfed's
        // normalized radius to this cell's center in order to "shrink" the point relative to this cell's origin.
        // This will then act as a "maximum extent/edge" that qualifies as the interior of the engulfer's membrane
        var viableStoringAreaEdge =
            nearestPointOfMembraneToTarget.Lerp(Vector3.Zero, targetRadiusNormalized);

        // Get the final storing position by taking a value between this cell's center and the storing area edge.
        // This would lessen the possibility of engulfed things getting bunched up in the same position.
        var ingestionPoint = new Vector3(random.Next(0.0f, viableStoringAreaEdge.X),
            engulferPosition.Position.Y,
            random.Next(0.0f, viableStoringAreaEdge.Z));

        boundingBoxSize = Vector3.One;

        if (targetSpatial.GraphicalInstance != null)
        {
            var geometryInstance = targetSpatial.GraphicalInstance as GeometryInstance3D;

            var children = targetSpatial.GraphicalInstance.GetChildCount();

            // Most engulfables have their graphical node as the first child of their primary node
            if (geometryInstance == null && children > 0)
            {
                geometryInstance = targetSpatial.GraphicalInstance.GetChild(0) as GeometryInstance3D;
            }

            // We have to use the model path here for some more complex graphics to work
            if (geometryInstance == null && children > 0)
            {
                if (targetEntity.Has<EntityMaterial>())
                {
                    ref var material = ref targetEntity.Get<EntityMaterial>();

                    // The actual graphics is wrapped in an extra layer of node
                    if (!string.IsNullOrEmpty(material.AutoRetrieveModelPath) && children == 1)
                    {
                        try
                        {
                            // So we get the first child here and then apply the model path
                            geometryInstance =
                                targetSpatial.GraphicalInstance.GetChild(0).GetNode<GeometryInstance3D>(material
                                    .AutoRetrieveModelPath);
                        }
                        catch (InvalidCastException)
                        {
                            GD.PrintErr("Failed to get graphical instance for auto-retrieved model path in engulfing: ",
                                material.AutoRetrieveModelPath);
                        }
                    }
                }
            }

            if (geometryInstance != null)
            {
                boundingBoxSize = geometryInstance.GetAabb().Size;

                // Apply the current visual scale as it is not included in the AABB automatically
                boundingBoxSize *= geometryInstance.Scale;
            }
            else
            {
                GD.PrintErr("Engulfed something that couldn't have AABB calculated (graphical instance: ",
                    targetSpatial.GraphicalInstance, ")");
            }
        }
        else
        {
            GD.PrintErr("Engulfed something with no graphical instance set, can't calculate bounding box for scaling");
        }

        // In the case of flat mesh (like membrane) we don't want the endosome to end up completely flat
        // as it can cause unwanted visual glitch
        if (boundingBoxSize.Y < MathUtils.EPSILON)
            boundingBoxSize = new Vector3(boundingBoxSize.X, 0.1f, boundingBoxSize.Z);

        return ingestionPoint;
    }

    private static void CreateEngulfableTransport(ref Engulfable engulfable, Vector3 ingestionPoint,
        Vector3 originalScale, Vector3 boundingBoxSize)
    {
        // Phagosome is now created when needed to be updated by the transport method instead of here immediately
        var bulkTransport = GetNewTransportAnimation();

        bulkTransport.TargetPositionToLerp = ingestionPoint;
        bulkTransport.HasTargetPositionToLerp = true;
        bulkTransport.TargetScaleToLerp = originalScale / 2;
        bulkTransport.HasTargetScaleToLerp = true;
        bulkTransport.TargetEndosomeScaleToLerp = boundingBoxSize;
        bulkTransport.HasTargetEndosomeScaleToLerp = true;

        engulfable.BulkTransport = bulkTransport;
    }

    private static Engulfable.BulkTransportAnimation GetNewTransportAnimation()
    {
        lock (UnusedTransportAnimations)
        {
            return UnusedTransportAnimations.Count > 0 ?
                UnusedTransportAnimations.Dequeue() :
                new Engulfable.BulkTransportAnimation();
        }
    }

    private static Vector3 CalculateInitialEndosomeScale()
    {
        // TODO check what the initial scale of the endosome should be?
        var initialEndosomeScale = Vector3.One * MathUtils.EPSILON;
        return initialEndosomeScale;
    }

    private static ref AttachedToEntity AdjustExistingAttachedComponentForEngulfed(in Entity engulferEntity,
        ref WorldPosition targetEntityPosition, in Entity targetEntity, Vector3 relativePosition)
    {
        ref var attached = ref targetEntity.Get<AttachedToEntity>();
        attached.AttachedTo = engulferEntity;
        attached.RelativePosition = relativePosition;
        attached.RelativeRotation = targetEntityPosition.Rotation.Inverse();

        return ref attached;
    }

    /// <summary>
    ///   Begins phagocytosis related lerp animation. Note that
    ///   <see cref="Engulfable.BulkTransportAnimation.HasTargetPositionToLerp"/> and related variables must be set
    ///   before calling this.
    /// </summary>
    private static void StartBulkTransport(ref Engulfable engulfable,
        ref AttachedToEntity initialRelativePositionInfo, float duration, Vector3 currentEndosomeScale,
        bool resetElapsedTime = true)
    {
        if (engulfable.PhagocytosisStep == PhagocytosisPhase.None)
        {
            GD.PrintErr("Started bulk transport animation on not engulfed thing");
        }

        var transportData = engulfable.BulkTransport;

        // Only need to recreate the animation data when one doesn't exist, we can reuse existing data in other
        // cases
        if (transportData == null)
        {
            transportData = GetNewTransportAnimation();
            engulfable.BulkTransport = transportData;

            GD.PrintErr("New backup engulf animation data was created, this should be avoided " +
                "(data should be created before bulk transport starts)");

#if DEBUG
            if (Debugger.IsAttached)
                Debugger.Break();
#endif
        }

        if (resetElapsedTime)
            transportData.AnimationTimeElapsed = 0;

        var scale = Vector3.One;

        if (engulfable.OriginalScale.LengthSquared() < MathUtils.EPSILON)
        {
            GD.PrintErr("Started transport animation original scale is not set");

#if DEBUG
            if (Debugger.IsAttached)
                Debugger.Break();
#endif
        }
        else
        {
            scale = engulfable.OriginalScale;
        }

        transportData.InitialPositionToLerp = initialRelativePositionInfo.RelativePosition;
        transportData.HasInitialPositionToLerp = true;
        transportData.InitialScaleToLerp = scale;
        transportData.HasInitialScaleToLerp = true;
        transportData.InitialEndosomeScaleToLerp = currentEndosomeScale;
        transportData.HasInitialEndosomeScaleToLerp = true;

        transportData.LerpDuration = duration;
        transportData.Interpolate = true;
    }

    /// <summary>
    ///   Stops phagocytosis related lerp animation
    /// </summary>
    private static void StopBulkTransport(Engulfable.BulkTransportAnimation animation)
    {
        // This tells the animation to not run any more
        animation.Interpolate = false;

        animation.AnimationTimeElapsed = 0;
    }

    /// <summary>
    ///   Calculates the point (in the engulfer's local space) towards which engulfed objects are ejected. Normally
    ///   this is the back of the cell, but for colony members (including multicellular) a direction is selected that
    ///   doesn't point into other cells of the colony. Or if all directions are blocked, the one that exits the
    ///   colony the earliest.
    /// </summary>
    /// <param name="engulferEntity">The ejecting entity</param>
    /// <returns>Point to find the nearest membrane point to for ejecting things</returns>
    private static Vector3 CalculateEjectionExitPoint(in Entity engulferEntity)
    {
        // The back of the microbe is the default
        var defaultExit = Hex.AxialToCartesian(new Hex(0, 1));

        Entity colonyEntity;
        if (engulferEntity.Has<MicrobeColony>())
        {
            colonyEntity = engulferEntity;
        }
        else if (!engulferEntity.Has<MicrobeColonyMember>() ||
                 !engulferEntity.Get<MicrobeColonyMember>().GetColonyFromMember(out colonyEntity))
        {
            return defaultExit;
        }

        ref var colony = ref colonyEntity.Get<MicrobeColony>();

        if (colony.ColonyMembers.Length < 2)
            return defaultExit;

        // Position of the engulfer relative to the colony leader (all members are attached directly to the leader)
        var engulferPosition = Vector3.Zero;
        var engulferRotation = Quaternion.Identity;

        if (engulferEntity != colony.Leader)
        {
            if (!engulferEntity.Has<AttachedToEntity>())
                return defaultExit;

            ref var attached = ref engulferEntity.Get<AttachedToEntity>();
            engulferPosition = attached.RelativePosition;
            engulferRotation = attached.RelativeRotation;
        }

        var toEngulferLocal = engulferRotation.Inverse();
        float exitDistance = defaultExit.Length();
        var backDirection = defaultExit / exitDistance;

        var bestDirection = backDirection;
        float bestBlockedDistance = float.MaxValue;

        int candidates = Constants.ENGULF_EJECTION_COLONY_DIRECTION_CANDIDATES;
        float angleStep = MathF.Tau / candidates;

        for (int i = 0; i < candidates; ++i)
        {
            // Check directions alternating between sides starting from straight back to prefer directions that are
            // closest to the back of the cell
            int steps = (i + 1) / 2;
            float angle = i % 2 == 0 ? steps * angleStep : -steps * angleStep;

            var direction = backDirection.Rotated(Vector3.Up, angle);

            float blockedDistance = CalculateEjectionBlockedDistance(ref colony, engulferEntity, direction,
                engulferPosition, toEngulferLocal);

            // A free direction, take it directly as it is the closest one to the back of the cell
            if (blockedDistance <= 0)
                return direction * exitDistance;

            if (blockedDistance < bestBlockedDistance)
            {
                bestBlockedDistance = blockedDistance;
                bestDirection = direction;
            }
        }

        return bestDirection * exitDistance;
    }

    /// <summary>
    ///   Calculates how far from the engulfer's centre a ray in a direction stays inside other colony members
    /// </summary>
    /// <returns>
    ///   0 if the direction isn't blocked by any other member, otherwise the distance at which the ray exits the
    ///   furthest other member it hits
    /// </returns>
    private static float CalculateEjectionBlockedDistance(ref MicrobeColony colony, in Entity engulferEntity,
        Vector3 direction, Vector3 engulferPosition, Quaternion toEngulferLocal)
    {
        float blockedDistance = 0;

        foreach (var member in colony.ColonyMembers)
        {
            if (member == engulferEntity || !member.Has<CellProperties>())
                continue;

            // TODO: should we precalculate the radii and relative vectors just once rather than doing so for
            // each point?
            float radius = member.Get<CellProperties>().Radius;

            // Membrane not ready yet
            if (radius <= 0)
                continue;

            radius += Constants.ENGULF_EJECTION_COLONY_CLEARANCE;

            var memberPosition = Vector3.Zero;

            if (member != colony.Leader)
            {
                if (!member.Has<AttachedToEntity>())
                    continue;

                memberPosition = member.Get<AttachedToEntity>().RelativePosition;
            }

            // Other cell's position in the engulfer's local space
            var offset = toEngulferLocal * (memberPosition - engulferPosition);
            offset.Y = 0;

            // Distance along the ray to the point closest to the other cell's centre
            float along = offset.Dot(direction);

            float perpendicularDistanceSquared = offset.LengthSquared() - along * along;
            float radiusSquared = radius * radius;

            if (perpendicularDistanceSquared >= radiusSquared)
                continue;

            // The other cell is behind us, unless we are within its radius (in which case the ray exits it)
            float exitAlongRay = along + MathF.Sqrt(radiusSquared - perpendicularDistanceSquared);

            if (exitAlongRay <= 0)
                continue;

            if (exitAlongRay > blockedDistance)
                blockedDistance = exitAlongRay;
        }

        return blockedDistance;
    }

    [Query]
    [All<MicrobePhysicsExtraData, CompoundStorage, SpatialInstance, SpeciesMember>]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Update([Data] in float delta, ref Engulfer engulfer, ref Health health, ref MicrobeControl control,
        ref CellProperties cellProperties, ref SoundEffectPlayer soundPlayer,
        ref CollisionManagement collisionManagement, in SpeciesMember speciesMember, Entity entity)
    {
        var actuallyEngulfing = control.State == MicrobeState.Engulf && cellProperties.MembraneType.CanEngulf;

        // Don't process engulfing when dead
        if (health.Dead)
        {
            // Need to eject everything (there's also a separate ejection for to be deleted entities as not all dead
            // entities have a chance to still process this)
            if (engulfer.EngulfedObjects != null)
            {
                // This sets the list to null to not constantly run this (the if block this is in won't get
                // executed any more)
                EjectEverythingFromDeadEngulfer(ref engulfer, entity);
            }

            actuallyEngulfing = false;
        }

        usedTopLevelEngulfers.Add(entity);

        cellProperties.CreatedMembrane?.HandleEngulfAnimation(actuallyEngulfing, delta);

        // setup energy cost multiplier for binding cost
        var energyCostMultiplier = 1.0f;
        if (speciesMember.Species.PlayerSpecies)
            energyCostMultiplier *= gameWorld!.WorldSettings.EnergyCostMultiplier;

        bool checkEngulfStartCollisions = HandleEngulfModeStateUpdate(ref control, entity, actuallyEngulfing,
            energyCostMultiplier, delta);

        // Play sound
        if (actuallyEngulfing)
        {
            // To balance loudness, here the engulfment max volume of the audio is reduced to 0.6 in linear volume
            soundPlayer.PlayGraduallyTurningUpLoopingSound(Constants.MICROBE_ENGULFING_MODE_SOUND, 0.6f, 0,
                delta);
        }
        else
        {
            soundPlayer.PlayGraduallyTurningDownSound(Constants.MICROBE_ENGULFING_MODE_SOUND, delta);
        }

        if (health.Dead)
        {
            // When dead we don't want to process the further operations, except we do want to update engulf object
            // states to make sure we play the ejection animations while we are dying
            UpdateEngulfedObjectStates(delta, ref engulfer, ref cellProperties, entity);
            return;
        }

        // Not full any more tutorial (end trigger for engulfment full tutorial)
        if (engulfer.UsedEngulfingCapacity <= engulfer.EngulfingSize * 0.5f)
        {
            if (entity.Has<MicrobeEventCallbacks>())
            {
                ref var callbacks = ref entity.Get<MicrobeEventCallbacks>();

                callbacks.OnEngulfmentStorageNearlyEmpty?.Invoke(entity);
            }
        }

        bool hasColony = false;

        // Colony leader detects all collisions, even when not in engulf mode, as long as a colony is in engulf mode
        if (entity.Has<MicrobeColony>())
        {
            hasColony = true;

            if (entity.Get<MicrobeColony>().ColonyState == MicrobeState.Engulf)
                checkEngulfStartCollisions = true;
        }

        if (checkEngulfStartCollisions)
        {
            CheckStartEngulfing(ref collisionManagement, ref cellProperties, ref engulfer,
                entity, hasColony);
        }

        HandleExpiringExpelledObjects(ref engulfer, delta);

        if (!UpdateEngulfedObjectStates(delta, ref engulfer, ref cellProperties, entity))
            return;

        var colour = cellProperties.Colour;
        SetPhagosomeColours(entity, colour);
    }

    private bool UpdateEngulfedObjectStates(float delta, ref Engulfer engulfer, ref CellProperties cellProperties,
        in Entity entity)
    {
        if (engulfer.EngulfedObjects == null)
            return false;

        // Update animations and move between different states when necessary for all the currently engulfed
        // objects
        for (int i = engulfer.EngulfedObjects.Count - 1; i >= 0; --i)
        {
            var engulfedEntity = engulfer.EngulfedObjects![i];

            if (!engulfedEntity.IsAliveAndHas<Engulfable>())
            {
                // Clear once the object has been fully eaten / deleted. We can't call RemoveEngulfedObject
                // as the engulfed object may be invalid already
                engulfer.EngulfedObjects.RemoveAt(i);

                continue;
            }

            usedEngulfedObjects.Add(new KeyValuePair<Entity, Entity>(entity, engulfedEntity));

            // Entities that were just engulfed need one extra update to materialize their new components
            if (beginningEngulfedObjects.Contains(engulfedEntity))
                continue;

            ref var engulfable = ref engulfedEntity.Get<Engulfable>();

            var transportData = engulfable.BulkTransport;

            if (engulfable.PhagocytosisStep == PhagocytosisPhase.Digested &&
                transportData?.DigestionEjectionStarted != true)
            {
                if (transportData == null)
                {
                    transportData = GetNewTransportAnimation();
                    engulfable.BulkTransport = transportData;
                }

                transportData.DigestionEjectionStarted = true;

                if (!engulfedEntity.Has<AttachedToEntity>())
                {
                    GD.PrintErr("Engulfable is in Digested state but it has no attached component");
                    engulfer.EngulfedObjects.RemoveAt(i);
                }

                var currentEndosomeScale = Vector3.One * MathUtils.EPSILON;
                var endosome = GetEndosomeIfExists(entity, engulfedEntity);

                if (endosome != null)
                    currentEndosomeScale = endosome.Scale;

                var currentScale = Vector3.One;

                if (engulfedEntity.Has<SpatialInstance>())
                {
                    currentScale = engulfedEntity.Get<SpatialInstance>().VisualScale;
                }

                // As the eaten thing would just pop out of existence otherwise, this uses a scale to shrink it down
                var targetScale = Vector3.One * 0.05f;

                // Custom start animation to be able to set the original scale
                transportData.HasTargetPositionToLerp = false;
                transportData.TargetScaleToLerp = targetScale;
                transportData.HasTargetScaleToLerp = true;
                transportData.TargetEndosomeScaleToLerp = Vector3.One * MathUtils.EPSILON;
                transportData.HasTargetEndosomeScaleToLerp = true;

                transportData.InitialPositionToLerp = engulfedEntity.Get<AttachedToEntity>().RelativePosition;
                transportData.HasInitialPositionToLerp = true;
                transportData.InitialScaleToLerp = currentScale;
                transportData.HasInitialScaleToLerp = true;
                transportData.InitialEndosomeScaleToLerp = currentEndosomeScale;
                transportData.HasInitialEndosomeScaleToLerp = true;

                transportData.AnimationTimeElapsed = 0;
                transportData.LerpDuration = 1.5f;
                transportData.Interpolate = true;

#if DEBUG
                if (!transportData.Interpolate)
                {
                    GD.PrintErr("Didn't properly start eject digested entity");
                    Debugger.Break();
                }
#endif
            }
            else if (engulfable.PhagocytosisStep == PhagocytosisPhase.None || engulfable.HostileEngulfer == Entity.Null)
            {
                if (engulfable.PhagocytosisStep == PhagocytosisPhase.None)
                {
                    GD.PrintErr("Engulfed entity is in incorrect state (None), forcing its ejection");
                }
                else
                {
                    GD.PrintErr("Engulfed entity is in incorrect state (hostile is no entity), forcing its ejection");
                }

#if DEBUG
                if (Debugger.IsAttached)
                    Debugger.Break();
#endif

                engulfable.PhagocytosisStep = PhagocytosisPhase.RequestExocytosis;
            }

            // Only handle the animations / state changes when they need updating
            if (transportData?.Interpolate != true &&
                engulfable.PhagocytosisStep != PhagocytosisPhase.RequestExocytosis &&
                engulfable.PhagocytosisStep != PhagocytosisPhase.Ejection)
            {
                continue;
            }

            if (AnimateBulkTransport(entity, ref engulfable, engulfedEntity, delta))
            {
                switch (engulfable.PhagocytosisStep)
                {
                    case PhagocytosisPhase.Ingestion:
                        CompleteIngestion(ref engulfer, entity, ref engulfable, engulfedEntity);
                        break;

                    case PhagocytosisPhase.Digested:
                        RemoveEngulfedObject(ref engulfer, engulfedEntity, ref engulfable, true);
                        break;

                    case PhagocytosisPhase.RequestExocytosis:
                        EjectEngulfable(ref engulfer, ref cellProperties, entity, false, ref engulfable,
                            engulfedEntity);
                        break;

                    case PhagocytosisPhase.Exocytosis:
                    {
                        var endosome = GetEndosomeIfExists(entity, engulfedEntity);

                        if (endosome != null)
                        {
                            endosome.Hide();
                            DeleteEndosome(endosome);
                            RemoveEndosomeFromEntity(entity, endosome);
                        }

                        if (transportData == null)
                        {
                            GD.PrintErr("Forcing ejection completion due to missing animation");
                            CompleteEjection(ref engulfer, entity, ref engulfable, engulfedEntity);
                            break;
                        }

                        // Preserve any previous animation properties that may have been set up by exocytosis
                        // request
                        transportData.TargetScaleToLerp = engulfable.OriginalScale;
                        transportData.HasTargetScaleToLerp = true;

                        StartBulkTransport(ref engulfable,
                            ref engulfedEntity.Get<AttachedToEntity>(), 1.0f,
                            Vector3.One);
                        engulfable.PhagocytosisStep = PhagocytosisPhase.Ejection;
                        break;
                    }

                    case PhagocytosisPhase.Ejection:
                        CompleteEjection(ref engulfer, entity, ref engulfable, engulfedEntity);
                        break;
                }
            }

#if DEBUG
            if (engulfer.EngulfedObjects?.Contains(engulfedEntity) == true)
            {
                if (engulfedEntity.Get<Engulfable>().PhagocytosisStep == PhagocytosisPhase.None)
                {
                    GD.PrintErr("Bad state update done on an engulfed object");
                    Debugger.Break();
                }
            }
#endif
        }

        return true;
    }

    /// <summary>
    ///   Checks if cell can stay in engulf mode and updates states if cannot
    /// </summary>
    private bool HandleEngulfModeStateUpdate(ref MicrobeControl control, in Entity entity, bool actuallyEngulfing,
        float energyCostMultiplier, float delta)
    {
        bool checkEngulfStartCollisions = false;

        if (actuallyEngulfing)
        {
            // Drain atp
            var cost = Constants.ENGULFING_ATP_COST_PER_SECOND * energyCostMultiplier * delta;

            var compounds = entity.Get<CompoundStorage>().Compounds;

            // Stop engulfing if out of ATP or if this is an engulfable that has been engulfed
            bool engulfed = false;

            if (entity.Has<Engulfable>())
            {
                engulfed = entity.Get<Engulfable>().PhagocytosisStep != PhagocytosisPhase.None;
            }

            var outOfATP = compounds.TakeCompound(Compound.ATP, cost) < cost - 0.001f;

            if (engulfed || outOfATP)
            {
                if (outOfATP)
                {
                    if (control.ForcedStateRemaining > 0)
                    {
                        control.ForcedStateRemaining -= delta;

                        // Not absolutely necessary to force to zero as a negative value would work as well, but this
                        // is a bit nicer data than in the component
                        // and probably costs little performance
                        if (control.ForcedStateRemaining < 0)
                            control.ForcedStateRemaining = 0;

                        // Staying in engulfing mode thanks to forced entry even without ATP
                        checkEngulfStartCollisions = true;
                    }
                    else
                    {
                        // No longer any ATP, or forced state, so get out of the state
                        control.SetStateColonyAware(entity, MicrobeState.Normal);

                        // Let the player know why they got thrown out of binding mode if running out of ATP
                        entity.SendNoticeIfPossible(() =>
                            new SimpleHUDMessage(Localization.Translate("NOTICE_ENGULFING_OUT_OF_ATP"),
                                DisplayDuration.Short));
                    }
                }
                else
                {
                    control.SetStateColonyAware(entity, MicrobeState.Normal);
                }
            }
            else
            {
                checkEngulfStartCollisions = true;
            }
        }
        else
        {
            if (control.State == MicrobeState.Engulf)
            {
                // Force out of the incorrect state (but don't force the whole colony in case there is a cell type in
                // the colony that can engulf even if the leader can't)
                control.State = MicrobeState.Normal;
            }
        }

        return checkEngulfStartCollisions;
    }

    private Endosome CreateEndosome(in Entity entity, ref SpatialInstance endosomeParent, in Entity engulfedObject,
        int engulfedMaxRenderPriority)
    {
        if (endosomeParent.GraphicalInstance == null)
            throw new InvalidOperationException("Endosome parent SpatialInstance has no graphics");

        if (!entityEngulfingEndosomeGraphics.TryGetValue(entity, out var dataContainer))
        {
            dataContainer = new Dictionary<Entity, Endosome>();

            entityEngulfingEndosomeGraphics[entity] = dataContainer;
        }

        if (dataContainer.TryGetValue(engulfedObject, out var endosome))
            return endosome;

        // New entry needed
        // TODO: pooling for endosome instances
        var newData = endosomeScene.Instantiate<Endosome>();

        // Tint is not applied here as all phagosome tints are applied always after processing an engulfer

        newData.RenderPriority = engulfedMaxRenderPriority + dataContainer.Count + 1;

        endosomeParent.GraphicalInstance.AddChild(newData);

        dataContainer[engulfedObject] = newData;
        return newData;
    }

    private Endosome? GetEndosomeIfExists(in Entity entity, in Entity engulfedObject)
    {
        if (!entityEngulfingEndosomeGraphics.TryGetValue(entity, out var dataContainer))
            return null;

        return dataContainer.GetValueOrDefault(engulfedObject);
    }

    private void RemoveEndosomeFromEntity(in Entity entity, Endosome endosome)
    {
        if (entityEngulfingEndosomeGraphics.TryGetValue(entity, out var dataContainer))
        {
            foreach (var entry in dataContainer)
            {
                if (entry.Value == endosome)
                {
                    if (dataContainer.Remove(entry.Key))
                        return;
                }
            }
        }

        GD.PrintErr("Failed to unlink endosome from engulfer that should have been using it");
    }

    private void EjectEverythingFromDeadEngulfer(ref Engulfer engulfer, in Entity entity)
    {
        if (engulfer.EngulfedObjects == null)
            return;

        // A copy of the list is needed as in some situations EjectEngulfable immediately removes an object
        // and modifies the engulfed list
        tempEntitiesToEject.AddRange(engulfer.EngulfedObjects);

        ref var cellProperties = ref entity.Get<CellProperties>();

        // We don't set this to true to play the ejection animations on death
        // Note: this doesn't seem to work as something has already marked the object as needign to eject
        bool immediateEjection = false;

        foreach (var engulfedObject in tempEntitiesToEject)
        {
            // In case here, the engulfer being dead, we check to make sure the engulfed objects aren't incorrect
            if (!engulfedObject.IsAliveAndHas<Engulfable>())
            {
                GD.PrintErr("Ejecting everything from a dead engulfable encountered a destroyed engulfed entity");
                continue;
            }

            // This method usually only *starts* ejections where needed, so we must not delete our engulfed objects
            // list, but we do need a temporary list as in some cases this has to eject something immediately
            EjectEngulfable(ref engulfer, ref cellProperties, entity, immediateEjection,
                ref engulfedObject.Get<Engulfable>(), engulfedObject);
        }

        tempEntitiesToEject.Clear();
    }

    private void CheckStartEngulfing(ref CollisionManagement collisionManagement, ref CellProperties cellProperties,
        ref Engulfer engulfer, in Entity entity, bool resolveColony)
    {
        var count = collisionManagement.GetActiveCollisions(out var collisions);

        if (count < 1)
            return;

        ref var ourExtraData = ref entity.Get<MicrobePhysicsExtraData>();

        ref var species = ref entity.Get<SpeciesMember>();

        for (int i = 0; i < count; ++i)
        {
            ref var collision = ref collisions![i];

            if (collision.SecondEntity == default(Entity))
            {
                GD.PrintErr("Collision second entity is zero initialized (invalid data)");
                continue;
            }

            if (!collision.SecondEntity.IsAliveAndHas<Engulfable>())
                continue;

            // Can't engulf through our pilus
            if (ourExtraData.IsSubShapePilus(collision.FirstSubShapeData))
                continue;

            var realTarget = collision.SecondEntity;

            // Also can't engulf when the other physics body has a pilus
            if (realTarget.Has<MicrobePhysicsExtraData>())
            {
                ref var secondExtraData = ref realTarget.Get<MicrobePhysicsExtraData>();

                if (secondExtraData.IsSubShapePilus(collision.SecondSubShapeData))
                    continue;

                // Resolve a potential colony for the second entity
                if (realTarget.Has<MicrobeColony>())
                {
                    ref var secondColony = ref realTarget.Get<MicrobeColony>();
                    if (secondColony.GetMicrobeFromSubShape(ref secondExtraData, collision.SecondSubShapeData,
                            out var adjusted))
                    {
                        realTarget = adjusted;
                    }
                }
            }

            // Can't engulf dead things
            if (realTarget.Has<Health>() && realTarget.Get<Health>().Dead)
                continue;

            // Pili don't block engulfing, check starting engulfing
            var actualEntity = entity;

            if (resolveColony)
            {
                // Need to resolve the real microbe that collided
                ref var colony = ref entity.Get<MicrobeColony>();
                if (colony.GetMicrobeFromSubShape(ref ourExtraData, collision.FirstSubShapeData, out var adjusted))
                {
                    actualEntity = adjusted;
                }
            }
#if DEBUG
            else
            {
                if (entity.Has<MicrobeColony>())
                    Debugger.Break();
            }
#endif

            ref var actualEngulfer =
                ref actualEntity == entity ? ref engulfer : ref actualEntity.Get<Engulfer>();

            ref var actualCellProperties =
                ref actualEntity == entity ? ref cellProperties : ref actualEntity.Get<CellProperties>();

            if (CheckStartEngulfingOnCandidate(ref actualCellProperties, ref actualEngulfer, ref species,
                    actualEntity, realTarget))
            {
                // Engulf at most one thing per update, if further collisions still exist next update we'll pull
                // it in then
                return;
            }
        }
    }

    /// <summary>
    ///   Attempts to engulf the given target into the cytoplasm. Does not check whether the target
    ///   can be engulfed or not (as that check should be done already).
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This can be called from a different entity for another entity to engulf something. For example in the
    ///     case where an entity that has engulfed another is itself engulfed, in that case anything the first
    ///     engulfer ejects will get ingested by the other engulfer automatically.
    ///   </para>
    ///   <para>
    ///     Note that there is a variant of this method that takes an already engulfed object and moves it to a
    ///     different engulfer. These two methods need to be kept in sync if either is updated.
    ///   </para>
    /// </remarks>
    private bool IngestEngulfable(ref Engulfer engulfer, ref CellProperties engulferCellProperties,
        in Entity engulferEntity, ref Engulfable engulfable, in Entity targetEntity, float animationSpeed = 2.0f)
    {
        // Can't ingest before our membrane and the target membrane are ready (if the target is a microbe)
        if (engulferCellProperties.CreatedMembrane == null)
            return false;

        if (!targetEntity.Has<SpatialInstance>())
        {
            GD.PrintErr("Only entities with spatial instance can be engulfed");
            return false;
        }

        ref var targetSpatial = ref targetEntity.Get<SpatialInstance>();

        // TODO: should this wait until target graphics are initialized?
        // if (targetSpatial.GraphicalInstance == null)

        if (!CalculateEngulfableRadius(targetEntity, out var targetRadius))
            return false;

        if (engulfable.PhagocytosisStep != PhagocytosisPhase.None)
        {
            GD.Print("Tried to ingest something that is already target of a phagocytosis process");
            return false;
        }

        float radius = engulferCellProperties.CreatedMembrane.EncompassingCircleRadius;

        if (engulferCellProperties.IsBacteria)
            radius *= Constants.BACTERIA_CELL_SCALE;

        CommandBuffer? recorder = null;

        // Steal this cell from a colony if it is in a colony currently
        // Preserve the attached component so it can be retargeted below.
        if (targetEntity.Has<MicrobeColonyMember>() || targetEntity.Has<MicrobeColony>())
        {
            recorder ??= worldSimulation.StartRecordingEntityCommands();

            // TODO: make sure that engulfing cells out of a colony don't cause issues
            // When testing I saw some bugs with cells just becoming ghosts when engulfing was attempted to be
            // started but that may have been caused by my testing method of overriding the required size ratio (
            // in just one place so maybe some other later check then immediately canceled the engulf)
            // - hhyyrylainen
            // We don't remove the attached component because we can retarget it to ourself
            if (!MicrobeColonyHelpers.RemoveFromColony(targetEntity, recorder, true, false))
            {
                GD.PrintErr("Failed to engulf a member of a cell colony (can't remove it)");
                return false;
            }
        }

        AddEngulfableToEngulferDataList(ref engulfer, engulferEntity, ref engulfable, targetEntity);

        CalculateAdditionalCompoundsInNewlyEngulfedObject(ref engulfable, targetEntity);

        var engulferIsPlayer = engulferEntity.Has<PlayerMarker>();

        engulferIsPlayer |= engulferEntity.TryGet<MicrobeColonyMember>(out var colonyMember)
            && colonyMember.ColonyLeader.Has<PlayerMarker>();

        if (engulferIsPlayer && targetEntity.Has<CellProperties>())
        {
            gameWorld!.StatisticsTracker.TotalEngulfedByPlayer.Increment(1);
        }

        ref var targetEntityPosition = ref targetEntity.Get<WorldPosition>();
        ref var engulferPosition = ref engulferEntity.Get<WorldPosition>();

        var engulfableFinalPosition = CalculateEngulfableTargetPosition(ref engulferCellProperties,
            ref engulferPosition, radius, ref targetEntityPosition, ref targetSpatial, targetEntity, targetRadius,
            random, out var relativePosition, out var boundingBoxSize);

        ref var engulferPriority = ref engulferEntity.Get<RenderPriorityOverride>();

        // This sets the target render priority
        engulfable.OnBecomeEngulfed(targetEntity, engulferPriority.RenderPriority);

        // This is set up in OnBecomeEngulfed so this code must be after that
        var originalScale = engulfable.OriginalScale;

        CreateEngulfableTransport(ref engulfable, engulfableFinalPosition, originalScale, boundingBoxSize);

        // If the other body is already attached, this needs to handle that correctly
        if (targetEntity.Has<AttachedToEntity>())
        {
            var attached = AdjustExistingAttachedComponentForEngulfed(engulferEntity, ref targetEntityPosition,
                targetEntity, relativePosition);

            StartBulkTransport(ref engulfable, ref attached, animationSpeed,
                CalculateInitialEndosomeScale());
        }
        else
        {
            recorder ??= worldSimulation.StartRecordingEntityCommands();

            var attached = new AttachedToEntity(engulferEntity, relativePosition,
                targetEntityPosition.Rotation.Inverse());

            StartBulkTransport(ref engulfable, ref attached, animationSpeed,
                CalculateInitialEndosomeScale());

            recorder.Add(targetEntity, attached);
        }

        if (recorder != null)
            worldSimulation.FinishRecordingEntityCommands(recorder);

        // Disable physics for the engulfed entity
        ref var physics = ref targetEntity.Get<Physics>();
        physics.BodyDisabled = true;

        // Skip updating this engulfable during this update as the attached component will only be created when
        // the command recorder is executed. And for consistency in the case that the component existed, we still
        // do this as there should be no harm in this delay.
        beginningEngulfedObjects.Add(targetEntity);

        return true;
    }

    private void CompleteIngestion(ref Engulfer engulfer, in Entity entity, ref Engulfable engulfable,
        in Entity engulfedObject)
    {
        // Check for pending endosymbiosis
        ref var species = ref entity.Get<SpeciesMember>();

        if (species.Species.Endosymbiosis.StartedEndosymbiosis != null && engulfedObject.Has<SpeciesMember>())
        {
            ref var engulfedSpecies = ref engulfedObject.Get<SpeciesMember>();

            if (engulfedSpecies.Species == species.Species.Endosymbiosis.StartedEndosymbiosis.Species)
            {
                // When doing an endosymbiosis process, instead of becoming ingested, an entity can become a temporary
                // organelle

                // Queue a temporary organelle to be added. This is handled by a different system as this engulfing
                // system is already massively complicated
                if (!entity.Has<TemporaryEndosymbiontInfo>())
                {
                    // This may lose some data if multiple endosymbionts are added on the same frame, but that should
                    // be so rare of a situation this is not worried about.
                    // And even at the time of writing, only one pending endosymbiosis operation is allowed to exist at
                    // once
                    var recorder = worldSimulation.StartRecordingEntityCommands();

                    var endosymbiontInfo = new TemporaryEndosymbiontInfo
                    {
                        EndosymbiontSpeciesPresent = [engulfedSpecies.Species],
                    };

                    recorder.Add(entity, endosymbiontInfo);

                    worldSimulation.FinishRecordingEntityCommands(recorder);
                }
                else
                {
                    ref var endosymbiontInfo = ref entity.Get<TemporaryEndosymbiontInfo>();

                    // Disallow if endosymbiont of this species is already in
                    if (endosymbiontInfo.EndosymbiontSpeciesPresent?.Contains(engulfedSpecies.Species) == true)
                    {
                        entity.SendNoticeIfPossible(() =>
                            new SimpleHUDMessage(Localization.Translate("ENDOSYMBIONT_TYPE_ALREADY_PRESENT"),
                                DisplayDuration.Long));

                        // TODO: test that this works correctly
                        engulfable.PhagocytosisStep = PhagocytosisPhase.RequestExocytosis;
                        return;
                    }

                    // Otherwise record this and continue
                    endosymbiontInfo.AddSpeciesEndosymbiont(engulfedSpecies.Species);
                }

                // Destroy the object
                // This is done like this as otherwise the endosymbiosis would count as a death
                worldSimulation.DestroyEntity(engulfedObject);
                RemoveEngulfedObject(ref engulfer, engulfedObject, ref engulfable, true);

                // Different message when endosymbiosis was already ready
                // This relies on the fact that endosymbiosis progress is updated when going to the editor to know
                // when things were already complete before the current engulfing
                if (species.Species.Endosymbiosis.StartedEndosymbiosis.IsComplete)
                {
                    entity.SendNoticeIfPossible(() =>
                        new SimpleHUDMessage(Localization.Translate("ENDOSYMBIONT_ENGULFED_ALREADY_DONE"),
                            DisplayDuration.Long));
                }
                else
                {
                    entity.SendNoticeIfPossible(() =>
                        new SimpleHUDMessage(Localization.Translate("ENDOSYMBIONT_ENGULFED_PROGRESS"),
                            DisplayDuration.Long));
                }

                return;
            }
        }

        engulfable.PhagocytosisStep = PhagocytosisPhase.Ingested;

        if (entity.Has<MicrobeEventCallbacks>())
        {
            ref var callbacks = ref entity.Get<MicrobeEventCallbacks>();

            callbacks.OnSuccessfulEngulfment?.Invoke(entity, engulfedObject);
        }

        // There used to be an ingested callback like for the ejection, but it didn't end up having any code in it,
        // so it is now removed. Just the event callback above is left.
    }

    /// <summary>
    ///   Expels an ingested object from this microbe out into the environment.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Doesn't set <see cref="Engulfer.EngulfedObjects"/> to null even if empty
    ///   </para>
    /// </remarks>
    private void EjectEngulfable(ref Engulfer engulfer, ref CellProperties engulferCellProperties, in Entity entity,
        bool engulferDead, ref Engulfable engulfable, in Entity engulfedObject, float animationSpeed = 2.0f)
    {
        // If the entity itself is engulfed, then it can't expel things. Except when dead as that overrides things
        if (entity.Has<Engulfable>() && entity.Get<Engulfable>().PhagocytosisStep != PhagocytosisPhase.None &&
            !engulferDead)
        {
            return;
        }

        // TODO: being dead should probably override the following two if checks
        // Need to skip until the engulfer's membrane is ready
        if (engulferCellProperties.CreatedMembrane == null)
        {
            GD.PrintErr("Skipping ejecting engulfable as the engulfer doesn't have membrane ready yet");
            return;
        }

        if (engulfable.PhagocytosisStep is PhagocytosisPhase.Exocytosis or PhagocytosisPhase.None
            or PhagocytosisPhase.Ejection)
        {
            return;
        }

        if (engulfer.EngulfedObjects == null)
        {
            GD.PrintErr("Engulfer has no list of engulfed objects, it cannot expel anything");
            return;
        }

        if (!engulfer.EngulfedObjects.Contains(engulfedObject))
        {
            GD.PrintErr("Tried to eject something from engulfer that it hasn't engulfed");
            return;
        }

        engulfable.PhagocytosisStep = PhagocytosisPhase.Exocytosis;

        // The back of the microbe, unless in a colony where the back is blocked by other cells
        Vector3 exit;
        try
        {
            exit = CalculateEjectionExitPoint(entity);
        }
        catch (Exception e)
        {
            GD.PrintErr("Failed to calculate proper ejection direction, using fallback, error: ", e);
            exit = Hex.AxialToCartesian(new Hex(0, 1));
        }

        var nearestPointOfMembraneToTarget =
            engulferCellProperties.CreatedMembrane.GetVectorTowardsNearestPointOfMembrane(exit.X, exit.Z);

        // The point nearest to the membrane calculation doesn't take being bacteria into account
        if (engulferCellProperties.IsBacteria)
            nearestPointOfMembraneToTarget *= Constants.BACTERIA_CELL_SCALE;

        // If the animation is missing then for simplicity we just eject immediately or if the attached to
        // component is missing even though it should be always there

        if (!engulfedObject.Has<AttachedToEntity>())
        {
            GD.Print($"Immediately ejecting engulfable that has no {nameof(AttachedToEntity)} component");

            CompleteEjection(ref engulfer, entity, ref engulfable, engulfedObject);

#if DEBUG
            if (engulfer.EngulfedObjects?.Contains(engulfedObject) == true)
            {
                throw new Exception("Complete ejection didn't remove engulfed object from list");
            }
#endif

            return;
        }

        ref var attached = ref engulfedObject.Get<AttachedToEntity>();

        var relativePosition = attached.RelativePosition;

        // If engulfer cell is dead (us, and we want immediate ejection, we still have some time until entity despawn
        // to show some animation) or the engulfed is positioned outside any of our closest membrane,
        // immediately eject it without animation.
        // TODO: Asses performance cost in massive cells (of the membrane Contains)?
        if (engulferDead ||
            !engulferCellProperties.CreatedMembrane.Contains(relativePosition.X, relativePosition.Z))
        {
            // TODO: this method is untested as I didn't find a way to trigger this when testing dead cells ejecting
            // things properly -hhyyrylainen

            CompleteEjection(ref engulfer, entity, ref engulfable, engulfedObject);

#if DEBUG
            if (engulfer.EngulfedObjects?.Contains(engulfedObject) == true)
            {
                throw new Exception("Complete ejection didn't remove engulfed object from list");
            }
#endif
            return;
        }

        // Animate object move to the nearest point of the membrane
        var targetEndosomeScale = Vector3.One * MathUtils.EPSILON;

        var endosome = GetEndosomeIfExists(entity, engulfedObject);

        var currentEndosomeScale = targetEndosomeScale;
        if (endosome != null)
        {
            currentEndosomeScale = endosome.Scale;
        }
        else
        {
            GD.PrintErr("Cannot properly animate endosome for ejection (current scale unknown)");
        }

        var animation = engulfable.BulkTransport;

        if (animation == null)
        {
            // Ejection was requested when there was no animation
            animation = GetNewTransportAnimation();
            engulfable.BulkTransport = animation;
        }

        animation.TargetPositionToLerp = nearestPointOfMembraneToTarget;
        animation.HasTargetPositionToLerp = true;
        animation.HasTargetScaleToLerp = false;
        animation.TargetEndosomeScaleToLerp = targetEndosomeScale;
        animation.HasTargetEndosomeScaleToLerp = true;

        StartBulkTransport(ref engulfable, ref attached, animationSpeed, currentEndosomeScale);

        // The rest of the operation is done in CompleteEjection
    }

    private void CompleteEjection(ref Engulfer engulfer, Entity entity, ref Engulfable engulfable,
        in Entity engulfableObject, bool canMoveToHigherLevelEngulfer = true)
    {
        if (engulfer.EngulfedObjects == null)
        {
            throw new InvalidOperationException(
                "Engulfer trying to eject something when it doesn't even have engulfed objects list");
        }

        engulfer.ExpelledObjects ??= new Dictionary<Entity, float>();

        // Mark the object as recently expelled (0 seconds since ejection)
        engulfer.ExpelledObjects[engulfableObject] = 0;

        if (canMoveToHigherLevelEngulfer &&
            TryMoveEjectedObjectToHigherLevelEngulfer(ref engulfer, entity, ref engulfable, engulfableObject))
        {
            return;
        }

        PerformEjectionForceAndAttachedRemove(entity, ref engulfable, engulfableObject);

        RemoveEngulfedObject(ref engulfer, engulfableObject, ref engulfable, false);

        // When ejecting something with a pilus, it can immediately deal max pilus damage to the engulfer, to prevent
        // that damage cooldown is added when ejecting
        if (entity.Has<DamageCooldown>())
        {
            ref var damageCooldown = ref entity.Get<DamageCooldown>();
            damageCooldown.StartCooldown(Constants.PILUS_MAX_COOLDOWN);
        }

        // The phagosome will be deleted automatically, we just hide it here to make it disappear on the same frame
        // as the ejection completes
        var endosome = GetEndosomeIfExists(entity, engulfableObject);

        endosome?.Hide();
    }

    private bool TryMoveEjectedObjectToHigherLevelEngulfer(ref Engulfer engulfer, Entity entity,
        ref Engulfable engulfable, in Entity engulfableObject)
    {
        if (!entity.Has<Engulfable>())
            return false;

        ref var engulfersEngulfable = ref entity.Get<Engulfable>();

        if (engulfersEngulfable.PhagocytosisStep == PhagocytosisPhase.None)
            return false;

        if (!engulfersEngulfable.HostileEngulfer.IsAliveAndHas<Engulfer>())
        {
            GD.PrintErr("Attempt to pass ejected object to our engulfer failed because that engulfer is not alive");
            return false;
        }

        if (engulfersEngulfable.HostileEngulfer.Has<Health>() &&
            engulfersEngulfable.HostileEngulfer.Get<Health>().Dead)
        {
            GD.Print("Not sending engulfable to our engulfer as that is dead");
            return false;
        }

        ref var hostileEngulfer = ref engulfersEngulfable.HostileEngulfer.Get<Engulfer>();
        var oldTransport = engulfable.BulkTransport;

        if (!IngestEngulfableFromOtherEntity(ref hostileEngulfer, engulfersEngulfable.HostileEngulfer,
                ref engulfable, engulfableObject))
        {
            GD.PrintErr("Failed to pass ejected object from an engulfed object to its engulfer");
            return false;
        }

        if (!engulfer.EngulfedObjects!.Remove(engulfableObject))
        {
            GD.PrintErr("Failed to remove moved engulfed object from engulfer's list of engulfed objects");
        }

        if (oldTransport != null)
            ReturnTransportAnimationToCache(oldTransport);

        GetEndosomeIfExists(entity, engulfableObject)?.Hide();

        return true;
    }

    private void PerformEjectionForceAndAttachedRemove(in Entity entity, ref Engulfable engulfable,
        Entity engulfableObject)
    {
        var relativePosition = Vector3.Forward;

        // This lock is a bit useless, but for symmetry on start this is also used here on ejection
        lock (AttachedToEntityHelpers.EntityAttachRelationshipModifyLock)
        {
            if (!engulfableObject.Has<AttachedToEntity>())
            {
                GD.PrintErr("Ejected entity that has no attached component");
            }
            else
            {
                relativePosition = engulfableObject.Get<AttachedToEntity>().RelativePosition;

                var recorder = worldSimulation.StartRecordingEntityCommands();

                // Stop this entity being attached to us
                recorder.Remove<AttachedToEntity>(engulfableObject);

                worldSimulation.FinishRecordingEntityCommands(recorder);
            }
        }

        // Try to get velocity of the engulfer for ejection impulse strength calculation
        var engulferVelocity = Vector3.Zero;

        // This failing is not critical as a stationary non-physics-based engulfer could make sense, in which case
        // the engulfer's velocity being assumed to be 0 is entirely correct
        if (entity.Has<Physics>())
        {
            ref var engulferPhysics = ref entity.Get<Physics>();

            if (engulferPhysics.TrackVelocity)
            {
                engulferVelocity = engulferPhysics.Velocity;
            }
            else
            {
                GD.PrintErr("Engulfer doesn't track velocity, can't apply correct ejection impulse");
            }
        }

        // Re-enable physics
        ref var physics = ref engulfableObject.Get<Physics>();
        physics.BodyDisabled = false;

        ref var engulferPosition = ref entity.Get<WorldPosition>();

        // And give an impulse
        // TODO: check is it correct to rotate by the rotation here on the relative position for this force
        var relativeVelocity =
            engulferPosition.Rotation * relativePosition * Constants.ENGULF_EJECTION_VELOCITY;

        // Apply outwards ejection speed
        physics.Velocity = engulferVelocity + relativeVelocity;
        physics.AngularVelocity = Vector3.Zero;
        physics.VelocitiesApplied = false;

        // Reset the engulfable state after the ejection (but before RemoveEngulfedObject to allow this to still see
        // the hostile engulfer entity)
        engulfable.OnExpelledFromEngulfment(engulfableObject, spawnSystem, worldSimulation);
    }

    /// <summary>
    ///   Removes an engulfed object from the data lists in an engulfer and detaches the animation state.
    ///   Doesn't do any ejection actions. This is purely for once data needs to be removed once it is safe to do
    ///   so.
    /// </summary>
    private void RemoveEngulfedObject(ref Engulfer engulfer, Entity engulfedEntity, ref Engulfable engulfable,
        bool destroy)
    {
        if (engulfer.EngulfedObjects == null)
            throw new InvalidOperationException("Engulfed objects should not be null when this is called");

        if (!engulfer.EngulfedObjects.Remove(engulfedEntity))
        {
            GD.PrintErr("Failed to remove engulfed object from engulfer's list of engulfed objects");

#if DEBUG
            Debugger.Break();
#endif
        }

        var transport = engulfable.BulkTransport;
        if (transport != null)
        {
            ReturnTransportAnimationToCache(transport);
            engulfable.BulkTransport = null;
        }

        engulfable.PhagocytosisStep = PhagocytosisPhase.None;
        engulfable.HostileEngulfer = Entity.Null;

#if DEBUG
        if (engulfedEntity.Get<SpatialInstance>().VisualScale != engulfable.OriginalScale && !destroy)
        {
            GD.PrintErr("Original scale not applied correctly before eject");

            if (Debugger.IsAttached)
                Debugger.Break();
        }
#endif

        // In the past this used to directly reduce the used engulfing capacity, but that is now the job of
        // EngulfedDigestionSystem to make sure it is right. This is probably better this way to avoid accidentally
        // engulfing something new when things haven't been updated yet.

        // Only destroy when not already, to ensure that this doesn't do unnecessary things for an already destroyed
        // entity (like playing the dying animation again on cells)
        if (destroy && !worldSimulation.IsQueuedForDeletion(engulfedEntity))
        {
            // Set the health to be dead to ensure the microbe death system has a chance to see this dying and count
            // statistics
            if (engulfedEntity.Has<Health>())
            {
                ref var health = ref engulfedEntity.Get<Health>();
                health.Kill();
            }

            worldSimulation.DestroyEntity(engulfedEntity);
        }
    }

    private void ReturnTransportAnimationToCache(Engulfable.BulkTransportAnimation transport)
    {
        // Reset state before storing it for future use
        transport.Interpolate = false;
        transport.DigestionEjectionStarted = false;

        lock (UnusedTransportAnimations)
        {
            UnusedTransportAnimations.Enqueue(transport);
        }
    }

    /// <summary>
    ///   Animates transporting objects from a phagocytosis process with linear interpolation.
    /// </summary>
    /// <returns>True when Lerp finishes.</returns>
    private bool AnimateBulkTransport(in Entity entity, ref Engulfable engulfable, in Entity engulfedObject,
        float delta)
    {
        ref var spatial = ref engulfedObject.Get<SpatialInstance>();

        if (spatial.GraphicalInstance == null)
        {
            // Can't create phagosome until a spatial instance is created. Returning false here will retry the bulk
            // transport animation each update.
            return false;
        }

        var animation = engulfable.BulkTransport;

        if (animation == null)
        {
            // Exocytosis can be requested even without the animation starting
            if (engulfable.PhagocytosisStep == PhagocytosisPhase.RequestExocytosis)
                return true;

            // Some code didn't initialize the animation data
            GD.PrintErr($"{nameof(AnimateBulkTransport)} cannot run because bulk animation data is null");
            return true;
        }

        if (!animation.Interpolate)
        {
            // Animation is complete. This happens when the steps are updated, for example, to request exocytosis
            return true;
        }

        // Safety check in case the animation started too soon (component not created yet)
        if (!engulfedObject.Has<AttachedToEntity>())
        {
            // TODO: there's some cases where this can start to get spammed a lot
            // TODO: see: https://github.com/Revolutionary-Games/Thrive/issues/4704
            GD.PrintErr("Engulfed object doesn't have attached to component set when doing bulk animation");
            return false;
        }

        var endosome = GetEndosomeIfExists(entity, engulfedObject);

        if (endosome == null)
        {
            // TODO: if state is ejecting then phagosome creation should be skipped to save creating an object that
            // will be deleted in a few frames anyway

            // 1 is from the membrane
            int basePriority = 1 + Constants.HEX_MAX_RENDER_PRIORITY;

            if (engulfedObject.Has<RenderPriorityOverride>())
            {
                basePriority += engulfedObject.Get<RenderPriorityOverride>().RenderPriority;
            }

            // Form phagosome as it is missing
            endosome = CreateEndosome(entity, ref spatial, engulfedObject, basePriority);
        }

        ref var relativePosition = ref engulfedObject.Get<AttachedToEntity>();

        if (animation.AnimationTimeElapsed < animation.LerpDuration)
        {
            animation.AnimationTimeElapsed += delta;

            var fraction = animation.AnimationTimeElapsed / animation.LerpDuration;

            // Ease out
            fraction = MathF.Sin(fraction * MathF.PI * 0.5f);

            if (animation.HasTargetPositionToLerp)
            {
                if (!animation.HasInitialPositionToLerp)
                {
                    animation.HasTargetPositionToLerp = false;
                    GD.PrintErr("Engulf animation has target position but no start position");
                }
                else
                {
                    relativePosition.RelativePosition =
                        animation.InitialPositionToLerp.Lerp(animation.TargetPositionToLerp, fraction);
                }
            }

            // There's an extra safety check here about the scale animation to not accidentally override things
            // if the object has already restored its real scale.
            // This shouldn't be necessary, but I added this here anyway when trying to debug a visual scale
            // flickering problem related to engulfing.
            // -hhyyrylainen
            if (animation.HasTargetScaleToLerp && animation.Interpolate)
            {
                if (!animation.HasInitialScaleToLerp)
                {
                    animation.HasTargetScaleToLerp = false;
                    GD.PrintErr("Engulf animation has target scale but no start scale");
                }
                else
                {
                    spatial.VisualScale = animation.InitialScaleToLerp.Lerp(animation.TargetScaleToLerp, fraction);
                    spatial.ApplyVisualScale = true;
                }
            }

            if (animation.HasTargetEndosomeScaleToLerp)
            {
                if (!animation.HasInitialEndosomeScaleToLerp)
                {
                    animation.HasTargetEndosomeScaleToLerp = false;
                    GD.PrintErr("Engulf animation has target endosome scale but no start endosome scale");
                }
                else
                {
                    endosome.Scale =
                        animation.InitialEndosomeScaleToLerp.Lerp(animation.TargetEndosomeScaleToLerp, fraction);
                }
            }

            // Endosome is parented to the visuals of the engulfed object, so its position shouldn't be updated
            // endosome.Translation = relativePosition.RelativePosition;

            return false;
        }

        // Snap values
        if (animation.HasTargetPositionToLerp)
            relativePosition.RelativePosition = animation.TargetPositionToLerp;

        // See the comment above where Interpolate is also referenced as to why it is here as well
        if (animation.HasTargetScaleToLerp && animation.Interpolate)
        {
            spatial.VisualScale = animation.TargetScaleToLerp;
            spatial.ApplyVisualScale = true;
        }

        if (animation.HasTargetEndosomeScaleToLerp)
            endosome.Scale = animation.TargetEndosomeScaleToLerp;

        StopBulkTransport(animation);

        return true;
    }

    private void HandleExpiringExpelledObjects(ref Engulfer engulfer, float delta)
    {
        if (engulfer.ExpelledObjects == null)
            return;

        foreach (var expelled in engulfer.ExpelledObjects)
        {
            tempWorkSpaceForTimeReduction.Add(new KeyValuePair<Entity, float>(expelled.Key,
                expelled.Value + delta));
        }

        foreach (var pair in tempWorkSpaceForTimeReduction)
        {
            // Remove expired items *or* entities that are not alive any more (so they cannot be engulfed again and
            // thus don't need tracking). Clearing old items early helps avoid rare situations with saves being
            // unloadable (due to duplicate null values in the dictionary).
            if (pair.Value >= Constants.ENGULF_EJECTED_COOLDOWN ||
                pair.Key == default(Entity) || !pair.Key.IsAliveAndNotNull())
            {
                engulfer.ExpelledObjects.Remove(pair.Key);
            }
            else
            {
                engulfer.ExpelledObjects[pair.Key] = pair.Value;
            }
        }

        tempWorkSpaceForTimeReduction.Clear();
    }

    private void SetPhagosomeColours(in Entity entity, Color colour)
    {
        if (!entityEngulfingEndosomeGraphics.TryGetValue(entity, out var endosomes))
            return;

        foreach (var endosomeEntry in endosomes)
        {
            endosomeEntry.Value.Tint = colour;
        }
    }

    /// <summary>
    ///   Performs the deletion of endosome operation. Note that contexts where the endosome may still be used
    ///   by an entity <see cref="RemoveEndosomeFromEntity"/> needs to be called
    /// </summary>
    /// <param name="endosome">The endosome object that is no longer required</param>
    private void DeleteEndosome(Endosome endosome)
    {
        try
        {
            if (endosome.IsQueuedForDeletion())
                return;

            endosome.QueueFree();
        }
        catch (ObjectDisposedException)
        {
            // This can happen when the engulfed entity's visual instance has already been destroyed, and
            // that resulted in the endosome graphics node to be deleted as it is parented there

            // Only print this message once as otherwise it gets printed quite a lot (at least in the benchmark)
            if (!endosomeDebugAlreadyPrinted)
            {
                GD.Print("Endosome was already disposed");
                endosomeDebugAlreadyPrinted = true;
            }

            // If caching is added already destroyed endosomes have to be skipped here
            // return;
        }

        // TODO: caching for endosomes (need to detach from the old parent)
    }

    private void CalculateAdditionalCompoundsInNewlyEngulfedObject(ref Engulfable engulfable,
        in Entity engulfableEntity)
    {
        engulfable.AdditionalEngulfableCompounds =
            engulfable.CalculateAdditionalDigestibleCompounds(engulfableEntity);

        if (engulfableEntity.Has<CompoundStorage>())
        {
            // TODO: check if this code is bad now because it is not as easy to access the digestible property of a
            // compound (this doesn't use a local reference to the simulation parameters as that would cause a lambda
            // capture).
            // Oxytoxy is not counted in digestion progress as it is just for dealing damage during the process.
            engulfable.InitialTotalEngulfableCompounds = engulfableEntity.Get<CompoundStorage>().Compounds
                .Where(c => SimulationParameters.GetCompound(c.Key).Digestible && c.Key != Compound.Oxytoxy)
                .Sum(c => c.Value);

#if DEBUG
            foreach (var entry in engulfableEntity.Get<CompoundStorage>().Compounds
                         .Where(c => SimulationParameters.GetCompound(c.Key).Digestible))
            {
                if (entry.Value < 0)
                    throw new Exception("Negative stored compound amount in engulfed cell");
            }
#endif
        }
        else
        {
            // This is a fallback against causing a crash here, but engulfing won't be able to digest anything
            engulfable.InitialTotalEngulfableCompounds = 0;
        }

        if (engulfable.AdditionalEngulfableCompounds != null)
        {
#if DEBUG
            foreach (var entry in engulfable.AdditionalEngulfableCompounds)
            {
                if (entry.Value < 0)
                    throw new Exception("Negative calculated additional compound");
            }
#endif

            engulfable.InitialTotalEngulfableCompounds +=
                engulfable.AdditionalEngulfableCompounds.Sum(c => c.Value);
        }
    }

    private void EjectEngulfablesOnDeath(Entity entity)
    {
        ref var engulfer = ref entity.Get<Engulfer>();

        if (engulfer.EngulfedObjects is not { Count: > 0 })
            return;

        // Immediately force-eject all the engulfed objects.
        // Loop is used here to be able to release all the objects that can be (are not dead / missing components)
        for (int i = engulfer.EngulfedObjects.Count - 1; i >= 0; --i)
        {
            ForceEjectSingleEngulfable(ref engulfer, entity, engulfer.EngulfedObjects![i]);
        }
    }

    private void ForceEjectSingleEngulfable(ref Engulfer engulfer, Entity entity, in Entity toEject)
    {
        if (!toEject.IsAliveAndHas<Engulfable>())
        {
            GD.Print("Skip ejecting engulfable on engulfer destroy as it no longer has engulfable component");
            return;
        }

        ref var engulfable = ref toEject.Get<Engulfable>();

        // This shouldn't happen, but here's this workaround to stop crashing
        if (engulfer.EngulfedObjects == null)
        {
            GD.PrintErr("Force ejection on engulfer that doesn't have engulfed object list setup is skipping " +
                "normal eject logic");

            PerformEjectionForceAndAttachedRemove(entity, ref engulfable, toEject);
            return;
        }

        CompleteEjection(ref engulfer, entity, ref engulfable, toEject, false);
    }
}
