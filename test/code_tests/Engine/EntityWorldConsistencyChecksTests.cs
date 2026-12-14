namespace ThriveTest.Engine.Tests;

using Arch.Core.Extensions;
using Components;
using Godot;
using Xunit;

public class EntityWorldConsistencyChecksTests
{
    [Fact]
    public void EntityWorldConsistencyChecks_ValidWorldHasNoProblems()
    {
        using var world = ThriveWorld.Create();

        var entity1 = world.Create(new WorldPosition(Vector3.Left, Quaternion.Identity));
        var entity2 = world.Create(new WorldPosition(Vector3.Right, Quaternion.Identity));
        var entity3 = world.Create(new WorldPosition(Vector3.Up, Quaternion.Identity), new PlayerMarker());
        entity2.Add(new PlayerMarker());

        world.Destroy(entity1);

        Assert.Equal(0, EntityWorldConsistencyChecks.CheckWorld(world, "test", 0));
        Assert.True(EntityWorldConsistencyChecks.IsEntityAccessible(world, entity2));
        Assert.True(EntityWorldConsistencyChecks.IsEntityAccessible(world, entity3));
        Assert.False(EntityWorldConsistencyChecks.IsEntityAccessible(world, entity1));
    }

    [Fact]
    public void EntityWorldConsistencyChecks_DetectsWrongSlot()
    {
        using var world = ThriveWorld.Create();

        var entity1 = world.Create(new WorldPosition(Vector3.Left, Quaternion.Identity));
        world.Create(new WorldPosition(Vector3.Right, Quaternion.Identity));

        // Purposefully break the entity info
        ref var data = ref world.GetEntityData(entity1);
        data.Slot = data.Slot with { Index = data.Slot.Index + 1 };

        Assert.True(EntityWorldConsistencyChecks.CheckWorld(world, "test", 0) > 0);
        Assert.False(EntityWorldConsistencyChecks.IsEntityAccessible(world, entity1));

        var description = EntityWorldConsistencyChecks.DescribeEntityState(world, entity1);
        Assert.Contains("found in archetype data at", description);
    }
}
