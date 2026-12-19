namespace Systems;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Arch.Core;
using Arch.Core.Extensions;
using Arch.System;
using Components;
using Godot;
using World = Arch.Core.World;

/// <summary>
///   Handles detected toxin collisions with microbes
/// </summary>
[ReadsComponent(typeof(MicrobeSpeciesMember))]
[ReadsComponent(typeof(SpeciesMember))]
[ReadsComponent(typeof(Health))]
[ReadsComponent(typeof(CellProperties))]
[ReadsComponent(typeof(MicrobeColony))]
[ReadsComponent(typeof(MicrobeColonyMember))]
[ReadsComponent(typeof(MicrobePhysicsExtraData))]
[ReadsComponent(typeof(OrganelleContainer))]
[ReadsComponent(typeof(MicrobeEventCallbacks))]
[RunsAfter(typeof(PhysicsCollisionManagementSystem))]
[RuntimeCost(0.25f)]
public partial class ToxinCollisionSystem : BaseSystem<World, float>
{
    /// <summary>
    ///   Holds a persistent instance of the collision filter callback to not need to create multiple delegates and
    ///   to make doubly sure this callback won't be garbage collected while the native side still has a reference to
    ///   it.
    /// </summary>
    private readonly PhysicalWorld.OnCollisionFilterCallback collisionFilter = FilterCollisions;

    /// <summary>
    ///   Difficulty setting for how much cells resist the toxin types they produce themselves
    /// </summary>
    private float toxinResistancePerOrganelle;

    public ToxinCollisionSystem(World world) : base(world)
    {
    }

    public void SetWorld(GameWorld world)
    {
        toxinResistancePerOrganelle = world.WorldSettings.ToxinResistancePerOrganelle;
    }

    /// <summary>
    ///   Collision filter to disable collisions with microbes the toxin can't damage
    /// </summary>
    /// <returns>False when should pass through</returns>
    private static bool FilterCollisions(ref PhysicsCollision collision)
    {
        if (collision.SecondEntity == Entity.Null)
            return true;

        try
        {
            // TODO: maybe this could cache something for slight speed up? (though the cache would need clearing
            // periodically)

            // Toxin is always the first entity as it is what registers this collision callback
            if (!collision.SecondEntity.Has<MicrobeSpeciesMember>())
            {
                // Hit something other than a microbe
                return true;
            }

            ref var speciesComponent = ref collision.SecondEntity.Get<MicrobeSpeciesMember>();

            try
            {
                ref var damageSource = ref collision.FirstEntity.Get<ToxinDamageSource>();

                // Don't hit microbes of the same species as the toxin shooter
                if (speciesComponent.Species.ID == damageSource.ToxinProperties.Species.ID)
                    return false;
            }
            catch (Exception e)
            {
                GD.PrintErr($"Entity that collided as a toxin is missing {nameof(ToxinDamageSource)} component: ",
                    e);
            }
        }
        catch (Exception e)
        {
            // Catch any exceptions to not let them escape up to the native code calling side which would blow
            // everything up
            GD.PrintErr("Unexpected error in collision filter: ", e);
        }

        // No reason why this shouldn't collide
        return true;
    }

    private static bool HandlePotentiallyDamagingCollision(ref PhysicsCollision collision, bool firedByPlayer,
        float toxinResistancePerOrganelle)
    {
        // TODO: switch this to also take ref once we use .NET 5 or newer:
        // https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.collectionsmarshal.asspan

        // TODO: see the TODOs about combining code with FilterCollisions

        var damageTarget = collision.SecondEntity;

        if (damageTarget == default(Entity))
            return false;

        // TODO: there is a pretty rare bug where the collision data has random entities in it

        // Skip if hit something that's not a microbe (we don't know how to damage other things currently)
        if (!damageTarget.IsAliveAndHas<SpeciesMember>())
            return false;

        var originalTarget = damageTarget;
        ref var speciesComponent = ref damageTarget.Get<SpeciesMember>();

        try
        {
            ref var damageSource = ref collision.FirstEntity.Get<ToxinDamageSource>();

            // Disallow friendly fire
            if (speciesComponent.Species.ID == damageSource.ToxinProperties.Species.ID)
                return false;

            // Pilus and colony handling requires extra data
            if (damageTarget.Has<MicrobePhysicsExtraData>())
            {
                ref var extraData = ref damageTarget.Get<MicrobePhysicsExtraData>();

                // Skip damage if hit a pilus
                if (extraData.IsSubShapePilus(collision.SecondSubShapeData))
                    return false;

                if (damageTarget.Has<MicrobeColony>())
                {
                    // Hit a microbe colony, forward the damage to the exact colony member that was hit
                    if (damageTarget.Get<MicrobeColony>().GetMicrobeFromSubShape(ref extraData,
                            collision.SecondSubShapeData, out var hitEntity))
                    {
                        damageTarget = hitEntity;
                    }
                }
            }

            ref var health = ref damageTarget.Get<Health>();

            if (health.Invulnerable)
            {
                // Consume this even though this won't deal damage
                return true;
            }

            var oldHealth = health.CurrentHealth;

            if (damageTarget.Has<CellProperties>())
            {
                var toxinType = damageSource.ToxinProperties.ToxinSubType;

                // Cells resist toxin types they produce themselves, which reduces both damage and debuff durations
                var toxinAmount = damageSource.ToxinAmount;

                if (damageTarget.Has<OrganelleContainer>())
                {
                    toxinAmount *= OrganelleContainerHelpers.GetToxinResistanceMultiplier(
                        damageTarget.Get<OrganelleContainer>().AvailableToxinTypes, toxinType,
                        toxinResistancePerOrganelle);
                }

                // These are checked within here to allow special effect toxins to try to damage non-cell things but
                // ultimately fail to apply their effect

                if (toxinType == ToxinType.Macrolide)
                {
                    // Speed debuff toxin
                    if (!damageTarget.Has<MicrobeTemporaryEffects>())
                    {
                        // Return false to indicate an error with a microbe that is missing the effects
                        return false;
                    }

                    ref var temporaryEffects = ref damageTarget.Get<MicrobeTemporaryEffects>();

                    // TODO: should there be a cooldown for when this can trigger again?
                    if (temporaryEffects.SpeedDebuffDuration <= 0)
                    {
                        damageTarget.SendNoticeIfPossible(() =>
                            new SimpleHUDMessage(Localization.Translate("NOTICE_HIT_BY_BASE_MOVEMENT_TOXIN")));
                    }

                    temporaryEffects.SpeedDebuffDuration = Constants.MACROLIDE_DEBUFF_DURATION * toxinAmount;
                    temporaryEffects.StateApplied = false;

                    return true;
                }

                if (toxinType == ToxinType.ChannelInhibitor)
                {
                    // ATP debuff toxin
                    if (!damageTarget.Has<MicrobeTemporaryEffects>())
                        return false;

                    ref var temporaryEffects = ref damageTarget.Get<MicrobeTemporaryEffects>();

                    // TODO: should there be a cooldown for when this can trigger again?
                    if (temporaryEffects.ATPDebuffDuration <= 0)
                    {
                        damageTarget.SendNoticeIfPossible(() =>
                            new SimpleHUDMessage(Localization.Translate("NOTICE_HIT_BY_ATP_TOXIN"),
                                DisplayDuration.Long));
                    }

                    // TODO: is it possible somehow to track this as a kill for player achievements?

                    temporaryEffects.ATPDebuffDuration = Constants.CHANNEL_INHIBITOR_DEBUFF_DURATION * toxinAmount;
                    temporaryEffects.StateApplied = false;

                    return true;
                }

                if (damageSource.ToxinProperties.HasSpecialEffect)
                    GD.PrintErr("Applying a special agent as just plain damage, this is likely wrong");

                float modifier = 1;

                if (damageTarget.Has<OrganelleContainer>())
                {
                    // Note for distributed damage this doesn't fully make sense as the damage would need to be
                    // different for different target cells
                    modifier = CalculateToxinOrganelleDamageMultiplier(ref damageTarget.Get<OrganelleContainer>(),
                        damageSource.ToxinProperties);
                }

                damageSource.ToxinProperties.DealDamage(originalTarget, toxinAmount * modifier, damageTarget);
            }
            else
            {
                // This is mostly a fallback that shouldn't trigger, so this isn't updated to target the full colony
                damageSource.ToxinProperties.DealDamage(ref health, damageTarget, damageSource.ToxinAmount);
            }

            if (health.CurrentHealth <= 0 && oldHealth > 0 && !health.Invulnerable &&
                Math.Abs(health.CurrentHealth - oldHealth) > 0.001f && firedByPlayer)
            {
                // Player has killed something with a toxin shot
                AchievementEvents.ReportPlayerMicrobeKill();
            }

            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr("Error processing toxin collision: ", e);

            // Destroy this toxin to avoid recurring error printing spamming
            return true;
        }
    }

    private static bool IsPlayerEntityInList(List<Entity>? entities)
    {
        if (entities != null)
        {
            foreach (var firingEntity in entities)
            {
                if (!firingEntity.IsAliveAndNotNull())
                    continue;

                if (firingEntity.Has<PlayerMarker>())
                {
                    return true;
                }

                if (firingEntity.Has<MicrobeColonyMember>())
                {
                    ref var memberData = ref firingEntity.Get<MicrobeColonyMember>();

                    if (memberData.ColonyLeader.IsAliveAndHas<PlayerMarker>())
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static float CalculateToxinOrganelleDamageMultiplier(ref OrganelleContainer organelleContainer,
        AgentProperties toxinProperties)
    {
        var oxygenParts = organelleContainer.OxygenUsingOrganelles;

        // For now all effects are based on oxygen use, so this method can just exit if there aren't any of those
        if (oxygenParts == 0)
            return 1;

        // Oxygen-targeting toxin has increased damage based on the number of oxygen-using parts
        if (toxinProperties.ToxinSubType == ToxinType.OxygenMetabolismInhibitor)
        {
            return 1 + Math.Min(oxygenParts * Constants.OXYGEN_INHIBITOR_DAMAGE_BUFF_PER_ORGANELLE,
                Constants.OXYGEN_INHIBITOR_DAMAGE_BUFF_MAX);
        }

        // Oxytoxy is less effective against targets with oxygen using organelles to model how those cells are
        // naturally adapted to avoid damage from oxygen
        if (toxinProperties.ToxinSubType == ToxinType.Oxytoxy)
        {
            return 1 - Math.Min(oxygenParts * Constants.OXYTOXY_DAMAGE_DEBUFF_PER_ORGANELLE,
                Constants.OXYTOXY_DAMAGE_DEBUFF_MAX);
        }

        return 1;
    }

    [Query]
    [All<Physics, TimedLife>]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Update(ref ToxinDamageSource damageSource, ref CollisionManagement collisions, in Entity entity)
    {
        // Quickly detect already hit projectiles
        if (damageSource.ProjectileUsed)
            return;

        if (!damageSource.ProjectileInitialized)
        {
            damageSource.ProjectileInitialized = true;

            // Need to set up callbacks etc. for this to work

            // TODO: make sure this system runs before the collision management to make sure no double data apply
            // happens

            collisions.CollisionFilter = collisionFilter;

            collisions.StartCollisionRecording(Constants.MAX_SIMULTANEOUS_COLLISIONS_TINY);

            collisions.StateApplied = false;
        }

        // Check for active collisions that count as a hit and use up this projectile
        var count = collisions.GetActiveCollisions(out var activeCollisions);

        if (count < 1)
            return;

        var ignoredCollisions = collisions.IgnoredCollisionsWith;
        bool firedByPlayer = IsPlayerEntityInList(ignoredCollisions);

        for (int i = 0; i < count; ++i)
        {
            ref var collision = ref activeCollisions![i];

            if (!HandlePotentiallyDamagingCollision(ref collision, firedByPlayer, toxinResistancePerOrganelle))
                continue;

            // Applied a damaging hit, destroy this toxin
            // TODO: We should probably get some *POP* effect here.

            // Expire right now
            ref var timedLife = ref entity.Get<TimedLife>();
            timedLife.TimeToLiveRemaining = -1;

            ref var physics = ref entity.Get<Physics>();

            // TODO: should this instead of disabling the further collisions be removed from the world immediately
            // to cause less of a physics impact?
            // physics.BodyDisabled = true;
            physics.DisableCollisionState = Physics.CollisionState.DisableCollisions;

            // And make sure the flag we check for is set immediately to not process this projectile again
            // (this is just extra safety against the time over callback configuration not working correctly)
            damageSource.ProjectileUsed = true;

            // Only deal damage at most to a single thing
            break;
        }
    }
}
