using System;
using System.Text;
using Arch.Core;
using Godot;

/// <summary>
///   Debugging helpers to detect ECS world internal data becoming inconsistent (for example, an entity being in an
///   archetype chunk while the world entity info thinks that entity is dead or located somewhere else)
/// </summary>
/// <remarks>
///   <para>
///     These were added to try to find the root cause of hard-to-debug errors where <c>entity.Get</c> fails with a
///     <see cref="NullReferenceException"/> deep inside Arch for an entity that a query just returned. That can only
///     happen if the world entity info and the archetype data have got out of sync, so these checks look for that
///     state and print detailed info about it. None of the methods here are thread safe against structural changes,
///     so they must only be called when no systems can be modifying the world.
///   </para>
/// </remarks>
public static class EntityWorldConsistencyChecks
{
    /// <summary>
    ///   When true, world simulations check their world consistency at multiple points during each game update to
    ///   find out what part of the update breaks the world data. Defaults to on in debug builds, and automatically
    ///   turned on in other builds once an inconsistency is detected. Or can be toggled with a console command.
    ///   Performance impact seems quite minimal in debug mode.
    /// </summary>
#if DEBUG
    public static bool PerUpdateChecksEnabled { get; set; } = true;
#else
    public static bool PerUpdateChecksEnabled { get; set; }
#endif

    /// <summary>
    ///   Checks if an entity (that is known to be stored in some archetype) is valid to access through the normal
    ///   entity component access methods
    /// </summary>
    /// <param name="world">The world the entity should be in</param>
    /// <param name="entity">Entity to check</param>
    /// <returns>True if everything is fine, false if the entity info is inconsistent</returns>
    public static bool IsEntityAccessible(World world, in Entity entity)
    {
        if (entity.WorldId != world.Id)
            return false;

        if (!world.IsAlive(entity))
            return false;

        ref var data = ref world.GetEntityData(entity);

        if (!world.Archetypes.TryGetById(data.ArchetypeId, out var archetype))
            return false;

        // Make sure the slot the entity info points to actually contains this entity, otherwise component access
        // would read some other entity's data
        var slot = data.Slot;
        if (slot.ChunkIndex < 0 || slot.ChunkIndex >= archetype.ChunkCount)
            return false;

        ref var chunk = ref archetype.GetChunk(slot.ChunkIndex);

        if (slot.Index < 0 || slot.Index >= chunk.Count)
            return false;

        return chunk.Entities[slot.Index] == entity;
    }

    /// <summary>
    ///   Generates a detailed text description of the internal state of an entity for debugging purposes
    /// </summary>
    /// <param name="world">The world the entity is expected to be in</param>
    /// <param name="entity">The entity to describe</param>
    /// <returns>Text describing the state</returns>
    public static string DescribeEntityState(World world, in Entity entity)
    {
        var builder = new StringBuilder();

        builder.Append("Entity: ");
        builder.Append(entity);
        builder.Append(", expected world id: ");
        builder.Append(world.Id);

        try
        {
            if (entity.WorldId != world.Id)
            {
                builder.Append(", WORLD ID MISMATCH");

                var worlds = World.Worlds;
                if (entity.WorldId < 0 || entity.WorldId >= worlds.Length)
                {
                    builder.Append(" (entity world id is out of range of known worlds)");
                }
                else
                {
                    builder.Append(" (world slot for entity world id is ");
                    if (worlds[entity.WorldId] == null!)
                    {
                        builder.Append("null");
                    }
                    else
                    {
                        builder.Append(ReferenceEquals(worlds[entity.WorldId], world) ?
                            "the expected world" :
                            "another world");
                    }

                    builder.Append(')');
                }
            }

            builder.Append(", alive: ");
            builder.Append(world.IsAlive(entity));

            var data = world.GetEntityData(entity);

            builder.Append(", info version: ");
            builder.Append(data.Version);
            builder.Append(", info slot: ");
            builder.Append(data.Slot.ChunkIndex);
            builder.Append(':');
            builder.Append(data.Slot.Index);

            if (!world.Archetypes.TryGetById(data.ArchetypeId, out var infoArchetype))
            {
                builder.Append(", info archetype: NULL (world considers this entity id to not exist)");
            }
            else
            {
                builder.Append(", info archetype: ");
                builder.Append(infoArchetype.Signature);

                // Check what is actually in the slot the entity info points to
                if (data.Slot.ChunkIndex >= 0 && data.Slot.ChunkIndex < infoArchetype.ChunkCount)
                {
                    ref var chunk = ref infoArchetype.GetChunk(data.Slot.ChunkIndex);

                    if (data.Slot.Index >= 0 && data.Slot.Index < chunk.Count)
                    {
                        builder.Append(", entity in info slot: ");
                        builder.Append(chunk.Entities[data.Slot.Index]);
                    }
                    else
                    {
                        builder.Append(", info slot index is out of range for chunk with count: ");
                        builder.Append(chunk.Count);
                    }
                }
                else
                {
                    builder.Append(", info slot chunk is out of range for archetype with chunk count: ");
                    builder.Append(infoArchetype.ChunkCount);
                }
            }

            // Find where the entity actually is in the archetypes (slow, but this is only used in error situations)
            builder.Append(", found in archetype data at: ");
            bool found = false;

            var archetypes = world.Archetypes;
            for (int i = 0; i < archetypes.Count; ++i)
            {
                var archetype = archetypes.Items[i];

                for (int chunkIndex = 0; chunkIndex < archetype.ChunkCount; ++chunkIndex)
                {
                    ref var chunk = ref archetype.GetChunk(chunkIndex);
                    var entities = chunk.Entities;

                    for (int entityIndex = 0; entityIndex < chunk.Count; ++entityIndex)
                    {
                        if (entities[entityIndex].Id != entity.Id)
                            continue;

                        if (found)
                            builder.Append("; ");

                        found = true;
                        builder.Append('[');
                        builder.Append(archetype.Signature);
                        builder.Append(" at ");
                        builder.Append(chunkIndex);
                        builder.Append(':');
                        builder.Append(entityIndex);
                        builder.Append(" as ");
                        builder.Append(entities[entityIndex]);
                        builder.Append(']');
                    }
                }
            }

            if (!found)
                builder.Append("nowhere");
        }
        catch (Exception e)
        {
            builder.Append(", failed to fully describe entity due to: ");
            builder.Append(e.Message);
        }

        return builder.ToString();
    }

    /// <summary>
    ///   Checks that all entities stored in all archetypes match the world's entity info
    /// </summary>
    /// <param name="world">World to check</param>
    /// <param name="context">Context to include in printed error messages</param>
    /// <param name="maxPrintedProblems">How many detected problems are printed at most</param>
    /// <returns>The number of found problems</returns>
    /// <remarks>
    ///   <para>
    ///     This doesn't allocate memory when no problems are found so this is fine to call each game update, but this
    ///     does need to loop over all entities so this shouldn't be called way too often.
    ///   </para>
    /// </remarks>
    public static int CheckWorld(World world, string context, int maxPrintedProblems = 5)
    {
        int problems = 0;
        int totalEntities = 0;

        var archetypes = world.Archetypes;
        for (int i = 0; i < archetypes.Count; ++i)
        {
            var archetype = archetypes.Items[i];

            for (int chunkIndex = 0; chunkIndex < archetype.ChunkCount; ++chunkIndex)
            {
                ref var chunk = ref archetype.GetChunk(chunkIndex);
                var entities = chunk.Entities;
                int count = chunk.Count;
                totalEntities += count;

                for (int entityIndex = 0; entityIndex < count; ++entityIndex)
                {
                    var entity = entities[entityIndex];

                    string? problem = null;

                    if (entity.WorldId != world.Id)
                    {
                        problem = "entity has wrong world id";
                    }
                    else if (!world.IsAlive(entity))
                    {
                        problem = "entity is in archetype data but the world doesn't consider it alive";
                    }
                    else
                    {
                        var data = world.GetEntityData(entity);

                        if (data.ArchetypeId != archetype.Id)
                        {
                            problem = "entity info points to a different archetype than where the entity is stored";
                        }
                        else if (data.Slot.ChunkIndex != chunkIndex || data.Slot.Index != entityIndex)
                        {
                            // The printed entity state description includes both the info slot and actual location.
                            // This is a constant to not allocate memory when the problems are not printed.
                            problem = "entity info slot doesn't match actual location";
                        }
                    }

                    if (problem == null)
                        continue;

                    ++problems;

                    if (problems <= maxPrintedProblems)
                    {
                        GD.PrintErr($"ECS world consistency problem ({context}): {problem}, in archetype " +
                            $"{archetype.Signature}, details: {DescribeEntityState(world, entity)}");
                    }
                }
            }
        }

        if (totalEntities != world.Size)
        {
            ++problems;

            if (problems <= maxPrintedProblems)
            {
                GD.PrintErr($"ECS world consistency problem ({context}): archetypes contain {totalEntities} " +
                    $"entities but world size is {world.Size}");
            }
        }

        if (problems > maxPrintedProblems && maxPrintedProblems > 0)
        {
            GD.PrintErr($"ECS world consistency check ({context}) found {problems} problems in total " +
                $"(only first {maxPrintedProblems} were printed)");
        }

        return problems;
    }

    [Command("ecs-consistency", false,
        "Turns on or off ECS world consistency checks at multiple points in each world simulation update.")]
    private static void CommandSetConsistencyChecks(CommandContext context, bool enabled)
    {
        PerUpdateChecksEnabled = enabled;
        context.Print($"ECS world consistency checks are now {(enabled ? "on" : "off")}");
    }

    [Command("ecs-consistency", false, "Shows whether ECS world consistency checks are on.")]
    private static void CommandShowConsistencyChecks(CommandContext context)
    {
        context.Print($"ECS world consistency checks are {(PerUpdateChecksEnabled ? "on" : "off")}");
    }
}
