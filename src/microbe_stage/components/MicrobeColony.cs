namespace Components;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Arch.Buffer;
using Arch.Core;
using Arch.Core.Extensions;
using Godot;
using SharedBase.Archive;

/// <summary>
///   Microbe colony newMember. This component is added to the colony lead cell. This contains the overall info
///   about the cell colony or multicellular creature.
/// </summary>
public struct MicrobeColony : IArchivableComponent
{
    public const ushort SERIALIZATION_VERSION = 2;

    /// <summary>
    ///   All colony members of this colony. The cell at index 0 has to be the <see cref="Leader"/>. Only modify
    ///   this data through the helper methods to ensure everything is consistent.
    /// </summary>
    public Entity[] ColonyMembers;

    /// <summary>
    ///   Lead cell of the colony. This is the newMember that exists separately in the world; all others are
    ///   attached to it with <see cref="AttachedToEntity"/> components. Note this is always assumed to be the
    ///   same as the entity that has this <see cref="MicrobeColony"/> component on it.
    /// </summary>
    public Entity Leader;

    /// <summary>
    ///   This maps child cells to their parents in the colony hierarchy. All cells are merged into the leader,
    ///   but certain operations like removing cells need to not leave gaps in the colony for that this is used to
    ///   detect which cells are also lost if one cell is lost. Key is the dependent cell and the value is its
    ///   parent.
    /// </summary>
    public Dictionary<Entity, Entity> ColonyStructure;

    /// <summary>
    ///   The colony compounds. Use the <see cref="MicrobeColonyHelpers.GetCompounds"/> for accessing this as it
    ///   automatically sets this up if missing.
    /// </summary>
    public ColonyCompoundBag? ColonyCompounds;

    public float ColonyRotationSpeed;

    /// <summary>
    ///   The overall state of the colony, this variable is required to allow colonies where only some cells can
    ///   engulf to properly enter engulf mode etc. and ensure newly added cells pick up the right mode.
    /// </summary>
    public MicrobeState ColonyState;

    // Note that the following statistics should be accessed through the helpers to ensure that they have been
    // calculated. This is implemented like this to simplify spawning to not require full entities to exist at that
    // point. Instead, only when the properties are used they are calculated when the colony member entities are
    // certainly created.

    public int HexCount;

    /// <summary>
    ///   Cached approximate radius of the colony. 0 or negative is a placeholder value. To access this use
    ///   <see cref="MicrobeColonyHelpers.GetApproximateColonyRadius"/>
    /// </summary>
    public float CachedRadius;

    public bool CanEngulf;

    /// <summary>
    ///   Internal variable, don't touch.
    /// </summary>
    public bool DerivedStatisticsCalculated;

    public bool EntityWeightApplied;

    /// <summary>
    ///   Creates a new colony with a leader and cells attached to it. Assumes a flat hierarchy where all members
    ///   are directly attached to the leader
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     It is mandatory to call <see cref="MicrobeColonyHelpers.AddInitialColonyMember"/> on each of the
    ///     members *after* the leader to set up the state for the entities correctly.
    ///   </para>
    /// </remarks>
    public MicrobeColony(in Entity leader, MicrobeState initialState, params Entity[] allMembers)
    {
        if (allMembers.Length < 2)
            throw new ArgumentException("Microbe colony requires at least one lead cell and one member");

#if DEBUG
        if (allMembers[0] != leader || allMembers[1] == leader)
            throw new ArgumentException("Colony leader needs to be first in member array");
#endif

        Leader = leader;
        ColonyMembers = allMembers;

        // Grab initial state from the leader to preserve that (only really important for multicellular)
        ColonyState = initialState;

        ColonyStructure = new Dictionary<Entity, Entity>();

        foreach (var member in allMembers)
        {
            if (member == leader)
                continue;

            ColonyStructure[member] = leader;
        }

        ColonyRotationSpeed = 1;
        ColonyCompounds = null;

        HexCount = 0;
        CanEngulf = false;
        DerivedStatisticsCalculated = false;
        CachedRadius = 0;
        EntityWeightApplied = false;
    }

    /// <summary>
    ///   Creates a delay-filled microbe colony. Mainly used by <see cref="Systems.DelayedColonyOperationSystem"/>
    /// </summary>
    public MicrobeColony(bool delayAdded, in Entity leader, MicrobeState initialState)
    {
        // This parameter exists to differentiate the call signature from the fully immediately created colony
        // constructor
        if (!delayAdded)
            throw new ArgumentException("This constructor is for delay created colonies");

        _ = delayAdded;

        Leader = leader;

        // TODO: pooling
        // As we need to spawn the entities to add to the colony the next frame, we can only add the lead
        // cell here when constructing the colony
        ColonyMembers = [leader];

        ColonyState = initialState;

        ColonyStructure = new Dictionary<Entity, Entity>();

        ColonyRotationSpeed = 1;
        ColonyCompounds = null;

        HexCount = 0;
        CanEngulf = false;
        DerivedStatisticsCalculated = false;
        CachedRadius = 0;
        EntityWeightApplied = false;
    }

    public ushort CurrentArchiveVersion => SERIALIZATION_VERSION;
    public ThriveArchiveObjectType ArchiveObjectType => ThriveArchiveObjectType.ComponentMicrobeColony;

    public void WriteToArchive(ISArchiveWriter writer)
    {
        writer.WriteObject(ColonyMembers);
        writer.WriteAnyRegisteredValueAsObject(Leader);
        writer.WriteObject(ColonyStructure);
        writer.Write(ColonyRotationSpeed);
        writer.Write((int)ColonyState);
        writer.Write(HexCount);
        writer.Write(CanEngulf);
        writer.Write(DerivedStatisticsCalculated);
        writer.Write(EntityWeightApplied);
        writer.Write(CachedRadius);
    }
}

public static class MicrobeColonyHelpers
{
    // TODO: implement this (will need to swap all users of the member list to also read a new count variable
    // from the colony class)
    // public static readonly ArrayPool<Entity> MicrobeColonyMemberListPool = ArrayPool<Entity>.Create(100, 50);

    private static readonly List<Entity> DependentMembersToReparent = new();

    public static MicrobeColony ReadFromArchive(ISArchiveReader reader, ushort version)
    {
        if (version is > MicrobeColony.SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, MicrobeColony.SERIALIZATION_VERSION);

        return new MicrobeColony
        {
            ColonyMembers = reader.ReadObject<Entity[]>(),
            Leader = reader.ReadObject<Entity>(),
            ColonyStructure = reader.ReadObject<Dictionary<Entity, Entity>>(),
            ColonyRotationSpeed = reader.ReadFloat(),
            ColonyState = (MicrobeState)reader.ReadInt32(),
            HexCount = reader.ReadInt32(),
            CanEngulf = reader.ReadBool(),
            DerivedStatisticsCalculated = reader.ReadBool(),
            EntityWeightApplied = reader.ReadBool(),
            CachedRadius = version > 1 ? reader.ReadFloat() : 0,
        };
    }

    public static ColonyCompoundBag GetCompounds(this ref MicrobeColony colony)
    {
        if (colony.ColonyCompounds != null)
            return colony.ColonyCompounds;

        return colony.ColonyCompounds = new ColonyCompoundBag(colony.ColonyMembers);
    }

    /// <summary>
    ///   Whether one or more member of this colony is allowed to enter engulf mode. This is recalculated if
    ///   the value is not currently known.
    /// </summary>
    /// <returns>True if any can engulf</returns>
    public static bool CanEngulf(this ref MicrobeColony colony)
    {
        if (!colony.DerivedStatisticsCalculated)
            colony.UpdateColonyEntityCachedStatistics();

        return colony.CanEngulf;
    }

    /// <summary>
    ///   Hex count in the entire colony. Recalculates the value if it isn't currently known.
    /// </summary>
    /// <returns>Total number of organelle hexes in the colony</returns>
    public static int HexCount(this ref MicrobeColony colony)
    {
        if (!colony.DerivedStatisticsCalculated)
            colony.UpdateColonyEntityCachedStatistics();

        return colony.HexCount;
    }

    /// <summary>
    ///   The accumulation of all the colony member's <see cref="Engulfer.UsedEngulfingCapacity"/>.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This unfortunately is not cached as <see cref="Engulfer.UsedEngulfingCapacity"/> can change
    ///     every frame. And this is relatively expensive to calculate as this needs to read a lot of entities.
    ///   </para>
    /// </remarks>
    public static float CalculateUsedEngulfingCapacity(this ref MicrobeColony colony)
    {
#if DEBUG
        colony.DebugCheckColonyHasNoDeadEntities();
#endif

        float usedCapacity = 0;

        foreach (var colonyMember in colony.ColonyMembers)
        {
            ref var engulfer = ref colonyMember.Get<Engulfer>();
            usedCapacity += engulfer.UsedEngulfingCapacity;
        }

        return usedCapacity;
    }

    /// <summary>
    ///   Calculates the total ingest capacity of all members of a colony
    /// </summary>
    /// <returns>The ingestion storage size</returns>
    public static float CalculateTotalEngulfStorageSize(this ref MicrobeColony colony)
    {
        float capacity = 0;

        foreach (var colonyMember in colony.ColonyMembers)
        {
            ref var engulfer = ref colonyMember.Get<Engulfer>();
            capacity += engulfer.EngulfStorageSize;
        }

        return capacity;
    }

    /// <summary>
    ///   Calculates the total counts of special organelles in a colony
    /// </summary>
    public static void CalculateColonySpecialOrganelles(this ref MicrobeColony colony, out int agentVacuoles,
        out int slimeJets, out int mucocysts)
    {
        agentVacuoles = 0;
        slimeJets = 0;
        mucocysts = 0;

        // Check the presence of special organelles across colony members
        foreach (var colonyMember in colony.ColonyMembers)
        {
            ref var organelles = ref colonyMember.Get<OrganelleContainer>();

            agentVacuoles += organelles.AgentVacuoleCount;
            mucocysts += organelles.MucocystCount;
            slimeJets += organelles.SlimeJets?.Count ?? 0;
        }
    }

    /// <summary>
    ///   Returns the information about the presence of special organelles in a colony
    /// </summary>
    public static void GetColonySpecialOrganelles(this ref MicrobeColony colony, out bool hasAgentVacuoles,
        out bool hasSlimeJets, out bool hasMucocysts, out bool hasSignalingAgents)
    {
        colony.CalculateColonySpecialOrganelles(out var agentVacuoles, out var slimeJets, out var mucocysts);

        hasAgentVacuoles = agentVacuoles > 0;
        hasSlimeJets = slimeJets > 0;
        hasMucocysts = mucocysts > 0;
        hasSignalingAgents = false;

        foreach (var colonyMember in colony.ColonyMembers)
        {
            ref var organelles = ref colonyMember.Get<OrganelleContainer>();

            if (organelles.HasSignalingAgent)
            {
                hasSignalingAgents = true;
                return;
            }
        }
    }

    public static HashSet<(Compound Compound, float Range, float MinAmount, Color Colour)>?
        CollectUniqueCompoundDetections(this ref MicrobeColony colony)
    {
        HashSet<(Compound Compound, float Range, float MinAmount, Color Colour)>? result = null;

        foreach (var colonyMember in colony.ColonyMembers)
        {
            ref var organelles = ref colonyMember.Get<OrganelleContainer>();

            if (organelles.ActiveCompoundDetections != null)
            {
                result ??= new HashSet<(Compound Compound, float Range, float MinAmount, Color Colour)>();

                foreach (var entry in organelles.ActiveCompoundDetections)
                {
                    result.Add(entry);
                }
            }
        }

        return result;
    }

    public static HashSet<(Species TargetSpecies, float Range, Color Colour)>?
        CollectUniqueSpeciesDetections(this ref MicrobeColony colony)
    {
        HashSet<(Species TargetSpecies, float Range, Color Colour)>? result = null;

        foreach (var colonyMember in colony.ColonyMembers)
        {
            ref var organelles = ref colonyMember.Get<OrganelleContainer>();

            if (organelles.ActiveSpeciesDetections != null)
            {
                result ??= new HashSet<(Species TargetSpecies, float Range, Color Colour)>();

                foreach (var entry in organelles.ActiveSpeciesDetections)
                {
                    result.Add(entry);
                }
            }
        }

        return result;
    }

    /// <summary>
    ///   Calculates a rough overall radius of the colony.
    ///   Only possible once members are initialised with their membrane. The value is cached for future calls.
    /// </summary>
    /// <param name="colony">Colony to calculate a radius for</param>
    /// <returns>The radius of the colony *or* 0 if data is not available yet</returns>
    public static float GetApproximateColonyRadius(this ref MicrobeColony colony)
    {
        if (colony.CachedRadius > 0)
            return colony.CachedRadius;

        float maxRadiusSquared = 0;

        foreach (var cell in colony.ColonyMembers)
        {
            // Make sure leader is not unnecessarily processed, but if there exists a single member colony for a while,
            // it should be processed correctly
            if (cell == colony.Leader && colony.ColonyMembers.Length > 1)
                continue;

            float attachDistance = 0;

            if (cell.Has<AttachedToEntity>())
            {
                attachDistance = cell.Get<AttachedToEntity>().RelativePosition.LengthSquared();
            }
            else if (cell == colony.Leader)
            {
            }
            else
            {
                GD.PrintErr("Colony member has no attached component in radius calculation");
            }

            if (!cell.Has<CellProperties>())
            {
                GD.PrintErr("Cell colony has something that isn't a cell (CellProperties missing)");
                return 0;
            }

            // If data not ready yet, skip calculation
            var membrane = cell.Get<CellProperties>().CreatedMembrane;
            if (membrane == null)
                return 0;

            var radius = membrane.EncompassingCircleRadius;
            var distanceSquared = attachDistance + radius * radius;

            if (distanceSquared > maxRadiusSquared)
                maxRadiusSquared = distanceSquared;
        }

        var maxRadius = MathF.Sqrt(maxRadiusSquared);

        colony.CachedRadius = maxRadius;
        return maxRadius;
    }

    /// <summary>
    ///   Calculates the squared distance between the closest cells of two entities. If an entity is a colony leader,
    ///   all of its colony members are considered, otherwise just the entity's own position is used.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This uses cell centre positions, so the distance between membranes is less than this returns. Unlike
    ///     comparing just the positions of colony leaders, this works also for big colonies where the leader cells
    ///     cannot get close to each other.
    ///   </para>
    /// </remarks>
    /// <param name="first">First entity, must have a <see cref="WorldPosition"/></param>
    /// <param name="second">Second entity, must have a <see cref="WorldPosition"/></param>
    /// <returns>The squared distance between the closest cells</returns>
    public static float CalculateClosestCellDistanceSquared(in Entity first, in Entity second)
    {
        if (!first.TryGet<MicrobeColony>(out var colony))
            return CalculateDistanceSquaredToClosestCell(first.Get<WorldPosition>().Position, second);

        // The leader is included in the colony members so it doesn't need separate handling
        float closestDistanceSquared = float.MaxValue;

        foreach (var member in colony.ColonyMembers)
        {
            if (!member.IsAliveAndHas<WorldPosition>())
                continue;

            // This looks up the other colony's members once for each loop iteration, but the only alternative
            // would be temporary memory
            var distanceSquared = CalculateDistanceSquaredToClosestCell(member.Get<WorldPosition>().Position, second);

            if (distanceSquared < closestDistanceSquared)
                closestDistanceSquared = distanceSquared;
        }

        return closestDistanceSquared;
    }

    /// <summary>
    ///   Calculates the squared distance from a point to the closest cell of an entity (taking colony members into
    ///   account if the entity is a colony leader)
    /// </summary>
    public static float CalculateDistanceSquaredToClosestCell(Vector3 point, in Entity entity)
    {
        if (!entity.TryGet<MicrobeColony>(out var colony))
            return point.DistanceSquaredTo(entity.Get<WorldPosition>().Position);

        // The leader is included in the colony members so it doesn't need separate handling
        float closestDistanceSquared = float.MaxValue;

        foreach (var member in colony.ColonyMembers)
        {
            if (!member.IsAliveAndHas<WorldPosition>())
                continue;

            var distanceSquared = point.DistanceSquaredTo(member.Get<WorldPosition>().Position);

            if (distanceSquared < closestDistanceSquared)
                closestDistanceSquared = distanceSquared;
        }

        return closestDistanceSquared;
    }

    /// <summary>
    ///   Perform an action for all members of this cell's colony other than the leader
    /// </summary>
    public static void PerformForOtherColonyMembersThanLeader(this ref MicrobeColony colony, Action<Entity> action)
    {
        var skipEntity = colony.Leader;

        foreach (var cell in colony.ColonyMembers)
        {
            if (cell == skipEntity)
                continue;

            action(cell);
        }
    }

    public static bool GetMicrobeFromSubShape(this ref MicrobeColony colony,
        ref MicrobePhysicsExtraData physicsExtraData, uint subShape, out Entity microbe)
    {
        if (physicsExtraData.MicrobeIndexFromSubShape(subShape, out int microbeIndex))
        {
#if DEBUG
            if (microbeIndex == -1)
                throw new InvalidOperationException("Bad calculated microbe index");
#endif

            var members = colony.ColonyMembers;

            // In case the physics data is not yet up to date compared to the colony members, skip
            if (microbeIndex >= members.Length)
            {
                microbe = Entity.Null;
                return false;
            }

            microbe = members[microbeIndex];
            return true;
        }

        microbe = Entity.Null;
        return false;
    }

    /// <summary>
    ///   Adds a member to a colony. This takes in a recorder to ensure thread safety during a world update.
    /// </summary>
    /// <returns>
    ///   True when added. False if some data like membrane wasn't ready yet (this will print an error)
    /// </returns>
    public static bool AddToColony(this ref MicrobeColony colony, in Entity colonyEntity, int parentIndex,
        Entity newMember, CommandBuffer recorder)
    {
        if (newMember.Has<MicrobeColonyMember>())
            throw new ArgumentException("Microbe already is in a colony");

#if DEBUG
        if (colony.ColonyMembers.Contains(newMember))
        {
            throw new InvalidOperationException("Trying to add same newMember twice to colony");
        }
#endif

        ref var newMemberPosition = ref newMember.Get<WorldPosition>();
        ref var newMemberProperties = ref newMember.Get<CellProperties>();

        var parentMicrobe = colony.ColonyMembers[parentIndex];

        if (!CalculateColonyMemberAttachPosition(colonyEntity, parentMicrobe, newMemberPosition,
                newMemberProperties, out var offsetToColonyLeader, out var rotationToLeader))
        {
            return false;
        }

        // TODO: switch to using a pool here. Can't easily switch right now as the array length is used in various
        // places currently so having the length exceed the actual member count will be problematic
        var newMembers = new Entity[colony.ColonyMembers.Length + 1];

        for (int i = 0; i < colony.ColonyMembers.Length; ++i)
        {
            newMembers[i] = colony.ColonyMembers[i];
        }

        newMembers[colony.ColonyMembers.Length] = newMember;

        if (newMembers[0] != colony.Leader)
        {
            GD.PrintErr("Logic error in colony member add: leader is not first");

#if DEBUG
            if (Debugger.IsAttached)
                Debugger.Break();
#endif
        }

        colony.ColonyMembers = newMembers;

        colony.MarkMembersChanged();

        SetupColonyMemberData(ref colony, colonyEntity, parentIndex, newMember, offsetToColonyLeader,
            rotationToLeader, recorder);
        return true;
    }

    /// <summary>
    ///   Finishes adding a queued colony member. This is used by
    ///   <see cref="Systems.DelayedColonyOperationSystem"/>.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This automatically adjusts the parent index to +1 if the inserted member index is before the parent index.
    ///     This is done to make sure the parent index points to the intended member of the colony
    ///     and won't point to the newly added member, which would cause an invalid parent loop.
    ///   </para>
    /// </remarks>
    public static void FinishQueuedMemberAdd(this ref MicrobeColony colony, in Entity colonyEntity, int parentIndex,
        Entity newMember, int intendedNewMemberIndex, CommandBuffer recorder)
    {
        if (!newMember.Has<AttachedToEntity>())
        {
            throw new InvalidOperationException(
                "This add variant may only be called for partially already added entity");
        }

        if (newMember.Has<MicrobeColonyMember>())
            throw new ArgumentException("Microbe already is in a colony");

        if (intendedNewMemberIndex == 0)
            throw new ArgumentException("Intended new member index may not be 0");

#if DEBUG
        if (colony.ColonyMembers.Contains(newMember))
        {
            throw new InvalidOperationException("Trying to add same newMember twice to colony");
        }
#endif

        // TODO: switch to using a pool here. Can't easily switch right now as the array length is used in various
        // places currently so having the length exceed the actual member count will be problematic
        // When converting all uses of the member list need to be checked as this is set in quite many places
        var newMembers = new Entity[colony.ColonyMembers.Length + 1];

        // Specifying an index after all items is the same as specifying last. This makes sure that slightly out-of-
        // sync data in delayed apply colony membership doesn't cause issues.
        if (intendedNewMemberIndex >= newMembers.Length)
            intendedNewMemberIndex = newMembers.Length - 1;

        // Place at the intended index
        for (int i = 0; i < colony.ColonyMembers.Length && i < intendedNewMemberIndex; ++i)
        {
            newMembers[i] = colony.ColonyMembers[i];
        }

        newMembers[intendedNewMemberIndex] = newMember;

        for (int i = intendedNewMemberIndex + 1; i < newMembers.Length; ++i)
        {
            // As we inserted one new item, the items don't any more map 1-to-1 between the arrays
            newMembers[i] = colony.ColonyMembers[i - 1];
        }

        if (newMembers[0] != colony.Leader)
        {
            GD.PrintErr("Logic error in colony member add: leader is not first");

#if DEBUG
            if (Debugger.IsAttached)
                Debugger.Break();
#endif
        }

        colony.ColonyMembers = newMembers;

        colony.MarkMembersChanged();

        // If the new member is inserted before the parent index, increment the parent index
        if (parentIndex >= intendedNewMemberIndex)
            ++parentIndex;

        if (parentIndex == intendedNewMemberIndex)
        {
            throw new ArgumentException(
                "New member intended index and its parent's index ended up being the same (self would be parent)");
        }

        SetupDelayAddedColonyMemberData(ref colony, colonyEntity, parentIndex, newMember, recorder);
    }

    /// <summary>
    ///   Sets up an initial colony member that is added in the <see cref="MicrobeColony"/> constructor. Variant
    ///   of <see cref="AddToColony"/> that works a bit specially
    /// </summary>
    public static bool AddInitialColonyMember(this ref MicrobeColony colony, in Entity colonyEntity,
        int parentIndex, in Entity addedColonyMember, CommandBuffer recorder)
    {
        if (addedColonyMember.Has<MicrobeColonyMember>())
            throw new ArgumentException("Microbe already is in a colony");

        if (!colony.ColonyMembers.Contains(addedColonyMember))
            throw new InvalidOperationException("This can only be called on a microbe already in the colony");

        ref var newMemberPosition = ref addedColonyMember.Get<WorldPosition>();
        ref var newMemberProperties = ref addedColonyMember.Get<CellProperties>();

        var parentMicrobe = colony.ColonyMembers[parentIndex];

        // Calculate the attachment position
        // Note that if the multicellular growth is moved away from precomputed locations, this won't likely be
        // usable to calculate the positions instead
        if (!CalculateColonyMemberAttachPosition(colonyEntity, parentMicrobe, newMemberPosition,
                newMemberProperties, out var offsetToColonyLeader, out var rotationToLeader))
        {
            return false;
        }

        SetupColonyMemberData(ref colony, colonyEntity, parentIndex, addedColonyMember, offsetToColonyLeader,
            rotationToLeader, recorder);
        return true;
    }

    /// <summary>
    ///   Removes a member from this colony. If this is called directly check the usage of
    ///   <see cref="AttachedToEntityHelpers.EntityAttachRelationshipModifyLock"/>
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This can optionally not remove the attached component if it is still needed. For example, when things are
    ///     engulfed out of a colony.
    ///   </para>
    /// </remarks>
    /// <returns>True when the colony still exists. False if the entire colony was disbanded</returns>
    public static bool RemoveFromColonyAndDisbandIfEmpty(this ref MicrobeColony colony, in Entity colonyEntity,
        Entity removedMember, CommandBuffer recorder, bool removeAttachedComponent = true)
    {
        if (colonyEntity.Has<MulticellularGrowth>())
        {
            // Lost a member of the multicellular organism
            ref var growth = ref colonyEntity.Get<MulticellularGrowth>();
            growth.OnMulticellularColonyCellLost(ref colonyEntity.Get<OrganelleContainer>(),
                colonyEntity.Get<CompoundStorage>().Compounds, colonyEntity, removedMember);
        }

        if (!removedMember.IsAlive())
            throw new Exception("Cannot process a dead entity remove from a colony");

        bool removedMemberIsLeader = false;

        // Colony members or leader can be removed by this method
        if (removedMember.Has<MicrobeColony>())
        {
            removedMemberIsLeader = true;
        }
        else if (!removedMember.Has<MicrobeColonyMember>())
        {
            throw new ArgumentException("Microbe not a member of a colony (missing component)");
        }

        if (!colony.ColonyMembers.Contains(removedMember))
            throw new ArgumentException("Cannot remove a colony member who isn't actually a member");

        ref var control = ref colonyEntity.Get<MicrobeControl>();

        // Exit cell unbind mode if currently in it (as the user has selected something to unbind)
        if (control.State == MicrobeState.Unbinding || colony.ColonyState == MicrobeState.Unbinding)
        {
            control.SetStateColonyAware(colonyEntity, MicrobeState.Normal);
        }

        // TODO: should unbound cell have its state reset for example if it was in binding or engulf mode?

        // Need to recreate the physics body
        ref var cellProperties = ref colonyEntity.Get<CellProperties>();
        cellProperties.ShapeCreated = false;

        // Colony will disband if the root cell is removed, otherwise it will be in a terrible state
        if (colony.ColonyMembers.Length <= 2 || colonyEntity == removedMember)
        {
            // The whole colony is disbanding
            recorder.Remove<MicrobeColony>(colonyEntity);

            // Call the remove callback on the members
            for (int i = 0; i < colony.ColonyMembers.Length; ++i)
            {
                bool leader = true;

                var currentMember = colony.ColonyMembers[i];
                if (currentMember != colonyEntity)
                {
                    // Handle the normal cleanup here for the non-leader cells (we already queued delete of the
                    // entire colony component above)
                    QueueRemoveFormerColonyMemberComponents(currentMember, recorder,
                        currentMember != removedMember || removeAttachedComponent);
                    leader = false;
                }

                OnColonyMemberRemoved(currentMember, leader);
            }

            return false;
        }

        RemoveColonyMemberFromMemberList(ref colony, removedMember);

        if (!removedMemberIsLeader)
            QueueRemoveFormerColonyMemberComponents(removedMember, recorder, removeAttachedComponent);

        OnColonyMemberRemoved(removedMember, removedMemberIsLeader);

        // Re-parent (when possible) or remove colony members that depend on the removed member
        foreach (var entry in colony.ColonyStructure)
        {
            if (entry.Value == removedMember)
                DependentMembersToReparent.Add(entry.Key);
        }

        while (DependentMembersToReparent.Count > 0)
        {
            var next = DependentMembersToReparent[DependentMembersToReparent.Count - 1];

            // This is this way around to support recursive calls also adding things here
            DependentMembersToReparent.RemoveAt(DependentMembersToReparent.Count - 1);

            if (!next.IsAliveAndNotNull())
            {
                // This entity is already dead, this should hopefully never trigger. If this does, then this would
                // give some more info on a colony despawn crash problem.
                GD.PrintErr("Dependent colony member to re-parent is already dead, doing only " +
                    "light fallback cleanup");

                // It doesn't make sense to re-parent a dead cell
                colony.ColonyStructure.Remove(next);

                if (colony.ColonyMembers.Contains(next))
                    RemoveColonyMemberFromMemberList(ref colony, next);

                // Normal remove can't be performed, so the above emergency cleanup needs to be enough
                continue;
            }

            var newParent = colony.CalculateSensibleReParentIndex(ref next.Get<AttachedToEntity>(), in next);
            if (newParent != -1)
            {
                colony.ColonyStructure[next] = colony.ColonyMembers[newParent];
                if (next.Has<IntercellularMatrix>())
                {
                    ref var matrix = ref next.Get<IntercellularMatrix>();
                    matrix.ShouldRegenerateConnection = true;
                }
                else
                {
                    GD.PrintErr("IntercellularMatrix missing from colony member on disband unexpectedly: ", next);
                }

                continue;
            }

            // This might stackoverflow if we have absolute, hugely nested cell colonies, but there would probably
            // need to be colonies with thousands of cells, which would already choke the game so that isn't much
            // of a concern
            if (!colony.RemoveFromColonyAndDisbandIfEmpty(colonyEntity, next, recorder))
            {
                // Colony is entirely disbanded, doesn't make sense to continue removing things
                DependentMembersToReparent.Clear();
                return false;
            }
        }

        // Check against a logic error. All colony members ultimately depend on the leader, so the above early
        // exit must trigger if the colony leader is removed
        if (removedMember == colony.Leader)
            throw new Exception("Colony should have been fully disbanded when leader was removed");

        // Remove structure data regarding the removed member
        colony.ColonyStructure.Remove(removedMember);

        colony.MarkMembersChanged();

        // Colony still exists
        return true;
    }

    /// <summary>
    ///   Removes this cell and child cells from the colony. When multicellular bodies are forcefully split apart
    ///   this should use forceUnbind set to true as otherwise it will not work.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     If this is the colony leader, this disbands the whole colony
    ///   </para>
    /// </remarks>
    /// <returns>True if unbind happened</returns>
    public static bool UnbindAll(in Entity entity, CommandBuffer entityCommandRecorder, bool forcedUnbind,
        bool verboseErrors = false)
    {
        ref var control = ref entity.Get<MicrobeControl>();

        if (control.State is MicrobeState.Unbinding or MicrobeState.Binding)
        {
            control.SetStateColonyAware(entity, MicrobeState.Normal);
        }

        ref var organelles = ref entity.Get<OrganelleContainer>();

        if (!organelles.CanUnbind(ref entity.Get<SpeciesMember>(), entity, forcedUnbind, verboseErrors))
            return false;

        // TODO: once the colony leader can leave without the entire colony disbanding this perhaps should
        // keep the disband entire colony functionality
        // Colony!.RemoveFromColony(this); (when entity is a colony leader)
        var removed = RemoveFromColony(entity, entityCommandRecorder, verboseErrors);

        if (!removed && verboseErrors)
            GD.PrintErr("RemoveFromColony returned false");

        return removed;
    }

    /// <summary>
    ///   Removes the given entity from the microbe colony it is in (if any)
    /// </summary>
    /// <returns>True on success</returns>
    public static bool RemoveFromColony(in Entity entity, CommandBuffer entityCommandRecorder, bool verboseErrors,
        bool removeAttachedComponent = true)
    {
        lock (AttachedToEntityHelpers.EntityAttachRelationshipModifyLock)
        {
            if (entity.Has<MicrobeColony>())
            {
                ref var colony = ref entity.Get<MicrobeColony>();

                try
                {
                    colony.RemoveFromColonyAndDisbandIfEmpty(entity, entity, entityCommandRecorder,
                        removeAttachedComponent);
                }
                catch (Exception e)
                {
                    GD.PrintErr("Disbanding a colony for a leader failed: ", e);
                    return false;
                }
            }
            else if (entity.Has<MicrobeColonyMember>())
            {
                ref var member = ref entity.Get<MicrobeColonyMember>();

                if (!member.ColonyLeader.Has<MicrobeColony>())
                {
                    GD.PrintErr("Microbe colony lead newMember is invalid for unbind");
                    return false;
                }

                ref var colony = ref member.ColonyLeader.Get<MicrobeColony>();

                try
                {
                    colony.RemoveFromColonyAndDisbandIfEmpty(member.ColonyLeader, entity, entityCommandRecorder,
                        removeAttachedComponent);
                }
                catch (Exception e)
                {
                    GD.PrintErr("Disbanding a colony from a member failed: ", e);
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    ///   Variant of unbinding allowed to be called *only* outside the game update loop
    /// </summary>
    /// <returns>True when the unbinding happened</returns>
    public static bool UnbindAllOutsideGameUpdate(in Entity entity, IWorldSimulation entityWorld,
        bool forcedUnbind, bool verboseOutput = true)
    {
        if (entityWorld.Processing)
        {
            throw new InvalidOperationException("Cannot unbind all with this method while running a world simulation");
        }

        // Extra debugs checks to ensure the unbind function doesn't have serious bugs with incorrect component
        // handling
#if DEBUG
        Entity[]? members = null;

        if (entity.Has<MicrobeColony>())
        {
            ref var colony = ref entity.Get<MicrobeColony>();
            members = colony.ColonyMembers;
        }
#endif

        var recorder = entityWorld.StartRecordingEntityCommands();
        var result = UnbindAll(entity, recorder, forcedUnbind, verboseOutput);

        // TODO: should this skip applying the recorder if the operation failed

        recorder.Playback(entityWorld.EntitySystem);
        entityWorld.FinishRecordingEntityCommands(recorder);

#if DEBUG
        if (result)
        {
            if (entity.Has<MicrobeColony>() || entity.Has<MicrobeColonyMember>())
            {
                throw new Exception("Microbe colony unbind didn't delete components correctly");
            }

            if (members != null)
            {
                foreach (var member in members)
                {
                    if (member.Has<MicrobeColonyMember>() || member.Has<AttachedToEntity>())
                    {
                        throw new Exception("Microbe colony unbind didn't delete components correctly");
                    }
                }
            }
        }
#endif

        return result;
    }

    public static void ReportReproductionStatusOnAddToColony(in Entity entity)
    {
        if (entity.Has<MicrobeEventCallbacks>() && !entity.Has<MulticellularSpeciesMember>())
        {
            ref var callbacks = ref entity.Get<MicrobeEventCallbacks>();

            callbacks.OnReproductionStatus?.Invoke(entity, false);
        }
    }

    /// <summary>
    ///   Calculates an updated newMember weight for a microbe colony to be passed to the <see cref="Spawned"/>
    ///   component as a new value
    /// </summary>
    /// <returns>Recalculated newMember weight of the colony</returns>
    public static bool CalculateEntityWeight(this ref MicrobeColony colony, in Entity entity, out float weight)
    {
        // As a good enough approximation assume each cell is about as complex as the first cell
        var organelles = entity.Get<OrganelleContainer>().Organelles;

        if (organelles == null)
        {
            weight = 0;
            return false;
        }

        var singleCellWeight = OrganelleContainerHelpers.CalculateCellEntityWeight(organelles.Count);

        weight = singleCellWeight +
            CalculateColonyAdditionalEntityWeight(singleCellWeight, colony.ColonyMembers.Length);
        return true;
    }

    public static float CalculateColonyAdditionalEntityWeight(float singleCellWeight, int memberCount)
    {
        return singleCellWeight * Constants.MICROBE_COLONY_MEMBER_ENTITY_WEIGHT_MULTIPLIER * memberCount;
    }

    /// <summary>
    ///   Makes an entity that is being spawned into a fully grown multicellular colony
    /// </summary>
    /// <returns>How much the added colony members add entity weight</returns>
    public static float SpawnAsFullyGrownMulticellularColony(Entity entity, MulticellularSpecies species,
        ref MulticellularGrowth multicellularGrowth, float originalWeight, CommandBuffer commandBuffer)
    {
        int members = species.ModifiableGameplayCells.Count - 1;

        // Ignore fully spawning multicellular species that only have one cell in them
        if (members < 1)
            return 0;

        SetupColonyWithMembersDelayed(entity, members, commandBuffer);

        // All members are added, so mark as fully grown
        multicellularGrowth.NextBodyPlanCellToGrowIndex = species.ModifiableGameplayCells.Count;
        multicellularGrowth.CompoundsNeededForNextCell = null;

        return CalculateColonyAdditionalEntityWeight(originalWeight, members);
    }

    public static float SpawnAsPartialMulticellularColony(Entity entity, float originalWeight,
        int membersToAdd, ref MulticellularGrowth multicellularGrowth, CommandBuffer commandBuffer)
    {
        if (membersToAdd < 1)
        {
            GD.PrintErr("Spawn as partially grown colony was passed 0 as number of cells to add");
            return 0;
        }

        SetupColonyWithMembersDelayed(entity, membersToAdd, commandBuffer);

        // Adjust growth state to resume correctly after the added members
        multicellularGrowth.NextBodyPlanCellToGrowIndex += membersToAdd;
        multicellularGrowth.CompoundsNeededForNextCell = null;

        return CalculateColonyAdditionalEntityWeight(originalWeight, membersToAdd);
    }

    /// <summary>
    ///   Calculates the total rotation rate of a colony. Physics shape is not currently used.
    /// </summary>
    public static void CalculateRotationSpeed(this ref MicrobeColony colony)
    {
        // A colony is never valid with less than 2 members, but anyway we check here against invalid data
        if (colony.ColonyMembers.Length == 0)
        {
            GD.PrintErr("Colony has 0 members when rotation speed is being calculated");
            colony.ColonyRotationSpeed = 1;
            return;
        }

        // TODO: see the comment in MicrobeInternalCalculations.CalculateRotationSpeed about:
        // shape.TestYRotationInertiaFactor() how to make this take the colony shape into account in rotation to
        // be more physically accurate

        // Actomyosin acts as the key buff to keep the rotation rate reasonable. This is a float as multiple actomyosin
        // per cell give a small extra bonus
        float effectiveActomyosinCount = 0;
        float totalRotationSpeed = 0;
        bool leader = true;

        // We first calculate the axon and actomyosin bonuses, because the individual cell calculations will be using
        // them.
        var axonPower = 0.0f;
        var axonCount = 0;

        foreach (var colonyMember in colony.ColonyMembers)
        {
            try
            {
                ref var memberOrganelleContainer = ref colonyMember.Get<OrganelleContainer>();
                var memberTotalSpecializationBonus = colonyMember.Get<SpecializationFactor>().TotalSpecializationBonus;

                if (memberOrganelleContainer.HasAxon)
                {
                    axonPower += memberTotalSpecializationBonus;
                    ++axonCount;
                }

                effectiveActomyosinCount += memberOrganelleContainer.CalculateEffectiveActomyosinCount() *
                    memberTotalSpecializationBonus;
            }
            catch (Exception e)
            {
                GD.PrintErr("Failed to calculate rotation speed for microbe colony, " +
                    "member likely missing a required component: ", e);
            }
        }

        var axonBonus = CellBodyPlanInternalCalculations.CalculateAxonRotationMultiplier(axonPower, axonCount);
        var actomyosinMultiplier =
            CellBodyPlanInternalCalculations.CalculateActomyosinRotationMultiplier(effectiveActomyosinCount *
                axonBonus);

        foreach (var colonyMember in colony.ColonyMembers)
        {
            try
            {
                ref var memberOrganelleContainer = ref colonyMember.Get<OrganelleContainer>();
                var memberTotalSpecializationBonus =
                    colonyMember.Get<SpecializationFactor>().TotalSpecializationBonus;

                var rawRotation = MicrobeInternalCalculations.CalculateRotationSpeed(
                    memberOrganelleContainer.Organelles!.Organelles, memberTotalSpecializationBonus *
                    axonBonus, actomyosinMultiplier);

                // Bonus from position
                if (!leader)
                {
                    // This is the gameplay, full layout position, which means that this is likely more with big cells
                    // than the CellBodyPlanInternalCalculations's version.
                    var position = colonyMember.Get<AttachedToEntity>().RelativePosition;
                    rawRotation =
                        CellBodyPlanInternalCalculations
                            .AdjustedColonyMemberRotationFromPosition(position, rawRotation);
                }

                totalRotationSpeed += rawRotation;
            }
            catch (Exception e)
            {
                GD.PrintErr("Failed to calculate rotation speed for microbe colony, " +
                    "member likely missing a required component: ", e);
            }

            // First cell is the leader
            leader = false;
        }

        colony.ColonyRotationSpeed =
            CellBodyPlanInternalCalculations.CalculateFinalColonyRotation(
                totalRotationSpeed / colony.ColonyMembers.Length, colony.ColonyMembers.Length);
    }

    /// <summary>
    ///   Looks at all the existing colony members and picks the one that is most sensible for the new cell to
    ///   attach to in the colony.
    /// </summary>
    /// <returns>Parent index</returns>
    /// <remarks>
    ///   <para>
    ///     As the multicellular editor doesn't specify the parent cells of the cells in the body layout, this
    ///     method is used to determine dynamically which cell a given new colony member should be parented to.
    ///   </para>
    /// </remarks>
    public static int CalculateSensibleParentIndexForMulticellular(this ref MicrobeColony colony,
        ref AttachedToEntity calculatedPosition)
    {
        float bestDistance = float.MaxValue;
        int bestParentIndex = 0;

        var members = colony.ColonyMembers;

        for (int i = 0; i < members.Length; ++i)
        {
            float distance;
            if (i == 0)
            {
                // Colony leader has no attached to component
                distance = calculatedPosition.RelativePosition.LengthSquared();
            }
            else
            {
                distance = members[i].Get<AttachedToEntity>().RelativePosition
                    .DistanceSquaredTo(calculatedPosition.RelativePosition);
            }

            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestParentIndex = i;
            }
        }

        // Check against the exact starting value indicating nothing was found
        // ReSharper disable once CompareOfFloatsByEqualityOperator
        if (bestDistance == float.MaxValue)
            GD.PrintErr("Could not find sensible parent index to attach to colony");

        return bestParentIndex;
    }

    /// <summary>
    ///   This might be useful in the future to check body plan parent distances when taking into account the
    ///   growth order
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Looks at all the colony members until the given index (exclusive upper bound) and picks the one that is
    ///     most sensible for the new cell to attach to in the colony.
    ///   </para>
    /// </remarks>
    /// <returns>Parent index</returns>
    public static int CalculateSensibleParentIndexForMulticellularGrowthOrder(this ref MicrobeColony colony,
        int indexToAddTo, ref AttachedToEntity calculatedPosition)
    {
        if (indexToAddTo < 1)
            GD.PrintErr("Index to add to should be at least 1 when looking for colony parent to use");

        float bestDistance = float.MaxValue;
        int bestParentIndex = 0;

        var members = colony.ColonyMembers;

        for (int i = 0; i < members.Length && i < indexToAddTo; ++i)
        {
            float distance;
            if (i == 0)
            {
                // Colony leader has no attached to component
                distance = calculatedPosition.RelativePosition.LengthSquared();
            }
            else
            {
                distance = members[i].Get<AttachedToEntity>().RelativePosition
                    .DistanceSquaredTo(calculatedPosition.RelativePosition);
            }

            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestParentIndex = i;
            }
        }

        // Check against the exact starting value indicating nothing was found
        // ReSharper disable once CompareOfFloatsByEqualityOperator
        if (bestDistance == float.MaxValue)
            GD.PrintErr("Could not find sensible parent index to attach to colony");

        return bestParentIndex;
    }

    /// <summary>
    ///   Finds a good cell to reparent <paramref name="forCell"/> to; avoids its descendants.
    ///   Also avoids cells that are too far.
    /// </summary>
    /// <returns>
    ///   An index if there is a suitable parent, -1 otherwise.
    /// </returns>
    public static int CalculateSensibleReParentIndex(this ref MicrobeColony colony,
        ref AttachedToEntity attachedPosition, in Entity forCell)
    {
        float bestDistance = float.MaxValue;
        int bestParentIndex = -1;
        Entity bestParentEntity = Entity.Null;

        float radius = forCell.Get<CellProperties>().Radius;

        var members = colony.ColonyMembers;

        for (int i = 0; i < members.Length; ++i)
        {
            var cell = members[i];

            if (cell == forCell)
                continue;

            float distance;
            if (i == 0)
            {
                // Colony leader has no attached to component
                distance = attachedPosition.RelativePosition.LengthSquared();
            }
            else
            {
                distance = cell.Get<AttachedToEntity>().RelativePosition
                    .DistanceSquaredTo(attachedPosition.RelativePosition);
            }

            if (distance < bestDistance)
            {
                // An arbitrary condition, feel free to change
                float maxDistanceSquared = MathUtils.Square((radius + cell.Get<CellProperties>().Radius) * 3.0f);
                if (distance > maxDistanceSquared)
                    continue;

                // Go up the member's parent tree to see if it's a descendant of forCell
                // If bestParentEntity is reached, then this one is safe too (bestParentEntity was already checked)
                Entity current = cell;
                while (current != colony.Leader && current != forCell && current != bestParentEntity)
                {
                    current = colony.ColonyStructure[current];
                }

                if (current == forCell)
                {
                    // members[i] is a descendant of forCell and can't be its parent
                    continue;
                }

                bestDistance = distance;
                bestParentIndex = i;
            }
        }

        return bestParentIndex;
    }

    public static void DebugCheckColonyHasNoDeadEntities(this ref MicrobeColony colony)
    {
        foreach (var colonyMember in colony.ColonyMembers)
        {
            if (colonyMember.IsAllZero())
                throw new Exception("Colony has a default initialized entity reference in it");

            if (!colonyMember.IsAliveAndNotNull())
                throw new Exception("Colony has a non-alive member");
        }
    }

    /// <summary>
    ///   Called for each newMember that is added to a cell colony. Not called for the lead cell.
    /// </summary>
    private static void OnColonyMemberAdded(ref MicrobeColony colony, in Entity addedEntity)
    {
        ref var physics = ref addedEntity.Get<Physics>();
        physics.BodyDisabled = true;

        ref var control = ref addedEntity.Get<MicrobeControl>();

        // Move the added cell to the same state as the overall colony
        control.State = colony.ColonyState;

        ResetReadyToReproduceStatus(addedEntity);

        // Clear queued slime jet force
        control.QueuedSlimeSecretionTime = 0;

        ReportReproductionStatusOnAddToColony(addedEntity);

        if (!addedEntity.Has<BioProcesses>())
        {
            GD.PrintErr("A newly added colony member has no BioProcesses set");
            return;
        }

        if (!colony.Leader.IsAliveAndHas<BioProcesses>())
        {
            GD.PrintErr("Cell added to a colony with invalid leader (has no BioProcesses set)");
            return;
        }

        ref var bioProcesses = ref addedEntity.Get<BioProcesses>();

        if (colony.Leader.Get<BioProcesses>().ProcessStatistics != null)
        {
            // Make colony members also track processes if the leader is tracking processes
            bioProcesses.ProcessStatistics ??= new ProcessStatistics();
        }

        ApplyColonyProcessStatuses(ref colony, addedEntity, ref bioProcesses);
    }

    private static void ApplyColonyProcessStatuses(ref MicrobeColony colony, in Entity addedEntity,
        ref BioProcesses bioProcesses)
    {
        var processes = bioProcesses.ActiveProcesses;

        if (processes == null)
        {
            GD.PrintErr(
                "Couldn't apply process settings to a new colony member because of its ActiveProcesses being unset");
            return;
        }

        // This remembers the last member we read processes from for slightly reduced process component reading
        List<TweakedProcess>? memberProcesses = null;

        for (int i = 0; i < processes.Count; ++i)
        {
            var process = processes[i];

            bool enabled = true;
            bool found = false;

            // If we already know a member where we found good data, check again first in there
            if (memberProcesses != null)
            {
                foreach (var memberProcess in memberProcesses)
                {
                    if (memberProcess.Process == process.Process)
                    {
                        enabled = memberProcess.SpeedMultiplier > 0.0f;
                        found = true;
                        break;
                    }
                }
            }

            if (!found)
            {
                foreach (var member in colony.ColonyMembers)
                {
                    if (member == addedEntity)
                        continue;

                    memberProcesses = member.Get<BioProcesses>().ActiveProcesses;

                    if (memberProcesses == null)
                        continue;

                    foreach (var memberProcess in memberProcesses)
                    {
                        if (memberProcess.Process == process.Process)
                        {
                            enabled = memberProcess.SpeedMultiplier > 0.0f;
                            found = true;
                            break;
                        }
                    }

                    if (found)
                        break;
                }

                if (!found)
                    memberProcesses = null;
            }

            process.SpeedMultiplier = enabled ? 1.0f : 0.0f;
            processes[i] = process;
        }
    }

    /// <summary>
    ///   Called for each newMember that is removed from a cell colony. Also called for the colony lead cell when
    ///   colony is disbanding. Note that is in contrast to <see cref="OnColonyMemberAdded"/> which is not called
    ///   on the lead cell.
    /// </summary>
    private static void OnColonyMemberRemoved(in Entity removedEntity, bool wasLeader)
    {
        // Restore physics
        ref var physics = ref removedEntity.Get<Physics>();
        physics.BodyDisabled = false;

        if (removedEntity.Has<MicrobeEventCallbacks>())
        {
            ref var callbacks = ref removedEntity.Get<MicrobeEventCallbacks>();

            callbacks.OnUnbound?.Invoke(removedEntity);
        }

        // Reset reproduction status to cause a re-check afterwards to not lock the player out of the editor
        ResetReadyToReproduceStatus(removedEntity);

        // For the lead cell when disbanding the colony we don't want to reset all stuff
        if (wasLeader)
            return;

        if (removedEntity.Has<MicrobeAI>())
        {
            ref var ai = ref removedEntity.Get<MicrobeAI>();
            ai.ResetAI(removedEntity);
        }

        ref var control = ref removedEntity.Get<MicrobeControl>();

        // Reset movement to not immediately move after unbind
        control.MovementDirection = Vector3.Zero;

        // TODO: should we calculate a look at point here that doesn't cause immediate rotation?
    }

    private static void ResetReadyToReproduceStatus(Entity colonyMember)
    {
        if (colonyMember.Has<OrganelleContainer>())
        {
            ref var organelles = ref colonyMember.Get<OrganelleContainer>();
            organelles.AllOrganellesDivided = false;
        }
    }

    /// <summary>
    ///   Calculate the position of a new microbe to attach to a colony. Requires membrane data to be generated to
    ///   calculate an accurate position.
    /// </summary>
    /// <returns>True on success, false if data not ready for calculation yet</returns>
    private static bool CalculateColonyMemberAttachPosition(Entity colonyEntity, Entity parentMicrobe,
        WorldPosition newMemberPosition, CellProperties newMemberProperties, out Vector3 offsetToColonyLeader,
        out Quaternion rotationToLeader)
    {
        try
        {
            var targetWorldPosition = GetNewAttachPosition(ref parentMicrobe.Get<WorldPosition>(),
                ref parentMicrobe.Get<CellProperties>(), ref newMemberPosition, ref newMemberProperties);

            ref var leaderPosition = ref colonyEntity.Get<WorldPosition>();
            var inverseParentRotation = leaderPosition.Rotation.Inverse();

            // Convert result to be relative to the colony lead cell (which is the colony's base position)
            offsetToColonyLeader = inverseParentRotation * (targetWorldPosition - leaderPosition.Position);

            // Convert the rotation to keep the global rotation intact after attaching
            rotationToLeader = newMemberPosition.Rotation * inverseParentRotation;
        }
        catch (Exception e)
        {
            GD.PrintErr("Microbe colony related data not initialized enough to add colony member: ", e);
            offsetToColonyLeader = Vector3.Zero;
            rotationToLeader = Quaternion.Identity;
            return false;
        }

        return true;
    }

    /// <summary>
    ///   This method calculates the new world rotation and translation this microbe should have after attaching to
    ///   its microbe colony parent.
    ///   Note this explanation image was made for the old version of this method but may still be useful:
    ///   <a href="https://randomthrivefiles.b-cdn.net/documentation/fixed_colony_rotation_explanation_image.png">
    ///     Visual explanation
    ///   </a>
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This method used to calculate a relative offset, but now calculates a world position, which is less
    ///     efficient, but no one could come up with the right math for the harder way to solve this:
    ///     https://github.com/Revolutionary-Games/Thrive/issues/4666
    ///   </para>
    /// </remarks>
    /// <returns>Returns the world position</returns>
    private static Vector3 GetNewAttachPosition(ref WorldPosition colonyParentPosition,
        ref CellProperties colonyParentProperties,
        ref WorldPosition cellPosition, ref CellProperties cellProperties)
    {
        if (colonyParentProperties.CreatedMembrane == null)
            throw new InvalidOperationException("Colony parent cell has no membrane set");

        if (cellProperties.CreatedMembrane == null)
            throw new InvalidOperationException("Cell to add to colony has no membrane set");

        // A vector from the parent to me
        var vectorFromParent = cellPosition.Position - colonyParentPosition.Position;

        // A vector from me to the parent
        var vectorToParent = -vectorFromParent;

        var parentRotationInverse = colonyParentPosition.Rotation.Inverse();
        var cellRotationInverse = cellPosition.Rotation.Inverse();

        // These are in the local space of the given two cells respectively
        var vectorFromParentInLocalSpace = parentRotationInverse * vectorFromParent;

        var vectorToParentInLocalSpace = cellRotationInverse * vectorToParent;

        // Calculate membrane sizes that should be added to the distance between the center's of the cells so that
        // the cells don't overlap. The membrane points are in local coordinates so they are translated back to
        // world coordinates.
        var parentMembranePoint = colonyParentPosition.Rotation *
            colonyParentProperties.CreatedMembrane.GetVectorTowardsNearestPointOfMembrane(
                vectorFromParentInLocalSpace.X, vectorFromParentInLocalSpace.Z);

        var cellMembranePoint = cellPosition.Rotation *
            cellProperties.CreatedMembrane.GetVectorTowardsNearestPointOfMembrane(vectorToParentInLocalSpace.X,
                vectorToParentInLocalSpace.Z);

        // The cell membrane point is negated here to amplify the distance as it is the opposite sign of the parent
        // membrane point otherwise.
        var finalOffsetVector = parentMembranePoint - cellMembranePoint;

        return colonyParentPosition.Position + finalOffsetVector;
    }

    /// <summary>
    ///   Common code for new colony member setup
    /// </summary>
    private static void SetupColonyMemberData(ref MicrobeColony colony, in Entity colonyEntity, int parentIndex,
        in Entity newMember, Vector3 offsetToColonyLeader, Quaternion rotationToLeader,
        CommandBuffer recorder)
    {
        OnCommonColonyMemberSetup(ref colony, colonyEntity, parentIndex, newMember, recorder);

        recorder.Add(newMember, new AttachedToEntity(colonyEntity, offsetToColonyLeader, rotationToLeader));

        // Setup event forwarding
        if (colonyEntity.Has<MicrobeEventCallbacks>())
        {
            ref var originalEvents = ref colonyEntity.Get<MicrobeEventCallbacks>();

            if (!originalEvents.IsTemporary)
            {
                recorder.Add(newMember, originalEvents.CloneEventCallbacksForColonyMember());
            }
        }

        OnColonyMemberAdded(ref colony, newMember);
    }

    private static void SetupDelayAddedColonyMemberData(ref MicrobeColony colony, in Entity colonyEntity,
        int parentIndex, in Entity newMember, CommandBuffer recorder)
    {
        OnCommonColonyMemberSetup(ref colony, colonyEntity, parentIndex, newMember, recorder);

        // This variant is used for entities that have already the attached to component created

        OnColonyMemberAdded(ref colony, newMember);
    }

    private static void OnCommonColonyMemberSetup(ref MicrobeColony colony, Entity colonyEntity, int parentIndex,
        Entity newMember, CommandBuffer recorder)
    {
        if (parentIndex >= colony.ColonyMembers.Length)
            throw new ArgumentException("Cannot use out of range parent index for new colony member parent");

        ref var cellProperties = ref colonyEntity.Get<CellProperties>();

        // Need to recreate the physics body for this colony
        cellProperties.ShapeCreated = false;

        var parentMicrobe = colony.ColonyMembers[parentIndex];

        if (newMember == parentMicrobe)
            throw new ArgumentException("Entity cannot be its own parent in a colony");

        colony.ColonyStructure[newMember] = parentMicrobe;

        recorder.Add(newMember, new MicrobeColonyMember(colonyEntity));
    }

    /// <summary>
    ///   Removes a member from the colony. It is incorrect to call this with an entity which is not contained in
    ///   the list of members.
    /// </summary>
    /// <exception cref="Exception">If this is called with a member not in the list of members</exception>
    private static void RemoveColonyMemberFromMemberList(ref MicrobeColony colony, in Entity removedMember)
    {
        if (colony.Leader == removedMember)
        {
            throw new InvalidOperationException(
                "Colony must be disbanded rather than the leader removed like a member");
        }

        // TODO: pooling (see the TODO in the add method)
        // TODO: when recursively removing members somehow make sure that we don't need to keep creating more and
        // more of these lists...
        var newMembers = new Entity[colony.ColonyMembers.Length - 1];

        int writeIndex = 0;

        // Copy all members except the removed one
        for (int i = 0; i < colony.ColonyMembers.Length; ++i)
        {
            var member = colony.ColonyMembers[i];

            if (member == removedMember)
                continue;

            newMembers[writeIndex++] = member;
        }

        if (writeIndex != newMembers.Length)
        {
            throw new Exception("Logic error in new member array copy without member " +
                "(was it ensured removed member was in the list)");
        }

        if (newMembers.Length > 0 && newMembers[0] != colony.Leader)
        {
            GD.PrintErr("Logic error in colony member remove: leader is not first");

#if DEBUG
            if (Debugger.IsAttached)
                Debugger.Break();
#endif
        }

        colony.ColonyMembers = newMembers;
    }

    private static void MarkMembersChanged(this ref MicrobeColony colony)
    {
        colony.DerivedStatisticsCalculated = false;
        colony.CachedRadius = 0;
        colony.EntityWeightApplied = false;

        // TODO: maybe in some situations creating the compound bag could be entirely safely skipped here
        colony.GetCompounds().UpdateColonyMembers(colony.ColonyMembers);

        // Reset membrane visuals for all colony members so they recalculate with the new colony structure
        foreach (var member in colony.ColonyMembers)
        {
            if (member.IsAlive() && member.Has<OrganelleContainer>())
            {
                ref var organelleContainer = ref member.Get<OrganelleContainer>();
                organelleContainer.OrganelleVisualsCreated = false;
            }
        }
    }

    /// <summary>
    ///   Removes the components from the detached entity that no longer should be on it
    /// </summary>
    private static void QueueRemoveFormerColonyMemberComponents(in Entity removedMember,
        CommandBuffer recorder, bool removeAttachedComponent = true)
    {
        recorder.Remove<MicrobeColonyMember>(removedMember);

        // Cavity cells depend on the organism and cannot survive after losing their colony membership.
        if (removedMember.Has<MulticellularSpeciesMember>() &&
            removedMember.Get<MulticellularSpeciesMember>().IsCavity())
        {
            try
            {
                removedMember.Get<Health>().Kill();
            }
            catch (Exception e)
            {
                GD.PrintErr("Failed to kill detaching cavity cell: ", e);
            }
        }

        if (removeAttachedComponent)
            recorder.Remove<AttachedToEntity>(removedMember);

        // Destroy temporary event callbacks if they exist
        if (removedMember.Has<MicrobeEventCallbacks>())
        {
            if (removedMember.Get<MicrobeEventCallbacks>().IsTemporary)
            {
                recorder.Remove<MicrobeEventCallbacks>(removedMember);
            }
        }
    }

    private static void UpdateColonyEntityCachedStatistics(this ref MicrobeColony colony)
    {
        bool canEngulf = false;
        int hexCount = 0;
        bool success = true;

        foreach (var colonyMember in colony.ColonyMembers)
        {
            var organelles = colonyMember.Get<OrganelleContainer>().Organelles;

            if (organelles != null)
                hexCount += organelles.HexCount;

            if (colonyMember.Get<CellProperties>().MembraneType.CanEngulf)
                canEngulf = true;
        }

        colony.CanEngulf = canEngulf;

        if (success)
        {
            colony.HexCount = hexCount;
            colony.DerivedStatisticsCalculated = true;
        }
    }

    /// <summary>
    ///   Sets up a colony to be created for an entity after it is spawned. This works in a delayed way as the
    ///   entity is not known when it is being spawned, so normal colony creation doesn't work.
    /// </summary>
    private static void SetupColonyWithMembersDelayed(Entity entity, int membersAfterLeader,
        CommandBuffer commandBuffer)
    {
        commandBuffer.Add(entity, new DelayedMicrobeColony(membersAfterLeader, false));
    }
}
