namespace Systems;

using System;
using System.Runtime.CompilerServices;
using Arch.Buffer;
using Arch.Core;
using Arch.Core.Extensions;
using Arch.System;
using Components;
using Godot;
using World = Arch.Core.World;

/// <summary>
///   Handles microbe binding mode for creating microbe colonies
/// </summary>
/// <remarks>
///   <para>
///     This could have a pretty low runtime cost set, but the profiling run was done without colony binding
///     happening, so it is expected that actual colony binds happening will take much more time.
///   </para>
/// </remarks>
[ReadsComponent(typeof(CollisionManagement))]
[ReadsComponent(typeof(MicrobePhysicsExtraData))]
[ReadsComponent(typeof(WorldPosition))]
[ReadsComponent(typeof(AttachedToEntity))]
[ReadsComponent(typeof(Engulfable))]
[ReadsComponent(typeof(MicrobeEventCallbacks))]
[ReadsComponent(typeof(SpeciesMember))]
[WritesToComponent(typeof(Spawned))]
[WritesToComponent(typeof(MicrobeColony))]
[WritesToComponent(typeof(MicrobeColonyMember))]
[WritesToComponent(typeof(Physics))]
[RunsBefore(typeof(MicrobeFlashingSystem))]
[RunsAfter(typeof(MicrobeMovementSystem))]
[RunsAfter(typeof(EngulfingSystem))]
public partial class ColonyBindingSystem : BaseSystem<World, float>
{
    private readonly IWorldSimulation worldSimulation;

    private GameWorld? gameWorld;

    public ColonyBindingSystem(IWorldSimulation worldSimulation, World world) : base(world)
    {
        this.worldSimulation = worldSimulation;
    }

    public void SetWorld(GameWorld world)
    {
        gameWorld = world;
    }

    public override void BeforeUpdate(in float delta)
    {
        if (gameWorld == null)
            throw new InvalidOperationException("GameWorld not set");
    }

    [Query]
    [All<CellProperties, MicrobePhysicsExtraData, OrganelleContainer, MicrobeSpeciesMember, CollisionManagement,
        SoundEffectPlayer, CompoundStorage>]
    [None<AttachedToEntity>]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Update([Data] in float delta, ref MicrobeControl control, ref Health health,
        ref SpeciesMember speciesMember, Entity entity)
    {
        // Disallow binding to happen when dead
        if (health.Dead)
            return;

        if (control.State == MicrobeState.Unbinding)
        {
            // Just stop movement while doing unbinding (other systems and microbe input handle the rest)
            control.MovementDirection = Vector3.Zero;
        }
        else if (control.State == MicrobeState.Binding)
        {
            HandleBindingMode(ref control, entity, speciesMember.Species.PlayerSpecies, delta);
        }
    }

    private void HandleBindingMode(ref MicrobeControl control, in Entity entity, bool playerSpecies, float delta)
    {
        ref var organelles = ref entity.Get<OrganelleContainer>();
        ref var ourSpecies = ref entity.Get<MicrobeSpeciesMember>();

        if (!organelles.CanBind(ourSpecies.Species))
        {
            // Force exit binding mode if a cell that cannot bind has entered binding mode
            control.State = MicrobeState.Normal;
            return;
        }

        // Drain atp
        var cost = Constants.BINDING_ATP_COST_PER_SECOND * delta;

        if (playerSpecies)
            cost *= gameWorld!.WorldSettings.EnergyCostMultiplier;

        var compounds = entity.Get<CompoundStorage>().Compounds;

        if (compounds.TakeCompound(Compound.ATP, cost) < cost - 0.001f)
        {
            control.SetStateColonyAware(entity, MicrobeState.Normal);

            // Let the player know why they got thrown out of binding mode if running out of ATP
            entity.SendNoticeIfPossible(() =>
                new SimpleHUDMessage(Localization.Translate("NOTICE_BINDING_OUT_OF_ATP"), DisplayDuration.Short));

            return;
        }

        ref var soundPlayer = ref entity.Get<SoundEffectPlayer>();

        // To simplify the logic this audio is now played non-looping
        // TODO: if this sounds too bad with the sound volume no longer fading then this will need to change
        soundPlayer.PlaySoundEffectIfNotPlayingAlready(Constants.MICROBE_BINDING_MODE_SOUND, 0.6f);

        // For colony members no collisions can happen as the colony leader only has physics
        if (entity.Has<MicrobeColonyMember>())
            return;

        var count = entity.Get<CollisionManagement>().GetActiveCollisions(out var collisions);

        if (count <= 0)
            return;

        // Can't bind when membrane is not ready (note this doesn't manage to check colony members, so this isn't
        // an exact check, meaning the actual bind method can still fail later even if this check passes)
        ref var cellProperties = ref entity.Get<CellProperties>();

        // TODO: should this require an up to date membrane data?
        if (cellProperties.CreatedMembrane == null /*|| cellProperties.CreatedMembrane.IsChangingShape*/)
            return;

        ref var extraPhysicsData = ref entity.Get<MicrobePhysicsExtraData>();

        for (int i = 0; i < count; ++i)
        {
            ref var collision = ref collisions![i];

            if (collision.SecondEntity == Entity.Null || collision.SecondEntity == default(Entity))
                continue;

            if (!organelles.CanBindWith(ourSpecies.Species, collision.SecondEntity))
                continue;

            // Can't bind with an attached entity (engulfed entity for example)
            // The above check already checks against binding to something that is in a colony
            if (collision.SecondEntity.Has<AttachedToEntity>())
                continue;

            // Can't bind with something that is being engulfed. This needs to be checked separately from the
            // attached component, as when engulfing starts on the same update as this runs, the attached component
            // is only queued to be added. Binding such a cell would leave it in both the engulfer and the colony,
            // and once the engulfer ejects it, the colony would have a member without the attached component.
            // Engulfing runs before this system, so the phagocytosis step is already up to date here.
            if (collision.SecondEntity.Has<Engulfable>() &&
                collision.SecondEntity.Get<Engulfable>().PhagocytosisStep != PhagocytosisPhase.None)
            {
                continue;
            }

            // The second entity is not a full microbe (this shouldn't happen, but for safety this check is here)
            if (!collision.SecondEntity.Has<MicrobePhysicsExtraData>())
                continue;

            // Skip if trying to bind through a pilus
            if (extraPhysicsData.IsSubShapePilus(collision.FirstSubShapeData))
                continue;

            if (collision.SecondEntity.Get<MicrobePhysicsExtraData>()
                .IsSubShapePilus(collision.SecondSubShapeData))
            {
                continue;
            }

            if (!extraPhysicsData.MicrobeIndexFromSubShape(collision.FirstSubShapeData,
                    out var indexOfMemberToBindTo))
            {
                GD.PrintErr("Couldn't get colony member index to bind to");
                continue;
            }

            // Lock here to try to guarantee no entity is going to get attached to multiple colonies at the same
            // time
            lock (AttachedToEntityHelpers.EntityAttachRelationshipModifyLock)
            {
                // Binding can proceed
                if (BeginBind(ref control, entity, indexOfMemberToBindTo, collision.SecondEntity))
                {
                    // Try to bind at most once per update
                    break;
                }
            }
        }
    }

    private bool BeginBind(ref MicrobeControl control, in Entity primaryEntity, int indexOfMemberToBindTo,
        in Entity other)
    {
        if (other.IsAllZero() || !other.IsAliveAndNotNull())
        {
            GD.PrintErr("Binding attempted on a dead entity");
            return false;
        }

        // A recorder is used to record the new components to ensure thread safety here
        var recorder = worldSimulation.StartRecordingEntityCommands();

        bool success;

        // Create a colony if there isn't one yet
        if (!primaryEntity.Has<MicrobeColony>())
        {
            if (!primaryEntity.Has<MicrobeColonyMember>())
            {
                if (indexOfMemberToBindTo != 0)
                {
                    // This should never happen as the colony is not yet created, the parent cell is by itself so
                    // the index should always be 0
                    GD.PrintErr("Initial colony creation doesn't have parent entity index in colony of 0");
                    indexOfMemberToBindTo = 0;
                }

                // As the state is forced to normal when binding succeeds, set the initial colony state to normal
                // here
                var colony = new MicrobeColony(primaryEntity, MicrobeState.Normal, primaryEntity, other);

                if (colony.AddInitialColonyMember(primaryEntity, indexOfMemberToBindTo, other, recorder))
                {
                    // Add the colony component to the lead cell
                    recorder.Add(primaryEntity, colony);

                    // Report not being able to reproduce by the lead cell
                    MicrobeColonyHelpers.ReportReproductionStatusOnAddToColony(primaryEntity);

                    success = true;
                }
                else
                {
                    GD.PrintErr("Setting up data of initial colony member failed, canceling colony creation");
                    success = false;
                }
            }
            else
            {
                // This shouldn't happen as colony members shouldn't be able to collide
                GD.PrintErr("Entity that is part of another microbe colony can't become a colony leader");
                success = false;
            }
        }
        else
        {
            ref var colony = ref primaryEntity.Get<MicrobeColony>();

            success = HandleAddToColony(ref colony, primaryEntity, indexOfMemberToBindTo, other, recorder);

            if (success)
                control.SetStateColonyAware(primaryEntity, MicrobeState.Normal);
        }

        if (!success)
        {
            GD.PrintErr("Failed to bind a new cell to a colony, rolling back entity commands");
            worldSimulation.OnFailedRecordingEntityCommands(recorder);
            return false;
        }

        // Colony-aware set is used above if it can be
        control.State = MicrobeState.Normal;

        // Other cell control is set by MicrobeColonyHelpers.OnColonyMemberAdded

        worldSimulation.FinishRecordingEntityCommands(recorder);
        return true;
    }

    private bool HandleAddToColony(ref MicrobeColony colony, in Entity colonyEntity, int parentIndex,
        in Entity newCell, CommandBuffer entityCommandRecorder)
    {
        return colony.AddToColony(colonyEntity, parentIndex, newCell, entityCommandRecorder);
    }
}
