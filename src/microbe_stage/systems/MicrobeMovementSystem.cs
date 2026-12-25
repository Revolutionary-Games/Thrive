namespace Systems;

using System;
using System.Runtime.CompilerServices;
using Arch.Core;
using Arch.Core.Extensions;
using Arch.System;
using Components;
using Godot;
using World = Arch.Core.World;

/// <summary>
///   Handles applying <see cref="MicrobeControl"/> to a microbe
/// </summary>
/// <remarks>
///   <para>
///     The only write this does to <see cref="MicrobeControl"/> is ensuring the movement direction is normalized.
///   </para>
/// </remarks>
/// <remarks>
///   <para>
///     Marked as being on the main thread as that's a limitation of Arch ECS parallel processing.
///   </para>
/// </remarks>
[ReadsComponent(typeof(CellProperties))]
[ReadsComponent(typeof(WorldPosition))]
[ReadsComponent(typeof(AttachedToEntity))]
[ReadsComponent(typeof(MicrobeColony))]
[ReadsComponent(typeof(MicrobeTemporaryEffects))]
[ReadsComponent(typeof(SpeciesMember))]
[RunsAfter(typeof(PhysicsBodyCreationSystem))]
[RunsAfter(typeof(PhysicsBodyDisablingSystem))]
[RunsBefore(typeof(PhysicsBodyControlSystem))]
[RunsOnMainThread]
[RuntimeCost(18)]
public partial class MicrobeMovementSystem : BaseSystem<World, float>
{
    private readonly IWorldSimulation worldSimulation;
    private readonly PhysicalWorld physicalWorld;

    private GameWorld? gameWorld;

    // TODO: Constants.SYSTEM_HIGHER_ENTITIES_PER_THREAD
    public MicrobeMovementSystem(IWorldSimulation worldSimulation, PhysicalWorld physicalWorld, World world) :
        base(world)
    {
        this.worldSimulation = worldSimulation;
        this.physicalWorld = physicalWorld;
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

    private static float CalculateRotationSpeed(in Entity entity, ref OrganelleContainer organelles)
    {
        float rotationSpeed = organelles.RotationSpeed;

        // Note that cilia taking ATP is actually calculated later; this is the max speed rotation calculation only

        if (entity.Has<MicrobeColony>())
        {
            rotationSpeed = entity.Get<MicrobeColony>().ColonyRotationSpeed;
        }

        // Lower value is faster rotation
        if (CheatManager.Speed > 1 && entity.Has<PlayerMarker>())
            rotationSpeed /= CheatManager.Speed * 2;

        return rotationSpeed;
    }

    private static float TryActivateActomyosin(ref OrganelleContainer organelles, CompoundBag compounds,
        float energyCostMultiplier, float delta)
    {
        var actomyosinCost = Constants.ACTOMYOSIN_ENERGY_COST * organelles.ActomyosinComponents!.Count *
            delta * energyCostMultiplier;
        if (compounds.TakeCompound(Compound.ATP, actomyosinCost) >= 0.8f * actomyosinCost)
        {
            // Only "activate" actomyosin if there was ATP
            return organelles.CalculateEffectiveActomyosinCount();
        }

        return 0;
    }

    private static bool TryActivateAxon(CompoundBag compounds,
        float energyCostMultiplier, float delta)
    {
        var axonCost = Constants.AXON_ENERGY_COST * delta * energyCostMultiplier;
        if (compounds.TakeCompound(Compound.ATP, axonCost) >= 0.8f * axonCost)
        {
            // Only "activate" axon if there was ATP
            return true;
        }

        return false;
    }

    [Query(Parallel = true)]
    [None<MicrobeColonyMember>]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Update([Data] in float delta, ref Physics physics, ref OrganelleContainer organelles,
        ref MicrobeControl control, ref StrainAffected strainAffected, ref Health health, ref WorldPosition position,
        ref CompoundStorage compoundStorage, ref CellProperties cellProperties,
        ref MicrobeTemporaryEffects microbeTemporaryEffects, ref SpecializationFactor specializationFactor,
        in SpeciesMember speciesMember, Entity entity)
    {
        if (!physics.IsBodyEffectivelyEnabled())
            return;

        // Skip dead microbes being allowed to move, this is now needed as the death system keeps the physics body
        // alive so velocity still moves microbes for a bit even after death
        if (health.Dead)
        {
            // Disable control to make sure that the dead microbes don't maintain rotation or anything like that
            physicalWorld.DisableMicrobeBodyControl(physics.Body!);
            return;
        }

        if (entity.Has<MicrobeColonyMember>())
        {
            GD.PrintErr("Colony members shouldn't run movement system");
            return;
        }

        // Position is used to calculate the look direction
        var lookVector = control.LookAtPoint - position.Position;
        lookVector.Y = 0;
        var lookVectorLength = lookVector.Length();

        var turnAngle = (position.Rotation * Vector3.Forward).SignedAngleTo(lookVector, Vector3.Up);
        var unsignedTurnAngle = Math.Abs(turnAngle);

        // Linear function reaching 1 at CELL_TURN_INFLECTION_RADIANS
        var blendFactor = MathF.PI / 4.0f * MathF.Min(unsignedTurnAngle *
            (1.0f / Constants.CELL_TURN_INFLECTION_RADIANS), 1.0f);

        // Simplify turns to 90 degrees to keep a consistent turning speed
        if (turnAngle > 0.0f)
        {
            lookVector = (position.Rotation
                * new Vector3(-MathF.Sin(blendFactor), 0, -MathF.Cos(blendFactor))).Normalized();
        }
        else if (turnAngle < 0.0f)
        {
            lookVector = (position.Rotation
                * new Vector3(MathF.Sin(blendFactor), 0, -MathF.Cos(blendFactor))).Normalized();
        }
        else if (lookVectorLength > MathUtils.EPSILON)
        {
            // Normalize the vector when it has a length
            lookVector /= lookVectorLength;
        }
        else
        {
            // Without any difference with the look at point compared to the current position, default to looking
            // forward
            lookVector = Vector3.Forward;
        }

#if DEBUG
        if (!lookVector.IsNormalized())
            throw new Exception("Look vector not normalized");
#endif

        var up = Vector3.Up;

        // Math loaned from Godot.Transform.SetLookAt adapted to fit here and removed one extra operation
        // For some reason this results in an inverse quaternion, so for simplicity this is just flipped
        lookVector *= -1;
        var column0 = up.Cross(lookVector);
        var column1 = lookVector.Cross(column0);
        var wantedRotation =
            new Basis(column0.Normalized(), column1.Normalized(), lookVector).GetRotationQuaternion();

#if DEBUG
        if (!wantedRotation.IsNormalized())
            throw new Exception("Created target microbe rotation is not normalized");

        if (physics.Body!.IsDetached)
            throw new Exception("Trying to run microbe control on detached body");
#endif

        var rotationSpeed = CalculateRotationSpeed(entity, ref organelles);

        // Set up energy cost modifier for movement energy usage.
        var energyCostMultiplier = 1.0f;
        if (speciesMember.Species.PlayerSpecies)
            energyCostMultiplier *= gameWorld!.WorldSettings.EnergyCostMultiplier;

        var movementImpulse =
            CalculateMovementForce(entity, ref control, ref cellProperties, ref position, ref organelles,
                ref microbeTemporaryEffects, ref strainAffected, compoundStorage.Compounds,
                specializationFactor.TotalSpecializationBonus, energyCostMultiplier, delta);

        if (control.State == MicrobeState.MucocystShield)
        {
            rotationSpeed /= Constants.MUCOCYST_SPEED_MULTIPLIER;
            movementImpulse *= Constants.MUCOCYST_SPEED_MULTIPLIER;
        }

        physicalWorld.ApplyBodyMicrobeControl(physics.Body!, movementImpulse, wantedRotation, rotationSpeed);
    }

    private Vector3 CalculateMovementForce(in Entity entity, ref MicrobeControl control,
        ref CellProperties cellProperties, ref WorldPosition position,
        ref OrganelleContainer organelles, ref MicrobeTemporaryEffects temporaryEffects, ref StrainAffected strain,
        CompoundBag compounds, float totalSpecializationBonus, float energyCostMultiplier, float delta)
    {
        float strainMultiplier;

        if (control.MovementDirection == Vector3.Zero)
        {
            strainMultiplier = GetStrainAtpMultiplier(ref strain);
            strain.IsUnderStrain = false;

            // Remove ATP due to strain even if not moving (but only if strain is active, because otherwise this would
            // take the movement cost even while not moving, meaning the editor ATP balance bar would be totally
            // inaccurate)
            if (strainMultiplier > 1)
            {
                // This is calculated similarly to the regular movement cost for consistency
                // TODO: is it fine for this to be so punishing? By taking the base movement cost here even though
                // the cell is not moving (this could take just the portion of strain multiplier that is above 1)
                var strainCost = Constants.BASE_MOVEMENT_ATP_COST * organelles.HexCount * delta * strainMultiplier
                    * energyCostMultiplier;

                compounds.TakeCompound(Compound.ATP, strainCost);
            }

            // Slime jets work even when not holding down any movement keys
            var jetMovement = CalculateMovementFromSlimeJets(ref organelles, totalSpecializationBonus);

            if (entity.Has<MicrobeColony>())
                jetMovement += CalculateColonyMovementFromSlimeJets(entity);

            if (jetMovement == Vector3.Zero)
                return Vector3.Zero;

            return position.Rotation * jetMovement;
        }

        // Ensure no cells attempt to move on the y-axis
        control.MovementDirection.Y = 0;

        // Normalize if the length is over 1 to not allow diagonal movement to be very fast
        var length = control.MovementDirection.Length();

        // Movement direction should not be normalized *always* to allow different speeds
        if (length > 1)
        {
            control.MovementDirection /= length;
            length = 1;
        }

        // Base movement force
        float force = MicrobeInternalCalculations.CalculateBaseMovement(cellProperties.MembraneType,
            cellProperties.MembraneRigidity, organelles.HexCount, cellProperties.IsBacteria);

        bool usesSprintingForce = false;

        strainMultiplier = GetStrainAtpMultiplier(ref strain);

        if (control.Sprinting)
        {
            usesSprintingForce = true;
        }

        // Length is multiplied here so that cells that set very slow movement speed don't need to pay the entire
        // movement cost
        var cost = Constants.BASE_MOVEMENT_ATP_COST * organelles.HexCount * length * delta * strainMultiplier *
            energyCostMultiplier;

        var got = compounds.TakeCompound(Compound.ATP, cost);

        // Halve base movement speed if out of ATP
        if (got < cost)
        {
            // Not enough ATP to move at full speed
            force *= 0.5f;

            // Force out of sprint if not enough ATP
            if (usesSprintingForce)
            {
                control.Sprinting = false;
            }
        }

        // Apply base movement debuff if the cell is currently affected by one
        if (temporaryEffects.SpeedDebuffDuration > 0)
        {
            force *= 1 - Constants.MACROLIDE_BASE_MOVEMENT_DEBUFF;
        }

        // Speed from organelles (right now primarily flagella) (these also take ATP otherwise they won't work)
        var organelleForce = 0.0f;

        if (organelles.ThrustComponents != null && control.MovementDirection != Vector3.Zero)
        {
            foreach (var flagellum in organelles.ThrustComponents)
            {
                organelleForce += flagellum.UseForMovement(control.MovementDirection, compounds, Quaternion.Identity,
                    cellProperties.IsBacteria, totalSpecializationBonus, energyCostMultiplier, delta);
            }
        }

        bool hasColony = entity.Has<MicrobeColony>();

        if (control.MovementDirection != Vector3.Zero && hasColony)
        {
            try
            {
                CalculateColonyImpactOnMovementForce(ref entity.Get<MicrobeColony>(), ref organelles,
                    compounds, control.MovementDirection, cellProperties.IsBacteria, totalSpecializationBonus,
                    energyCostMultiplier, delta, ref force, ref organelleForce);
            }
            catch (Exception e)
            {
                // TODO: try to find out the real root cause of this problem rather than detecting and force disbanding
                // the colony here. Note there's similar block of code for the jet movement.
                GD.PrintErr("Error calculating colony movement force: " + e);

                var entityId = entity;

                Invoke.Instance.Perform(() =>
                {
                    GD.PrintErr("Force disbanding the colony that is in invalid state, entity: ", entityId);
                    MicrobeColonyHelpers.UnbindAllOutsideGameUpdate(entityId, worldSimulation, true);
                });
            }
        }

        // force from organelles is merged into the main force from here on.
        force += organelleForce;

        // The sprinting force multiplier is applied here so that it modifies the total force from all cells.
        // (if a colony is involved)
        if (usesSprintingForce && control.Sprinting)
        {
            force *= Constants.SPRINTING_FORCE_MULTIPLIER;

            strain.IsUnderStrain = true;
        }
        else
        {
            strain.IsUnderStrain = false;
        }

        if (control.SlowedBySlime)
            force /= Constants.MUCILAGE_IMPEDE_FACTOR;

        // Movement modifier from engulf (this used to be handled in the engulfing code, now it's here)
        // TODO: should colony member engulf states be separately calculated for movement? Right now this makes it
        // very powerful to not have the primary cell type able to engulf but having other engulfing cells.
        if (control.State == MicrobeState.Engulf)
            force *= Constants.ENGULFING_MOVEMENT_MULTIPLIER;

        if (CheatManager.Speed > 1 && entity.Has<PlayerMarker>())
        {
            force *= CheatManager.Speed;
        }

        var movementVector = control.MovementDirection * force;

        // Speed from jets (these are related to a non-rotated state of the cell so this is done before rotating
        // by the transform)
        movementVector += CalculateMovementFromSlimeJets(ref organelles, totalSpecializationBonus);

        // Handle colony jets
        if (hasColony)
            movementVector += CalculateColonyMovementFromSlimeJets(entity);

        // MovementDirection is proportional to the current cell rotation, so we need to rotate the movement
        // vector to work correctly
        return position.Rotation * movementVector;
    }

    private float GetStrainAtpMultiplier(ref StrainAffected strain)
    {
        var strainFraction = strain.CalculateStrainFraction();
        return strainFraction * Constants.STRAIN_TO_ATP_USAGE_COEFFICIENT + 1.0f;
    }

    private Vector3 CalculateMovementFromSlimeJets(ref OrganelleContainer organelles, float specializationBonus)
    {
        var movementVector = Vector3.Zero;

        if (organelles.SlimeJets is { Count: > 0 })
        {
            foreach (var jet in organelles.SlimeJets)
            {
                if (!jet.Active)
                    continue;

                // It might be better to consume the queued force always, but this probably results at most in just
                // one extra frame of thrust whenever the jets are engaged
                jet.ConsumeMovementForce(out var jetForce);
                movementVector += jetForce * specializationBonus;
            }
        }

        return movementVector;
    }

    private Vector3 CalculateColonyMovementFromSlimeJets(in Entity entity)
    {
        var movementVector = Vector3.Zero;

        // This can trigger similar errors as general colony movement calculation, so we use similar protection here
        try
        {
            ref var colony = ref entity.Get<MicrobeColony>();

            foreach (var colonyMember in colony.ColonyMembers)
            {
                // This doesn't really hurt as the slime jets were consumed above, but for consistency with basically
                // all other places code like this is needed we skip the leader here
                if (colonyMember == entity)
                    continue;

                if (!colonyMember.IsAliveAndHas<OrganelleContainer>())
                {
                    throw new Exception("Invalid colony member that doesn't have OrganelleContainer for jets: " +
                        colonyMember);
                }

                ref var memberOrganelles = ref colonyMember.Get<OrganelleContainer>();
                ref var specializationFactor = ref colonyMember.Get<SpecializationFactor>();

                movementVector += CalculateMovementFromSlimeJets(ref memberOrganelles,
                    specializationFactor.TotalSpecializationBonus);
            }
        }
        catch (Exception e)
        {
            // TODO: try to find out the real root cause of this problem rather than detecting and force disbanding
            // the colony here. Note there's similar block of code for the general movement
            GD.PrintErr("Error calculating colony jet movement: " + e);

            var entityId = entity;

            Invoke.Instance.Perform(() =>
            {
                GD.PrintErr("Force disbanding the colony that is in invalid state, entity: ", entityId);
                MicrobeColonyHelpers.UnbindAllOutsideGameUpdate(entityId, worldSimulation, true);
            });
        }

        return movementVector;
    }

    private void CalculateColonyImpactOnMovementForce(ref MicrobeColony microbeColony,
        ref OrganelleContainer leaderOrganelles, CompoundBag leaderCompounds, Vector3 movementDirection,
        bool isBacteria, float leaderTotalSpecializationBonus, float energyCostMultiplier, float delta, ref float force,
        ref float organelleForce)
    {
        // If this method is updated, the CalculateSpeed() method in CellBodyPlanInternalCalculations.cs
        // also has to be changed

        CellBodyPlanInternalCalculations.ModifyCellSpeedWithColony(ref force, microbeColony.ColonyMembers.Length);

        float effectiveActomyosinCount = 0;
        if (leaderOrganelles.ActomyosinComponents is { Count: > 0 })
        {
            effectiveActomyosinCount = TryActivateActomyosin(ref leaderOrganelles, leaderCompounds,
                energyCostMultiplier, delta) * leaderTotalSpecializationBonus;
        }

        var axonPower = 0.0f;
        var axonCount = 0;
        if (leaderOrganelles.HasAxon)
        {
            if (TryActivateAxon(leaderCompounds, energyCostMultiplier, delta))
            {
                axonPower = leaderTotalSpecializationBonus;
                ++axonCount;
            }
        }

        // Colony members have their movement update before organelle update, so that the movement organelles
        // see the direction.
        // The colony master should be already updated as the movement direction is either set by the
        // player input or microbe AI, neither of which will happen concurrently, so this should always get the
        // up-to-date value.
        foreach (var colonyMember in microbeColony.ColonyMembers)
        {
            // Colony leader processes the normal movement logic so it isn't taken into account here
            if (colonyMember == microbeColony.Leader)
                continue;

            // We have received a crash report with the OrganelleContainer fetch here, so this is an extra safety
            // check to not read an incorrect component but instead trigger an error early
            if (!colonyMember.IsAliveAndHas<OrganelleContainer>())
                throw new Exception("Invalid colony member in colony member movement calculation: " + colonyMember);

            // Flagella in colony members
            ref var organelles = ref colonyMember.Get<OrganelleContainer>();
            var memberCompounds = colonyMember.Get<CompoundStorage>().Compounds;
            var memberTotalSpecializationBonus = colonyMember.Get<SpecializationFactor>().TotalSpecializationBonus;

            if (organelles.ThrustComponents != null)
            {
                if (!colonyMember.IsAliveAndHas<AttachedToEntity>())
                {
                    // A colony member without AttachedToEntity component is totally invalid so this is a serious error
                    GD.PrintErr(
                        "A colony member without AttachedToEntity component in movement force thrust component " +
                        "calculation: " + colonyMember);
                    throw new Exception("Invalid colony member in colony member movement calculation: " + colonyMember);
                }

                var relativeRotation = colonyMember.Get<AttachedToEntity>().RelativeRotation;

                foreach (var flagellum in organelles.ThrustComponents)
                {
                    organelleForce += flagellum.UseForMovement(movementDirection, memberCompounds,
                        relativeRotation, isBacteria, memberTotalSpecializationBonus,
                        energyCostMultiplier, delta) * Constants.CELL_COLONY_MOVEMENT_FORCE_MULTIPLIER;
                }
            }

            if (organelles.ActomyosinComponents is { Count: > 0 })
            {
                effectiveActomyosinCount += TryActivateActomyosin(ref organelles, memberCompounds, energyCostMultiplier,
                    delta) * memberTotalSpecializationBonus;
            }

            if (organelles.HasAxon)
            {
                if (TryActivateAxon(memberCompounds, energyCostMultiplier, delta))
                {
                    axonPower += memberTotalSpecializationBonus;
                    ++axonCount;
                }
            }
        }

        // The coordination bonus from axons should apply to all propulsion granted by organelles
        var axonMovementMultiplier = CellBodyPlanInternalCalculations.CalculateAxonMovementMultiplier(axonPower,
            axonCount);
        organelleForce *= axonMovementMultiplier;

        // Actomyosin buffs the base movement of cells (not from organelles)
        if (effectiveActomyosinCount > 0)
        {
            // The bonus that Actomyosin applies to base movement is itself still affected by Axons
            force *= CellBodyPlanInternalCalculations.CalculateActomyosinMovementMultiplier(effectiveActomyosinCount *
                axonMovementMultiplier);
        }
    }
}
