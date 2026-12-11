// This file contains all the different microbe stage spawner types
// just so that they are in one place.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Arch.Buffer;
using Arch.Core;
using Arch.Core.Extensions;
using Components;
using Godot;
using Xoshiro.PRNG32;
using Xoshiro.PRNG64;

/// <summary>
///   Helpers for making different types of spawners
/// </summary>
public static class Spawners
{
    public static MicrobeSpawner MakeMicrobeSpawner(Species species, IMicrobeSpawnEnvironment spawnEnvironment)
    {
        return new MicrobeSpawner(species, spawnEnvironment);
    }

    public static ChunkSpawner MakeChunkSpawner(ChunkConfiguration chunkType)
    {
        return new ChunkSpawner(chunkType);
    }

    public static CompoundCloudSpawner MakeCompoundSpawner(Compound compound,
        CompoundCloudSystem clouds, float amount)
    {
        return new CompoundCloudSpawner(compound, clouds, amount);
    }
}

/// <summary>
///   Helper functions for spawning various things
/// </summary>
public static class SpawnHelpers
{
    // Arch requires knowing the components beforehand to spawning, so we need to configure this lot of data here
    private static readonly Signature CellBurstSignature = new(typeof(WorldPosition), typeof(SpatialInstance),
        typeof(PredefinedVisuals), typeof(TimedLife), typeof(CellBurstEffect));

    private static readonly Signature IronProjectileSignature = new(typeof(WorldPosition), typeof(SpatialInstance),
        typeof(TimedLife), typeof(FadeOutActions), typeof(Physics), typeof(SimpleShapeCreator),
        typeof(PhysicsShapeHolder), typeof(CollisionManagement), typeof(ManualPhysicsControl),
        typeof(PredefinedVisuals), typeof(SiderophoreProjectile));

    private static readonly Signature AgentProjectileSignature = new(typeof(WorldPosition), typeof(SpatialInstance),
        typeof(TimedLife), typeof(FadeOutActions), typeof(Physics), typeof(SimpleShapeCreator),
        typeof(PhysicsShapeHolder), typeof(CollisionManagement), typeof(ManualPhysicsControl),
        typeof(PredefinedVisuals), typeof(ToxinDamageSource), typeof(ReadableName));

    private static readonly ComponentType[] ChunkSignatureBase =
    [
        typeof(WorldPosition), typeof(PathLoadedSceneVisuals),
        typeof(SpatialInstance), typeof(Physics), typeof(PhysicsShapeHolder), typeof(EntityRadiusInfo),
        typeof(CollisionManagement), typeof(CurrentAffected), typeof(ManualPhysicsControl), typeof(CountLimited),
        typeof(ReadableName),
    ];

    private static readonly Dictionary<ChunkComponentFlag, ComponentType[]> ChunkComponentSignatureCache = new();

    private static readonly Signature CellMicrobePlayerSignature = new(

        // Shared components (all microbes)
        typeof(WorldPosition), typeof(SpeciesMember), typeof(SoundEffectPlayer), typeof(CellProperties),
        typeof(OrganelleContainer), typeof(CompoundStorage), typeof(Engulfable), typeof(Engulfer), typeof(BioProcesses),
        typeof(ReproductionStatus), typeof(SpatialInstance), typeof(RenderPriorityOverride), typeof(EntityMaterial),
        typeof(ColourAnimation), typeof(MicrobeShaderParameters), typeof(CompoundAbsorber),
        typeof(UnneededCompoundVenter), typeof(Physics), typeof(MicrobePhysicsExtraData), typeof(DamageCooldown),
        typeof(MicrobeTemporaryEffects), typeof(CollisionManagement), typeof(PhysicsShapeHolder),
        typeof(MicrobeControl), typeof(ManualPhysicsControl), typeof(MicrobeStatus), typeof(Health),
        typeof(MicrobeEnvironmentalEffects), typeof(CommandSignaler), typeof(StrainAffected), typeof(CurrentAffected),
        typeof(Selectable), typeof(ReadableName), typeof(SpecializationFactor), typeof(MicrobeSex),

        // Player-specific components
        typeof(PlayerMarker), typeof(SoundListener), typeof(EntityLight),

        // Microbe species-specific components
        typeof(MicrobeSpeciesMember));

    private static readonly Signature CellMicrobeAISignature = new(

        // Shared components (all microbes)
        typeof(WorldPosition), typeof(SpeciesMember), typeof(SoundEffectPlayer), typeof(CellProperties),
        typeof(OrganelleContainer), typeof(CompoundStorage), typeof(Engulfable), typeof(Engulfer), typeof(BioProcesses),
        typeof(ReproductionStatus), typeof(SpatialInstance), typeof(RenderPriorityOverride), typeof(EntityMaterial),
        typeof(ColourAnimation), typeof(MicrobeShaderParameters), typeof(CompoundAbsorber),
        typeof(UnneededCompoundVenter), typeof(Physics), typeof(MicrobePhysicsExtraData), typeof(DamageCooldown),
        typeof(MicrobeTemporaryEffects), typeof(CollisionManagement), typeof(PhysicsShapeHolder),
        typeof(MicrobeControl), typeof(ManualPhysicsControl), typeof(MicrobeStatus), typeof(Health),
        typeof(MicrobeEnvironmentalEffects), typeof(CommandSignaler), typeof(StrainAffected), typeof(CurrentAffected),
        typeof(Selectable), typeof(ReadableName), typeof(SpecializationFactor), typeof(MicrobeSex),

        // AI-specific components
        typeof(MicrobeAI), typeof(SurvivalStatistics),

        // Microbe species-specific components
        typeof(MicrobeSpeciesMember));

    private static readonly Signature CellMulticellularPlayerSignature = new(

        // Shared components (all microbes)
        typeof(WorldPosition), typeof(SpeciesMember), typeof(SoundEffectPlayer), typeof(CellProperties),
        typeof(OrganelleContainer), typeof(CompoundStorage), typeof(Engulfable), typeof(Engulfer), typeof(BioProcesses),
        typeof(ReproductionStatus), typeof(SpatialInstance), typeof(RenderPriorityOverride), typeof(EntityMaterial),
        typeof(ColourAnimation), typeof(MicrobeShaderParameters), typeof(CompoundAbsorber),
        typeof(UnneededCompoundVenter), typeof(Physics), typeof(MicrobePhysicsExtraData), typeof(DamageCooldown),
        typeof(MicrobeTemporaryEffects), typeof(CollisionManagement), typeof(PhysicsShapeHolder),
        typeof(MicrobeControl), typeof(ManualPhysicsControl), typeof(MicrobeStatus), typeof(Health),
        typeof(MicrobeEnvironmentalEffects), typeof(CommandSignaler), typeof(StrainAffected), typeof(CurrentAffected),
        typeof(Selectable), typeof(ReadableName), typeof(SpecializationFactor), typeof(MicrobeSex),

        // Player-specific components
        typeof(PlayerMarker), typeof(SoundListener), typeof(EntityLight),

        // Multicellular-specific components
        typeof(MulticellularSpeciesMember), typeof(IntercellularMatrix));

    private static readonly Signature CellMulticellularAISignature = new(

        // Shared components (all microbes)
        typeof(WorldPosition), typeof(SpeciesMember), typeof(SoundEffectPlayer), typeof(CellProperties),
        typeof(OrganelleContainer), typeof(CompoundStorage), typeof(Engulfable), typeof(Engulfer), typeof(BioProcesses),
        typeof(ReproductionStatus), typeof(SpatialInstance), typeof(RenderPriorityOverride), typeof(EntityMaterial),
        typeof(ColourAnimation), typeof(MicrobeShaderParameters), typeof(CompoundAbsorber),
        typeof(UnneededCompoundVenter), typeof(Physics), typeof(MicrobePhysicsExtraData), typeof(DamageCooldown),
        typeof(MicrobeTemporaryEffects), typeof(CollisionManagement), typeof(PhysicsShapeHolder),
        typeof(MicrobeControl), typeof(ManualPhysicsControl), typeof(MicrobeStatus), typeof(Health),
        typeof(MicrobeEnvironmentalEffects), typeof(CommandSignaler), typeof(StrainAffected), typeof(CurrentAffected),
        typeof(Selectable), typeof(ReadableName), typeof(SpecializationFactor), typeof(MicrobeSex),

        // AI-specific components
        typeof(MicrobeAI), typeof(SurvivalStatistics),

        // Multicellular-specific components
        typeof(MulticellularSpeciesMember), typeof(IntercellularMatrix));

    private static readonly Signature TerrainSignature = new(typeof(WorldPosition), typeof(SpatialInstance),
        typeof(MicrobeTerrainChunk), typeof(PredefinedVisuals), typeof(Physics), typeof(PhysicsShapeHolder),
        typeof(CollisionShapeLoader), typeof(StaticBodyMarker));

    private static readonly Signature TerrainWithoutCollisionSignature = new(typeof(WorldPosition),
        typeof(SpatialInstance), typeof(MicrobeTerrainChunk), typeof(PredefinedVisuals), typeof(Physics),
        typeof(StaticBodyMarker));

    private static readonly Signature TerrainCollisionShapeSignature = new(typeof(WorldPosition),
        typeof(MicrobeTerrainChunk), typeof(Physics), typeof(PhysicsShapeHolder), typeof(StaticBodyMarker));

    [Flags]
    private enum ChunkComponentFlag : short
    {
        SiderophoreTarget = 1 << 0,
        HasAnimation = 1 << 1,
        HasCompounds = 1 << 2,
        HasRadiation = 1 << 3,
        Vents = 1 << 4,
        TimedLife = 1 << 5,
        SimpleShape = 1 << 6,
        Engulfable = 1 << 7,
        UsesDamageTouch = 1 << 8,
        HasMicrobeShaderParameters = 1 << 9,
    }

    /// <summary>
    ///   Call this when using the "WithoutFinalizing" variants of spawn methods that allow additional entity
    ///   customization. This is not mandatory to call when other operations are to be batched with the same recorder.
    ///   In which case the recorder should be just directly submitted to
    ///   <see cref="IWorldSimulation.FinishRecordingEntityCommands"/>.
    /// </summary>
    /// <param name="entityRecorder">The entityRecorder returned from the without finalize method</param>
    /// <param name="worldSimulation">The world simulation used to start the entity spawn</param>
    public static void FinalizeEntitySpawn(CommandBuffer entityRecorder, IWorldSimulation worldSimulation)
    {
        worldSimulation.FinishRecordingEntityCommands(entityRecorder);
    }

    public static void SpawnCellBurstEffect(IWorldSimulation worldSimulation, Vector3 location, float radius)
    {
        // Support spawning this at any time during an update cycle
        var recorder = worldSimulation.StartRecordingEntityCommands();

        SpawnCellBurstEffectWithoutFinalizing(recorder, worldSimulation, location, radius);
        worldSimulation.FinishRecordingEntityCommands(recorder);
    }

    public static void SpawnCellBurstEffectWithoutFinalizing(CommandBuffer entityRecorder,
        IWorldSimulation worldSimulation, Vector3 location, float radius)
    {
        // Support spawning this at any time during an update cycle
        var entity = worldSimulation.CreateEntityDeferred(entityRecorder, CellBurstSignature);

        entityRecorder.Set(entity, new WorldPosition(location));

        entityRecorder.Set<SpatialInstance>(entity);
        entityRecorder.Set(entity, new PredefinedVisuals
        {
            VisualIdentifier = VisualResourceIdentifier.CellBurstEffect,
        });

        // The cell burst effect component initialization by its system configures this
        entityRecorder.Set<TimedLife>(entity);
        entityRecorder.Set(entity, new CellBurstEffect(radius));
    }

    /// <summary>
    ///   Spawns an agent projectile
    /// </summary>
    /// <returns>The created projectile entity.</returns>
    public static Entity SpawnIronProjectile(IWorldSimulation worldSimulation,
        float amount, float lifetime, Vector3 location, Vector3 direction, float scale, Entity emitter)
    {
        var recorder = SpawnIronProjectileWithoutFinalizing(worldSimulation,
            amount, lifetime, location, direction, scale, emitter, out var entity);

        FinalizeEntitySpawn(recorder, worldSimulation);

        return entity;
    }

    public static CommandBuffer SpawnIronProjectileWithoutFinalizing(IWorldSimulation worldSimulation,
        float amount, float lifetime, Vector3 location, Vector3 direction, float scale,
        Entity emitter, out Entity entity)
    {
        var recorder = worldSimulation.StartRecordingEntityCommands();

        entity = SpawnIronProjectileWithoutFinalizing(worldSimulation, recorder, amount, lifetime,
            location, direction, scale, emitter);

        return recorder;
    }

    public static Entity SpawnIronProjectileWithoutFinalizing(IWorldSimulation worldSimulation,
        CommandBuffer commandRecorder, float amount, float lifetime,
        Vector3 location, Vector3 direction, float scale, Entity emitter)
    {
        // TODO: why is scale unused?
        var normalizedDirection = direction.Normalized();

        var entity = worldSimulation.CreateEntityDeferred(commandRecorder, IronProjectileSignature);

        SetProjectileComponents(ref entity, commandRecorder, location, direction, lifetime, normalizedDirection,
            emitter);

        commandRecorder.Set(entity, new PredefinedVisuals
        {
            VisualIdentifier = VisualResourceIdentifier.SiderophoreProjectile,
        });

        commandRecorder.Set(entity, new SiderophoreProjectile(emitter)
        {
            Amount = amount,
        });

        // TODO: readable name is missing from this projectile variant (also need to add to signature)

        return entity;
    }

    public static Entity SpawnAgentProjectile(IWorldSimulation worldSimulation, AgentProperties properties,
        float amount, float lifetime, Vector3 location, Vector3 direction, float scale, Entity emitter)
    {
        var recorder = SpawnAgentProjectileWithoutFinalizing(worldSimulation, properties,
            amount, lifetime, location, direction, scale, emitter, out var entity);

        FinalizeEntitySpawn(recorder, worldSimulation);

        return entity;
    }

    public static CommandBuffer SpawnAgentProjectileWithoutFinalizing(IWorldSimulation worldSimulation,
        AgentProperties properties, float amount, float lifetime, Vector3 location, Vector3 direction, float scale,
        Entity emitter, out Entity entity)
    {
        var recorder = worldSimulation.StartRecordingEntityCommands();

        entity = SpawnAgentProjectileWithoutFinalizing(worldSimulation, recorder, properties, amount, lifetime,
            location, direction, scale, emitter);

        return recorder;
    }

    public static Entity SpawnAgentProjectileWithoutFinalizing(IWorldSimulation worldSimulation,
        CommandBuffer commandRecorder, AgentProperties properties, float amount, float lifetime,
        Vector3 location, Vector3 direction, float scale, Entity emitter)
    {
        // TODO: why is scale unused?
        var normalizedDirection = direction.Normalized();

        var entity = worldSimulation.CreateEntityDeferred(commandRecorder, AgentProjectileSignature);

        SetProjectileComponents(ref entity, commandRecorder, location, direction, lifetime, normalizedDirection,
            emitter);

        commandRecorder.Set(entity, new PredefinedVisuals
        {
            VisualIdentifier = properties.GetVisualResource(),
        });

        commandRecorder.Set(entity, new ToxinDamageSource
        {
            ToxinAmount = amount,
            ToxinProperties = properties,
        });

        commandRecorder.Set(entity, new ReadableName(properties.Name));

        return entity;
    }

    /// <summary>
    ///   Spawn a floating chunk (cell parts floating around, rocks, hazards)
    /// </summary>
    public static void SpawnChunk(IWorldSimulation worldSimulation, ChunkConfiguration chunkType, Vector3 location,
        Random random, bool microbeDrop)
    {
        var recorder = SpawnChunkWithoutFinalizing(worldSimulation, chunkType, location, random, microbeDrop, out _);

        FinalizeEntitySpawn(recorder, worldSimulation);
    }

    public static CommandBuffer SpawnChunkWithoutFinalizing(IWorldSimulation worldSimulation,
        ChunkConfiguration chunkType, Vector3 location, Random random, bool microbeDrop, out Entity entity)
    {
        var recorder = worldSimulation.StartRecordingEntityCommands();

        entity = SpawnChunkWithoutFinalizing(worldSimulation, recorder, chunkType, location, random, microbeDrop,
            Vector3.Zero);
        return recorder;
    }

    public static Entity SpawnChunkWithoutFinalizing(IWorldSimulation worldSimulation,
        CommandBuffer commandRecorder, ChunkConfiguration chunkType, Vector3 location, Random random,
        bool microbeDrop, Vector3 initialVelocity)
    {
        // Resolve the final chunk settings as the chunk configuration is a group of potential things
        var selectedMesh = chunkType.Meshes.Random(random);

        // Chunk is spawned with random rotation (on the 2D plane if it's an Easter egg)
        var rotationAxis = chunkType.EasterEgg ? new Vector3(0, 1, 0) : new Vector3(0, 1, 1);

        // Determine which signature to use
        bool siderophoreTarget = chunkType.Name == "BIG_IRON_CHUNK";
        bool hasAnimation = !string.IsNullOrEmpty(selectedMesh.SceneAnimationPath) && !selectedMesh.PlayAnimation;
        bool hasCompounds = chunkType.Compounds?.Count > 0;
        bool hasRadiation = hasCompounds && chunkType.Compounds?.Any(x => x.Key == Compound.Radiation) == true;
        bool vents = hasCompounds && chunkType.VentAmount > 0;
        bool timedLife = chunkType.DespawnMode == ChunkConfiguration.ChunkDespawnMode.Timed;
        bool simpleShape = selectedMesh.ConvexShapePath == null;
        bool engulfable = chunkType.Size > 0;
        bool usesDamageTouch = chunkType.Damages > 0 || chunkType.DeleteOnTouch;

        // This needs to be skipped for particle type chunks (as they don't have materials)
        bool hasMicrobeShaderParameters =
            selectedMesh is { IsParticles: false, MissingDefaultShaderSupport: false };

        // Due to the very many combinations, we need to construct a bitflag-variable and then look it up with a
        // dictionary lookup
        ChunkComponentFlag flags = 0;
        if (siderophoreTarget)
            flags |= ChunkComponentFlag.SiderophoreTarget;
        if (hasAnimation)
            flags |= ChunkComponentFlag.HasAnimation;
        if (hasCompounds)
            flags |= ChunkComponentFlag.HasCompounds;
        if (hasRadiation)
            flags |= ChunkComponentFlag.HasRadiation;
        if (vents)
            flags |= ChunkComponentFlag.Vents;
        if (timedLife)
            flags |= ChunkComponentFlag.TimedLife;
        if (simpleShape)
            flags |= ChunkComponentFlag.SimpleShape;
        if (engulfable)
            flags |= ChunkComponentFlag.Engulfable;
        if (usesDamageTouch)
            flags |= ChunkComponentFlag.UsesDamageTouch;
        if (hasMicrobeShaderParameters)
            flags |= ChunkComponentFlag.HasMicrobeShaderParameters;

        var entity = worldSimulation.CreateEntityDeferred(commandRecorder, GetChunkSignature(flags));

        commandRecorder.Set(entity, new WorldPosition(location,
            new Quaternion(rotationAxis.Normalized(), 2 * MathF.PI * (float)random.NextDouble())));

        // TODO: redo chunk visuals with the loadable visual definitions
        // commandRecorder.Set(entity, new PredefinedVisuals
        // {
        //     VisualIdentifier = VisualResourceIdentifier.AgentProjectile,
        // });
        commandRecorder.Set(entity, new PathLoadedSceneVisuals
        {
            ScenePath = selectedMesh.ScenePath,
        });

        commandRecorder.Set(entity, new SpatialInstance
        {
            VisualScale = new Vector3(chunkType.ChunkScale, chunkType.ChunkScale, chunkType.ChunkScale),
            ApplyVisualScale = Math.Abs(chunkType.ChunkScale - 1) > MathUtils.EPSILON,
        });

        if (siderophoreTarget)
        {
            commandRecorder.Set<SiderophoreTarget>(entity);
        }

        // This needs to be skipped for particle type chunks (as they don't have materials)
        if (hasMicrobeShaderParameters)
        {
            commandRecorder.Set(entity, new EntityMaterial
            {
                AutoRetrieveFromSpatial = true,
                AutoRetrieveModelPath = selectedMesh.SceneModelPath,
            });

            commandRecorder.Set<MicrobeShaderParameters>(entity);
        }

        // Stop any animations from playing on this organelle when it is dropped as a chunk. Some chunk types do
        // want to keep playing an animation, so there's this extra if
        if (hasAnimation)
        {
            commandRecorder.Set(entity, new AnimationControl
            {
                AnimationPlayerPath = selectedMesh.SceneAnimationPath,
                StopPlaying = true,
            });
        }

        // Setup compounds to vent
        bool ventCompounds = false;
        if (hasCompounds)
        {
            float radioactiveAmount = -1;

            // Capacity is 0 to disallow adding any more compounds to the compound bag
            var compounds = new CompoundBag(0);

            foreach (var entry in chunkType.Compounds!)
            {
                if (float.IsNaN(entry.Value.Amount))
                {
                    GD.PrintErr($"Skipping adding NaN amount compound to chunk spawn! {entry.Key} is NaN");
                    continue;
                }

                // Directly write compounds to avoid the capacity limit
                compounds.Compounds.Add(entry.Key, entry.Value.Amount);

                if (entry.Key == Compound.Radiation)
                {
                    radioactiveAmount = entry.Value.Amount;
                }
            }

#if DEBUG
            if (compounds.Compounds.Count > 0)
            {
                var toCheck = compounds.Compounds.First();

                // ReSharper disable once CompareOfFloatsByEqualityOperator
                if (compounds.GetCompoundAmount(toCheck.Key) != toCheck.Value)
                {
                    throw new Exception(
                        $"Chunk compound adding failed ({compounds.GetCompoundAmount(toCheck.Key)} != " +
                        $"{toCheck.Value})");
                }
            }
#endif

            commandRecorder.Set(entity, new CompoundStorage
            {
                Compounds = compounds,
            });

            ventCompounds = true;

            if (radioactiveAmount > 0)
            {
                if (chunkType.VentAmount > 0)
                    GD.PrintErr("Radioactive compounds shouldn't be vented");

                // Setup as a radiation emitter
                commandRecorder.Set(entity, new RadiationSource
                {
                    // Scale from units shown on the compound graphs to one that makes sense in the radiation system
                    RadiationStrength = radioactiveAmount * Constants.RADIATION_STRENGTH_MULTIPLIER,
                    Radius = Constants.ROCK_RADIATION_RADIUS,
                });

                // Need to add a physics sensor so that the rock can detect nearby things to irradiate (other
                // parameters are handled by IrradiationSystem)
                commandRecorder.Set(entity, new PhysicsSensor
                {
                    MaxActiveContacts = Constants.MAX_SIMULTANEOUS_COLLISIONS_RADIATION_SENSOR,
                });

                // Prevent trying to vent radiation on despawn
                ventCompounds = false;
            }

            // If the chunk doesn't vent anything, it doesn't need the venting component
            if (vents)
            {
                commandRecorder.Set(entity, new CompoundVenter
                {
                    VentEachCompoundPerSecond = chunkType.VentAmount,
                    DestroyOnEmpty = chunkType.DespawnMode == ChunkConfiguration.ChunkDespawnMode.Dissolves,
                    UsesMicrobialDissolveEffect = hasMicrobeShaderParameters,
                });
            }
        }

        // Timed chunks (that don't dissolve naturally when running out of compounds and aren't permanent) are despawned
        // with a timer
        if (timedLife)
        {
            commandRecorder.Set(entity, new TimedLife
            {
                TimeToLiveRemaining = chunkType.LifetimeOverride > 0 ?
                    chunkType.LifetimeOverride :
                    Constants.DESPAWNING_CHUNK_LIFETIME,
            });
            commandRecorder.Set(entity, new FadeOutActions
            {
                FadeTime = Constants.EMITTER_DESPAWN_DELAY,
                DisableCollisions = true,
                RemoveVelocity = true,
                DisableParticles = selectedMesh.IsParticles,
                VentCompounds = ventCompounds,

                // Easter Egg chunk doesn't have microbe shader parameters even though it is not particles
                UsesMicrobialDissolveEffect = !selectedMesh.IsParticles && hasMicrobeShaderParameters,
            });
        }

        commandRecorder.Set(entity, new Physics
        {
            // Particles lock rotation to make sure they don't rotate on hit
            AxisLock = selectedMesh.IsParticles ? Physics.AxisLockType.YAxisWithRotation : Physics.AxisLockType.YAxis,
            LinearDamping = Constants.CHUNK_PHYSICS_DAMPING,
            Velocity = initialVelocity,
        });

        if (simpleShape)
        {
            commandRecorder.Set(entity, new SimpleShapeCreator(SimpleShapeType.Sphere, chunkType.Radius,
                chunkType.PhysicsDensity));
        }
        else
        {
            commandRecorder.Set(entity,
                new CollisionShapeLoader(selectedMesh.ConvexShapePath!, chunkType.PhysicsDensity));
        }

        commandRecorder.Set<PhysicsShapeHolder>(entity);

        // See the remark comment on EntityRadiusInfo
        commandRecorder.Set(entity, new EntityRadiusInfo(chunkType.Radius));

        commandRecorder.Set<CollisionManagement>(entity);

        if (chunkType.Damages > 0)
        {
            commandRecorder.Set(entity, new DamageOnTouch
            {
                DamageAmount = chunkType.Damages,
                DestroyOnTouch = chunkType.DeleteOnTouch,
                DamageType = string.IsNullOrEmpty(chunkType.DamageType) ? "chunk" : chunkType.DamageType,
                UsesMicrobialDissolveEffect = hasMicrobeShaderParameters,
            });
        }
        else if (chunkType.DeleteOnTouch)
        {
            // No damage but deletes on touch
            commandRecorder.Set(entity, new DamageOnTouch
            {
                DamageAmount = 0,
                DestroyOnTouch = chunkType.DeleteOnTouch,
                UsesMicrobialDissolveEffect = hasMicrobeShaderParameters,
            });
        }

        if (engulfable)
        {
            commandRecorder.Set(entity, new Engulfable(PhagocytosisPhase.None, Entity.Null)
            {
                BaseEngulfSize = chunkType.Size,
                RequisiteEnzymeToDigest = !string.IsNullOrEmpty(chunkType.DissolverEnzyme) ?
                    SimulationParameters.Instance.GetEnzyme(chunkType.DissolverEnzyme) :
                    null,
                DestroyIfPartiallyDigested = true,
            });
        }

        commandRecorder.Set<CurrentAffected>(entity);
        commandRecorder.Set<ManualPhysicsControl>(entity);

        // Despawn chunks when there are too many
        commandRecorder.Set(entity, new CountLimited
        {
            Group = microbeDrop ? LimitGroup.Chunk : LimitGroup.ChunkSpawned,
        });

        commandRecorder.Set(entity, new ReadableName(new LocalizedString(chunkType.Name)));

        return entity;
    }

    public static void SpawnMicrobe(IWorldSimulation worldSimulation, IMicrobeSpawnEnvironment spawnEnvironment,
        Species species, Vector3 location, bool aiControlled, GameteType sex,
        MulticellularSpawnState multicellularSpawnState = MulticellularSpawnState.Offspring)
    {
        SpawnMicrobe(worldSimulation, spawnEnvironment, species, location, aiControlled, (null, 0),
            sex, multicellularSpawnState);
    }

    public static void SpawnMicrobeVisualizationOnly(IWorldSimulation worldSimulation,
        IMicrobeSpawnEnvironment spawnEnvironment,
        Species species, Vector3 location,
        MulticellularSpawnState multicellularSpawnState = MulticellularSpawnState.Offspring)
    {
        // TODO: should we have a separate spawn method to just spawn the visual aspects of a microbe?b
        // The downside would be duplicated code, but it could skip the component types that don't impact the visuals
        var recorder = worldSimulation.StartRecordingEntityCommands();

        SpawnMicrobeWithoutFinalizing(worldSimulation, spawnEnvironment, species, location,
            true, (null, 0), recorder, out _, multicellularSpawnState, GameteType.All, false, null);

        FinalizeEntitySpawn(recorder, worldSimulation);
    }

    public static void SpawnMicrobe(IWorldSimulation worldSimulation, IMicrobeSpawnEnvironment spawnEnvironment,
        Species species, Vector3 location, bool aiControlled,
        (CellType? MulticellularCellType, int CellBodyPlanIndex) multicellularData, GameteType sex,
        MulticellularSpawnState multicellularSpawnState = MulticellularSpawnState.Offspring)
    {
        var (recorder, _) = SpawnMicrobeWithoutFinalizing(worldSimulation, spawnEnvironment, species, location,
            aiControlled, multicellularData, sex, out _, multicellularSpawnState);

        FinalizeEntitySpawn(recorder, worldSimulation);
    }

    public static (CommandBuffer Recorder, float Weight) SpawnMicrobeWithoutFinalizing(IWorldSimulation worldSimulation,
        IMicrobeSpawnEnvironment spawnEnvironment, Species species, Vector3 location, bool aiControlled,
        (CellType? MulticellularCellType, int CellBodyPlanIndex) multicellularData,
        GameteType sex, out Entity entity,
        MulticellularSpawnState multicellularSpawnState = MulticellularSpawnState.Offspring, Random? random = null)
    {
        var recorder = worldSimulation.StartRecordingEntityCommands();
        return (recorder, SpawnMicrobeWithoutFinalizing(worldSimulation, spawnEnvironment, species, location,
            aiControlled, multicellularData, recorder, out entity, multicellularSpawnState, sex, true, random));
    }

    public static float SpawnMicrobeWithoutFinalizing(IWorldSimulation worldSimulation,
        IMicrobeSpawnEnvironment spawnEnvironment, Species species,
        Vector3 location, bool aiControlled, (CellType? MulticellularCellType, int CellBodyPlanIndex) multicellularData,
        CommandBuffer recorder, out Entity entity, MulticellularSpawnState multicellularSpawnState, GameteType sex,
        bool giveInitialCompounds = true, Random? random = null)
    {
        return SpawnMicrobeWithoutFinalizing(worldSimulation, spawnEnvironment, species, location, aiControlled,
            multicellularData, recorder, out entity, out _, multicellularSpawnState, sex, giveInitialCompounds, random);
    }

    /// <summary>
    ///   Spawns a microbe and exposes its initialized compound bag for filling before the entity is finalized.
    /// </summary>
    public static float SpawnMicrobeWithoutFinalizing(IWorldSimulation worldSimulation,
        IMicrobeSpawnEnvironment spawnEnvironment, Species species,
        Vector3 location, bool aiControlled, (CellType? MulticellularCellType, int CellBodyPlanIndex) multicellularData,
        CommandBuffer recorder, out Entity entity, out CompoundBag compoundBag,
        MulticellularSpawnState multicellularSpawnState, GameteType sex,
        bool giveInitialCompounds = true, Random? random = null)
    {
        // If this method is modified, it must be ensured that CellPropertiesHelpers.ReApplyCellTypeProperties and
        // MicrobeVisualOnlySimulation microbe update methods are also up to date

        Signature targetSignature;
        if (species is MulticellularSpecies)
        {
            targetSignature = aiControlled ? CellMulticellularAISignature : CellMulticellularPlayerSignature;
        }
        else
        {
            // TODO: if more types are added they need checks here
            targetSignature = aiControlled ? CellMicrobeAISignature : CellMicrobePlayerSignature;
        }

        entity = worldSimulation.CreateEntityDeferred(recorder, targetSignature);

        // Position
        recorder.Set(entity, new WorldPosition(location, Quaternion.Identity));

        recorder.Set(entity, new SpeciesMember(species));

        // Player vs. AI-controlled microbe components
        if (aiControlled)
        {
            recorder.Set(entity, new MicrobeAI
            {
                FocusedPrey = Entity.Null,
                RespondingToMateCallFrom = Entity.Null,
            });

            // Darwinian evolution statistic tracking (these are the external effects that are passed to auto-evo)
            recorder.Set<SurvivalStatistics>(entity);

            recorder.Set(entity, new SoundEffectPlayer
            {
                AbsoluteMaxDistanceSquared = Constants.MICROBE_SOUND_MAX_DISTANCE_SQUARED,
                SoundVolumeMultiplier = Constants.NON_PLAYER_ENTITY_VOLUME_MULTIPLIER,
            });
        }
        else
        {
            // We assume that if the cell is not AI-controlled, it is the player's cell
            recorder.Set<PlayerMarker>(entity);

            // The player's "ears" are placed at the player microbe
            recorder.Set(entity, new SoundListener
            {
                UseTopDownRotation = true,
            });

            recorder.Set(entity, new SoundEffectPlayer
            {
                AbsoluteMaxDistanceSquared = Constants.MICROBE_SOUND_MAX_DISTANCE_SQUARED,

                // As this takes a bit of extra performance, this is just set for the player
                AutoDetectPlayer = true,
            });

            // Player entity can display real lights which are performance-intensive (so AI cannot)
            recorder.Set<EntityLight>(entity);
        }

        // Base species-based data initialization
        ICellDefinition usedCellDefinition;
        MembraneType membraneType;

        MulticellularSpecies? multicellularSpecies = species as MulticellularSpecies;

        var environmentalEffects = new MicrobeEnvironmentalEffects
        {
            HealthMultiplier = 1,
            OsmoregulationMultiplier = 1,
            ProcessSpeedModifier = 1,
        };

        var bioProcesses = new BioProcesses
        {
            ProcessStatistics = !aiControlled ? new ProcessStatistics() : null,
        };

        // Needed for later calculations
        float totalSpecializationBonus;
        MulticellularGrowth multicellularGrowth = default;
        bool setMulticellularGrowth = false;

        int colonyMembersToAdd = 0;
        int fullColonyMemberCount = -1;
        bool isGameteSpawn = multicellularData.CellBodyPlanIndex == -1 && aiControlled &&
            multicellularSpawnState == MulticellularSpawnState.Offspring && multicellularSpecies != null;

        if (multicellularSpecies != null)
        {
#if DEBUG
            if (sex == GameteType.All &&
                multicellularSpecies.ReproductionMethod is MulticellularReproductionMethod.SexualAnisogamy)
            {
                GD.PrintErr(
                    "Multicellular cell spawned that is gamete type all even though the species uses anisogamy. " +
                    "This can be caused by existing entities growing further cells.");
            }
#endif

            recorder.Set(entity, new MicrobeSex
            {
                Sex = sex,
            });

            fullColonyMemberCount = multicellularSpecies.ModifiableGameplayCells.Count - 1;

            var multicellularTolerances = spawnEnvironment.GetSpeciesTolerances(multicellularSpecies);

            CellType resolvedCellType;

            if (multicellularData.MulticellularCellType != null)
            {
                // Non-first cell in a multicellular colony
                if (multicellularData.CellBodyPlanIndex == 0)
                {
                    throw new ArgumentException(
                        "Multicellular cell type needs to be accompanied by the body plan index");
                }

                resolvedCellType = multicellularData.MulticellularCellType;

                // Use the placed cell's definition so cavity colours are included. Gametes have no body plan entry.
                // This is because by default the type is just the type of the cell, and not the body plan template,
                // which knows about the cavity state.
                try
                {
                    usedCellDefinition = isGameteSpawn ?
                        resolvedCellType :
                        multicellularSpecies.ModifiableGameplayCells[multicellularData.CellBodyPlanIndex];
                }
                catch (Exception e)
                {
                    GD.PrintErr("Could not read body plan for spawned cell, cavity status will be unknown: ", e);
                    usedCellDefinition = resolvedCellType;
                }

                var properties = new CellProperties(usedCellDefinition);
                membraneType = properties.MembraneType;
                recorder.Set(entity, properties);

                if (isGameteSpawn)
                {
                    // Special gamete spawn
                    totalSpecializationBonus = resolvedCellType.CellTypeSpecializationBonus;
                }
                else
                {
                    totalSpecializationBonus = multicellularSpecies.GetTotalSpecializationBonus(
                        multicellularData.CellBodyPlanIndex, resolvedCellType, spawnEnvironment.WorldSettings);
                }

                recorder.Set(entity, new SpecializationFactor
                {
                    TotalSpecializationBonus = totalSpecializationBonus,
                });

                environmentalEffects.ApplyEffects(multicellularTolerances, totalSpecializationBonus, ref bioProcesses);

                // TODO: should this also be given MulticellularGrowth to allow this to grow fully if the colony splits
            }
            else
            {
                if (multicellularSpawnState == MulticellularSpawnState.ChanceForFullColony)
                {
                    random ??= new XoShiRo256plus();

                    // Mass budding species should start with at least their bud already grown
                    if (multicellularSpecies.ReproductionMethod == MulticellularReproductionMethod.MassBudding)
                        colonyMembersToAdd = multicellularSpecies.MassBuddingCellCount - 1;

                    // Chance to spawn fully grown or partially grown
                    if (random.NextDouble() < Constants.CHANCE_MULTICELLULAR_SPAWNS_GROWN)
                    {
                        colonyMembersToAdd = fullColonyMemberCount;
                    }
                    else if (random.NextDouble() < Constants.CHANCE_MULTICELLULAR_SPAWNS_PARTLY_GROWN)
                    {
                        while (colonyMembersToAdd < fullColonyMemberCount)
                        {
                            ++colonyMembersToAdd;

                            if (random.NextDouble() > Constants.CHANCE_MULTICELLULAR_PARTLY_GROWN_CELL_CHANCE)
                                break;
                        }
                    }
                }
                else if (multicellularSpawnState == MulticellularSpawnState.FullColony)
                {
                    colonyMembersToAdd = fullColonyMemberCount;
                }

                if (multicellularData.CellBodyPlanIndex != 0)
                {
                    throw new ArgumentException("First Multicellular cell must have body plan index of 0");
                }

                multicellularGrowth = new MulticellularGrowth(multicellularSpecies);

                if (multicellularSpawnState == MulticellularSpawnState.Offspring)
                {
                    resolvedCellType = multicellularSpecies.FirstCellTypeToSpawn();

                    if (multicellularSpecies.ReproductionMethod != MulticellularReproductionMethod.MassBudding)
                    {
                        // Making sure that if the species' reproduction method changes later on, this cell won't
                        // randomly try growing bud cells
                        multicellularGrowth.MassBuddingState = MulticellularMassBuddingState.NotSpawned;

                        if (multicellularSpecies.ReproductionMethod == MulticellularReproductionMethod.Sporulation)
                            multicellularGrowth.IsASpore = true;
                    }
                }
                else
                {
                    resolvedCellType = multicellularSpecies.ColonyRootCellType();

                    // Partially or fully grown colonies already have their bud grown
                    multicellularGrowth.MassBuddingState = MulticellularMassBuddingState.Spawned;
                }

                // If grown as a full colony, or partial colony, we need to record the growth state here to not get
                // duplicate cells
                setMulticellularGrowth = true;

                usedCellDefinition = resolvedCellType;
                var properties = new CellProperties(usedCellDefinition);
                membraneType = properties.MembraneType;
                recorder.Set(entity, properties);

                if (multicellularGrowth.IsASpore)
                {
                    // Spores are exempt from the organism size penalty as they are just a single cell
                    totalSpecializationBonus = resolvedCellType.CellTypeSpecializationBonus *
                        multicellularSpecies.GetAdjacencySpecializationBonus(multicellularData.CellBodyPlanIndex);
                }
                else
                {
                    totalSpecializationBonus = multicellularSpecies.GetTotalSpecializationBonus(
                        multicellularData.CellBodyPlanIndex, resolvedCellType, spawnEnvironment.WorldSettings);
                }

                recorder.Set(entity, new SpecializationFactor
                {
                    TotalSpecializationBonus = totalSpecializationBonus,
                });

                environmentalEffects.ApplyEffects(multicellularTolerances, totalSpecializationBonus, ref bioProcesses);
            }

            if (!isGameteSpawn)
            {
#if DEBUG
                if (multicellularData.CellBodyPlanIndex >= multicellularSpecies.ModifiableGameplayCells.Count)
                    throw new InvalidOperationException("Bad body plan index was generated for a cell");
#endif

                recorder.Set(entity, new MulticellularSpeciesMember(multicellularSpecies, resolvedCellType,
                    multicellularData.CellBodyPlanIndex));

                recorder.Set<IntercellularMatrix>(entity);
            }
        }
        else if (species is MicrobeSpecies microbeSpecies)
        {
            recorder.Set(entity, new MicrobeSpeciesMember
            {
                Species = microbeSpecies,
            });

            // Single-cells don't have sex
            recorder.Set(entity, new MicrobeSex
            {
                Sex = GameteType.All,
            });

            usedCellDefinition = microbeSpecies;
            var properties = new CellProperties(microbeSpecies);
            membraneType = properties.MembraneType;
            recorder.Set(entity, properties);

            // No cells to be adjacent to, so total specialization = cell type specialization
            totalSpecializationBonus = usedCellDefinition.CellTypeSpecializationBonus;

            recorder.Set(entity, new SpecializationFactor
            {
                TotalSpecializationBonus = totalSpecializationBonus,
            });

            environmentalEffects.ApplyEffects(spawnEnvironment.GetSpeciesTolerances(microbeSpecies),
                totalSpecializationBonus, ref bioProcesses);

            if (multicellularData.MulticellularCellType != null)
                GD.PrintErr("Multicellular cell type may not be set when spawning a MicrobeSpecies instance");
        }
        else
        {
            throw new NotSupportedException("Unknown species type to spawn a microbe from");
        }

        int organelleCount;

        // Initialize organelles for the cell type
        {
            var container = default(OrganelleContainer);

            // There's probably no clean way to have this temporary memory be passed into here from outside, so we
            // just need to accept that spawning a microbe allocates a bit of temporary unnecessary memory
            var workData1 = new List<Hex>();
            var workData2 = new List<Hex>();

            container.CreateOrganelleLayout(usedCellDefinition, totalSpecializationBonus, workData1, workData2);
            container.RecalculateOrganelleBioProcesses(ref bioProcesses);

            organelleCount = container.Organelles!.Count;

            // Compound storage
            // 0 is used here as this is updated before adding the component anyway
            compoundBag = new CompoundBag(0);
            var storage = new CompoundStorage
            {
                Compounds = compoundBag,
            };

            // Run the storage update logic for the first time (to ensure consistency with later updates)
            // This has to be called as CreateOrganelleLayout doesn't do this automatically
            container.UpdateCompoundBagStorageFromOrganelles(ref storage, totalSpecializationBonus);

            var engulfable = new Engulfable(PhagocytosisPhase.None, Entity.Null)
            {
                RequisiteEnzymeToDigest = SimulationParameters.Instance.GetEnzyme(membraneType.DissolverEnzyme),
            };

            var engulfer = default(Engulfer);

            container.UpdateEngulfingSizeData(ref engulfer, ref engulfable, usedCellDefinition.IsBacteria);

            recorder.Set(entity, engulfable);
            recorder.Set(entity, engulfer);

            // Finish setting up related components
            recorder.Set(entity, container);

            if (giveInitialCompounds)
            {
#if DEBUG
                if (species.InitialCompounds.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"Cannot spawn species {species.FormattedIdentifier} without initial compounds");
                }
#endif

                storage.Compounds.AddInitialCompounds(species.InitialCompounds);

                // Extra initial compounds if close to night
                species.HandleNightSpawnCompounds(storage.Compounds, spawnEnvironment);
            }

            recorder.Set(entity, storage);
        }

        recorder.Set(entity, bioProcesses);

        recorder.Set(entity, new ReproductionStatus(species.BaseReproductionCost));

        // Visuals
        var scale = usedCellDefinition.IsBacteria ? Vector3.One * Constants.BACTERIA_CELL_SCALE : Vector3.One;

        recorder.Set(entity, new SpatialInstance
        {
            VisualScale = scale,

            // Microbes must always apply visual scale for them to work correctly
            ApplyVisualScale = true,
        });

        recorder.Set(entity, new RenderPriorityOverride(Constants.MICROBE_DEFAULT_RENDER_PRIORITY));

        recorder.Set<EntityMaterial>(entity);

        recorder.Set(entity, new ColourAnimation(Membrane.MembraneTintFromSpeciesColour(usedCellDefinition.Colour))
        {
            AnimateOnlyFirstMaterial = true,
        });

        recorder.Set<MicrobeShaderParameters>(entity);

        recorder.Set(entity, new CompoundAbsorber
        {
            // This gets set properly later once the membrane is ready by MicrobePhysicsCreationAndSizeSystem
            AbsorbRadius = Constants.MICROBE_MIN_ABSORB_RADIUS,

            // Microbes only want to grab stuff they want
            OnlyAbsorbUseful = true,

            AbsorptionRate = usedCellDefinition.MembraneType.ResourceAbsorptionFactor,

            // AI requires this, player doesn't (or at least I can't remember right now that it would -hhyyrylainen),
            // but it isn't too big a problem to also specify this for the player
            TotalAbsorbedCompounds = new Dictionary<Compound, float>(),
        });

        recorder.Set(entity, new UnneededCompoundVenter
        {
            VentThreshold = Constants.DEFAULT_MICROBE_VENT_THRESHOLD,
        });

        // Physics
        recorder.Set(entity, PhysicsHelpers.CreatePhysicsForMicrobe());

        recorder.Set<MicrobePhysicsExtraData>(entity);

        // Used in certain damage types to apply a cooldown
        recorder.Set<DamageCooldown>(entity);

        recorder.Set<MicrobeTemporaryEffects>(entity);

        recorder.Set(entity, new CollisionManagement
        {
            RecordActiveCollisions = Constants.MAX_SIMULTANEOUS_COLLISIONS_SMALL,
        });

        // The shape is created in the background (by MicrobePhysicsCreationAndSizeSystem) to reduce lag when
        // something spawns
        recorder.Set<PhysicsShapeHolder>(entity);

        // Movement
        recorder.Set(entity, new MicrobeControl(location));
        recorder.Set<ManualPhysicsControl>(entity);

        // Other cell features
        recorder.Set(entity, new MicrobeStatus
        {
            TimeUntilChemoreceptionUpdate = Constants.CHEMORECEPTOR_SEARCH_UPDATE_INTERVAL,
        });

        recorder.Set(entity, new Health(HealthHelpers.CalculateMicrobeHealth(usedCellDefinition.MembraneType,
            usedCellDefinition.MembraneRigidity, ref environmentalEffects)));

        recorder.Set(entity, environmentalEffects);

        recorder.Set(entity, new CommandSignaler
        {
            ReceivedCommandFromEntity = Entity.Null,
            SignalingChannel = species.ID,
        });

        recorder.Set<StrainAffected>(entity);

        recorder.Set(entity, new CurrentAffected(Constants.CURRENT_FORCE_CELL_MULTIPLIER));

        // Selecting is used to throw out specific colony members
        recorder.Set<Selectable>(entity);

        recorder.Set(entity, new ReadableName(new LocalizedString(species.FormattedName)));

        float spawnLimitWeight = OrganelleContainerHelpers.CalculateCellEntityWeight(organelleCount);

        if (multicellularSpecies != null)
        {
            if (colonyMembersToAdd == fullColonyMemberCount)
            {
                spawnLimitWeight += MicrobeColonyHelpers.SpawnAsFullyGrownMulticellularColony(entity,
                    multicellularSpecies, ref multicellularGrowth, spawnLimitWeight, recorder);
            }
            else if (colonyMembersToAdd > 0)
            {
                spawnLimitWeight += MicrobeColonyHelpers.SpawnAsPartialMulticellularColony(entity, spawnLimitWeight,
                    colonyMembersToAdd, ref multicellularGrowth, recorder);
            }
        }

        if (setMulticellularGrowth)
        {
            // This is not in the signature as this is a very specific case
            // TODO: determine if this has negative effects and the signature should be adjusted (to split on
            // this one more variable)
            recorder.Add(entity, multicellularGrowth);
        }

        return spawnLimitWeight;
    }

    public static void SpawnGamete(IWorldSimulation worldSimulation, IMicrobeSpawnEnvironment spawnEnvironment,
        ISpawnSystem spawnerToRegisterWith, MulticellularSpecies species, Vector3 location, Vector3 initialVelocity,
        GameteType gamete, bool aiGamete, Entity shootingEntity)
    {
        var (recorder, weight) = SpawnGameteWithoutFinalizing(worldSimulation, spawnEnvironment, species, location,
            initialVelocity, gamete, aiGamete, out var entity, shootingEntity);

        // Make it despawn like normal
        spawnerToRegisterWith.NotifyExternalEntitySpawned(entity, recorder,
            Constants.MICROBE_DESPAWN_RADIUS_SQUARED, weight);

        FinalizeEntitySpawn(recorder, worldSimulation);
    }

    public static (CommandBuffer Recorder, float Weight) SpawnGameteWithoutFinalizing(IWorldSimulation worldSimulation,
        IMicrobeSpawnEnvironment spawnEnvironment, MulticellularSpecies species, Vector3 location,
        Vector3 initialVelocity, GameteType gamete, bool aiGamete, out Entity entity, Entity shootingEntity)
    {
        CellType? gameteType;
        int cellBodyPlanIndex = -1;

        if (gamete == GameteType.B)
        {
            gameteType = species.ModifiableGameteTypeB;
        }
        else
        {
            gameteType = species.ModifiableGameteTypeA;
        }

        if (gameteType == null)
        {
            GD.PrintErr("Species is missing configured gamete type that should have been spawned."
                + " Defaulting to spawning the first cell in the body plan");

            cellBodyPlanIndex = 0;
        }

        // Project launch positions from cavity cells onto the gameplay plane for gamete movement and collisions
        location.Y = 0;

        // We use the gamete type and -1 as the index to spawn this cell in a bit special state
        var (recorder, weight) = SpawnMicrobeWithoutFinalizing(worldSimulation, spawnEnvironment, species, location,
            true, (gameteType, cellBodyPlanIndex), gamete, out entity, MulticellularSpawnState.Offspring);

        // Override some things to make the cell work like a gamete

        recorder.Add(entity, new GameteCell
        {
            ForSpecies = species,
            IsPlayer = !aiGamete,
            ThisGameteType = gamete,
            EmittedBy = shootingEntity,
        });

        recorder.Add(entity, new PhysicsSensor
        {
            ActiveArea = null,
            MaxActiveContacts = 8,
            DetectSleepingBodies = false,
        });

        var customizedPhysics = PhysicsHelpers.CreatePhysicsForMicrobe();
        customizedPhysics.Velocity = initialVelocity;

        recorder.Set(entity, customizedPhysics);
        recorder.Remove<MicrobeAI>(entity);
        recorder.Remove<SurvivalStatistics>(entity);
        recorder.Remove<MulticellularGrowth>(entity);
        recorder.Remove<MulticellularSpeciesMember>(entity);
        recorder.Remove<CompoundAbsorber>(entity);
        recorder.Remove<UnneededCompoundVenter>(entity);
        recorder.Remove<Engulfer>(entity);
        recorder.Remove<ReproductionStatus>(entity);
        recorder.Remove<CommandSignaler>(entity);

        // Keep looking initially in the shoot direction
        recorder.Set(entity, new MicrobeControl(location)
        {
            LookAtPoint = location + initialVelocity * 10,
            MovementDirection = Vector3.Forward,
        });

        // And spawn with the rotation already set so the cell doesn't turn on spawning.
        Quaternion rotation = Quaternion.Identity;
        if (initialVelocity != Vector3.Zero)
        {
            rotation = Basis.LookingAt(initialVelocity, Vector3.Up).GetRotationQuaternion();
        }
        else
        {
            GD.PrintErr("Initial velocity of a gamete should not be zero (as direction won't be set)");
        }

        recorder.Set(entity, new WorldPosition(location, rotation));

        // Disable collision with the shooting enemy
        recorder.Set(entity, new CollisionManagement
        {
            RecordActiveCollisions = Constants.MAX_SIMULTANEOUS_COLLISIONS_SMALL,
            IgnoredCollisionsWith = shootingEntity == Entity.Null ? null : [shootingEntity],
        });

        recorder.Set(entity, new ReadableName(new LocalizedString("GAMETE_CELL_ENTITY_NAME", species.FormattedName,
            new LocalizedString(gamete.GetAttribute<DescriptionAttribute>().Description))));

        return (recorder, weight);
    }

    /// <summary>
    ///   Calculates spaced out positions to spawn a bacteria swarm (to avoid them all overlapping)
    /// </summary>
    /// <returns>The swarm member positions, or null if no swarm should spawn.</returns>
    public static List<Vector3>? CalculateBacteriaSwarmPositions(Vector3 initialLocation, MicrobeSpecies species,
        Random random)
    {
        // +1 is used here as Next has a non-exclusive upper bound
        int maxSize = Constants.MAX_BACTERIAL_SWARM_SIZE + 1;

        if (species.BaseHexSize >= Constants.FURTHER_REDUCE_BACTERIAL_SWARM_AFTER_HEX_COUNT)
        {
            // This reduction by 2 gets the max swarm size spawn back to what it was in 0.6.3
            maxSize -= 2;
        }
        else if (species.BaseHexSize >= Constants.REDUCE_BACTERIAL_SWARM_AFTER_HEX_COUNT)
        {
            maxSize -= 1;
        }

        var clumpSize = random.Next(Constants.MIN_BACTERIAL_SWARM_SIZE, maxSize);

        if (clumpSize <= 0)
            return null;

        var result = new List<Vector3>(clumpSize);

        var currentPoint = new Vector3(random.Next(1, 8), 0, random.Next(1, 8));

        for (int i = 0; i < clumpSize; ++i)
        {
            result.Add(initialLocation + currentPoint);

            currentPoint += new Vector3(random.Next(-7, 8), 0, random.Next(-7, 8));
        }

        return result;
    }

    public static (CommandBuffer Recorder, float Weight) SpawnBacteriaSwarmMember(IWorldSimulation worldSimulation,
        IMicrobeSpawnEnvironment spawnEnvironment, Species species, GameteType sex,
        Vector3 location, out Entity entity)
    {
        return SpawnMicrobeWithoutFinalizing(worldSimulation, spawnEnvironment, species, location, true, (null, 0), sex,
            out entity, MulticellularSpawnState.Offspring);
    }

    public static void SpawnCloud(CompoundCloudSystem clouds, Vector3 location, Compound compound, float amount,
        Random random)
    {
        int resolution = Settings.Instance.CloudResolution;

        // Randomise the amount of compound in the cloud a bit
        amount *= random.Next(0.5f, 1);

        // This spreads out the cloud spawn a bit
        clouds.AddCloud(compound, amount, location + new Vector3(0 + resolution, 0, 0));
        clouds.AddCloud(compound, amount, location + new Vector3(0 - resolution, 0, 0));
        clouds.AddCloud(compound, amount, location + new Vector3(0, 0, 0 + resolution));
        clouds.AddCloud(compound, amount, location + new Vector3(0, 0, 0 - resolution));
        clouds.AddCloud(compound, amount, location + new Vector3(0, 0, 0));
    }

    public static void SpawnMicrobeTerrain(IWorldSimulation worldSimulation, Vector3 location, Quaternion baseRotation,
        TerrainConfiguration.TerrainChunkConfiguration chunkConfiguration, uint groupId, Random random)
    {
        var recorder = worldSimulation.StartRecordingEntityCommands();

        SpawnMicrobeTerrainWithoutFinalizing(recorder, worldSimulation, location, baseRotation, chunkConfiguration,
            groupId, random);
        worldSimulation.FinishRecordingEntityCommands(recorder);
    }

    public static void SpawnMicrobeTerrainWithoutFinalizing(CommandBuffer entityRecorder,
        IWorldSimulation worldSimulation, Vector3 location, Quaternion baseRotation,
        TerrainConfiguration.TerrainChunkConfiguration chunkConfiguration, uint groupId, Random random)
    {
        var entity = worldSimulation.CreateEntityDeferred(entityRecorder, TerrainSignature);
        var rotation = GetTerrainChunkRotation(baseRotation, chunkConfiguration, random);

        entityRecorder.Set(entity, new WorldPosition(location, rotation));

        entityRecorder.Set<SpatialInstance>(entity);
        entityRecorder.Set(entity, new PredefinedVisuals
        {
            VisualIdentifier = chunkConfiguration.Visuals,
        });

        entityRecorder.Set<Physics>(entity);
        entityRecorder.Set(entity, new PhysicsShapeHolder
        {
            BodyIsStatic = true,
        });
        entityRecorder.Set(entity, new CollisionShapeLoader
        {
            Density = 1000,
            SkipForceRecreateBodyIfCreated = true,
            CollisionResourcePath = chunkConfiguration.CollisionShapePath,
        });

        entityRecorder.Set(entity, new MicrobeTerrainChunk
        {
            TerrainGroupId = groupId,
        });

        entityRecorder.Set<StaticBodyMarker>(entity);
    }

    public static void SpawnMicrobeTerrainWithoutCollisionWithoutFinalizing(CommandBuffer entityRecorder,
        IWorldSimulation worldSimulation, Vector3 location, Quaternion baseRotation,
        TerrainConfiguration.TerrainChunkConfiguration chunkConfiguration, uint groupId, Random random)
    {
        var entity = worldSimulation.CreateEntityDeferred(entityRecorder, TerrainWithoutCollisionSignature);
        var rotation = GetTerrainChunkRotation(baseRotation, chunkConfiguration, random);

        entityRecorder.Set(entity, new WorldPosition(location, rotation));

        entityRecorder.Set<SpatialInstance>(entity);
        entityRecorder.Set(entity, new PredefinedVisuals
        {
            VisualIdentifier = chunkConfiguration.Visuals,
        });

        entityRecorder.Set<Physics>(entity);

        entityRecorder.Set(entity, new MicrobeTerrainChunk
        {
            TerrainGroupId = groupId,
        });

        entityRecorder.Set<StaticBodyMarker>(entity);
    }

    public static void SpawnTerrainCollisionWithoutFinalizing(CommandBuffer entityRecorder,
        IWorldSimulation worldSimulation, Vector3 location, uint groupId, Random random, PhysicsShape shape)
    {
        var entity = worldSimulation.CreateEntityDeferred(entityRecorder, TerrainCollisionShapeSignature);
        var rotation = Quaternion.Identity;

        entityRecorder.Set(entity, new WorldPosition(location, rotation));

        entityRecorder.Set<Physics>(entity);
        entityRecorder.Set(entity, new PhysicsShapeHolder
        {
            BodyIsStatic = true,
            Shape = shape,
        });

        entityRecorder.Set(entity, new MicrobeTerrainChunk
        {
            TerrainGroupId = groupId,
        });

        entityRecorder.Set<StaticBodyMarker>(entity);
    }

    // TODO: move further stage spawners to their own file
    public static MacroscopicCreature SpawnCreature(Species species, Vector3 location,
        Node worldRoot, PackedScene multicellularScene, bool aiControlled, ISpawnSystem spawnSystem,
        GameProperties currentGame)
    {
        var creature = multicellularScene.Instantiate<MacroscopicCreature>();

        // The second parameter is (isPlayer), and we assume that if the
        // cell is not AI-controlled, it is the player's cell
        creature.Init(spawnSystem, currentGame, !aiControlled);

        worldRoot.AddChild(creature);
        creature.Position = location;

        creature.AddToGroup(Constants.ENTITY_TAG_CREATURE);
        creature.AddToGroup(Constants.PROGRESS_ENTITY_GROUP);

        if (aiControlled)
        {
            // TODO: AI
        }

        creature.ApplySpecies(species);
        creature.ApplyMovementModeFromSpecies();

        creature.SetInitialCompounds();
        return creature;
    }

    public static PackedScene LoadMulticellularScene()
    {
        return GD.Load<PackedScene>("res://src/macroscopic_stage/MacroscopicCreature.tscn");
    }

    public static ResourceEntity SpawnResourceEntity(WorldResource resourceType, Transform3D location, Node worldNode,
        PackedScene entityScene, bool randomizeRotation = false, Random? random = null)
    {
        var resourceEntity = CreateHarvestedResourceEntity(resourceType, entityScene, false);

        if (randomizeRotation)
        {
            random ??= new XoShiRo128plus();

            // Randomize rotation by constructing a new Transform that has the basis rotated, note that this loses the
            // scale, but entities shouldn't anyway be allowed to have a root node scale
            location = new Transform3D(
                new Basis(location.Basis.GetRotationQuaternion() * RandomRotationForResourceEntity(random)),
                location.Origin);
        }

        worldNode.AddChild(resourceEntity);

        resourceEntity.Transform = location;

        return resourceEntity;
    }

    /// <summary>
    ///   Creates a resource entity to be placed in the world later. Used, for example, to create items to drop.
    /// </summary>
    /// <returns>The entity ready to be placed in the world</returns>
    public static ResourceEntity CreateHarvestedResourceEntity(WorldResource resourceType, PackedScene entityScene,
        bool randomizeRotation = true, Random? random = null)
    {
        var resourceEntity = entityScene.Instantiate<ResourceEntity>();

        // Apply settings
        resourceEntity.SetResource(resourceType);

        if (randomizeRotation)
        {
            random ??= new XoShiRo128plus();

            resourceEntity.Transform =
                new Transform3D(new Basis(RandomRotationForResourceEntity(random)), Vector3.Zero);
        }

        resourceEntity.AddToGroup(Constants.INTERACTABLE_GROUP);
        return resourceEntity;
    }

    public static PackedScene LoadResourceEntityScene()
    {
        return GD.Load<PackedScene>("res://src/awakening_stage/ResourceEntity.tscn");
    }

    public static IInteractableEntity CreateEquipmentEntity(EquipmentDefinition equipmentDefinition)
    {
        var entity = new Equipment(equipmentDefinition);

        entity.AddToGroup(Constants.INTERACTABLE_GROUP);
        return entity;
    }

    public static PlacedStructure SpawnStructure(StructureDefinition structureDefinition, Transform3D location,
        Node worldNode, PackedScene entityScene)
    {
        var structureEntity = entityScene.Instantiate<PlacedStructure>();

        worldNode.AddChild(structureEntity);
        structureEntity.Init(structureDefinition);

        structureEntity.AddToGroup(Constants.INTERACTABLE_GROUP);
        structureEntity.AddToGroup(Constants.STRUCTURE_ENTITY_GROUP);

        structureEntity.Transform = location;

        return structureEntity;
    }

    public static PackedScene LoadStructureScene()
    {
        return GD.Load<PackedScene>("res://src/awakening_stage/PlacedStructure.tscn");
    }

    public static SocietyCreature SpawnCitizen(Species species, Vector3 location, Node worldRoot,
        PackedScene citizenScene)
    {
        var creature = citizenScene.Instantiate<SocietyCreature>();

        creature.Init();

        worldRoot.AddChild(creature);
        creature.Position = location;

        creature.AddToGroup(Constants.CITIZEN_GROUP);

        creature.ApplySpecies(species);

        return creature;
    }

    public static PackedScene LoadCitizenScene()
    {
        return GD.Load<PackedScene>("res://src/society_stage/SocietyCreature.tscn");
    }

    public static PlacedCity SpawnCity(Transform3D location, Node worldRoot, PackedScene cityScene, bool playerCity,
        TechWeb availableTechnology)
    {
        var city = cityScene.Instantiate<PlacedCity>();

        city.Init(playerCity, availableTechnology);

        worldRoot.AddChild(city);
        city.Transform = location;

        city.AddToGroup(Constants.CITY_ENTITY_GROUP);
        city.AddToGroup(Constants.NAME_LABEL_GROUP);

        return city;
    }

    public static PackedScene LoadCityScene()
    {
        return GD.Load<PackedScene>("res://src/industrial_stage/PlacedCity.tscn");
    }

    public static PlacedPlanet SpawnPlanet(Transform3D location, Node worldRoot, PackedScene planetScene,
        bool playerPlanet,
        TechWeb availableTechnology)
    {
        var planet = planetScene.Instantiate<PlacedPlanet>();

        planet.Init(playerPlanet, availableTechnology);

        worldRoot.AddChild(planet);
        planet.Transform = location;

        planet.AddToGroup(Constants.PLANET_ENTITY_GROUP);
        planet.AddToGroup(Constants.NAME_LABEL_GROUP);

        return planet;
    }

    public static PackedScene LoadPlanetScene()
    {
        return GD.Load<PackedScene>("res://src/space_stage/PlacedPlanet.tscn");
    }

    public static SpaceFleet SpawnFleet(Transform3D location, Node worldRoot, PackedScene fleetScene,
        bool playerFleet, UnitType initialShip)
    {
        var fleet = fleetScene.Instantiate<SpaceFleet>();

        fleet.Init(initialShip, playerFleet);

        worldRoot.AddChild(fleet);
        fleet.Transform = location;

        fleet.AddToGroup(Constants.SPACE_FLEET_ENTITY_GROUP);
        fleet.AddToGroup(Constants.NAME_LABEL_GROUP);

        return fleet;
    }

    public static PlacedSpaceStructure SpawnSpaceStructure(SpaceStructureDefinition structureDefinition,
        Transform3D location, Node worldNode, PackedScene structureScene, bool playerOwned)
    {
        var structureEntity = structureScene.Instantiate<PlacedSpaceStructure>();

        worldNode.AddChild(structureEntity);
        structureEntity.Init(structureDefinition, playerOwned);

        structureEntity.AddToGroup(Constants.NAME_LABEL_GROUP);
        structureEntity.AddToGroup(Constants.SPACE_STRUCTURE_ENTITY_GROUP);

        structureEntity.Transform = location;

        return structureEntity;
    }

    public static PackedScene LoadSpaceStructureScene()
    {
        return GD.Load<PackedScene>("res://src/space_stage/PlacedSpaceStructure.tscn");
    }

    public static PackedScene LoadFleetScene()
    {
        return GD.Load<PackedScene>("res://src/space_stage/SpaceFleet.tscn");
    }

    private static Quaternion GetTerrainChunkRotation(Quaternion baseRotation,
        TerrainConfiguration.TerrainChunkConfiguration chunkConfiguration,
        Random random)
    {
        Quaternion rotation;
        if (chunkConfiguration.RandomRotation == TerrainConfiguration.RotationRandomization.Yaw)
        {
            rotation = baseRotation * new Quaternion(Vector3.Up, random.NextSingle() * MathF.Tau);
        }
        else if (chunkConfiguration.RandomRotation == TerrainConfiguration.RotationRandomization.Slight)
        {
            rotation = baseRotation * new Quaternion(Basis.FromEuler(new Vector3(random.NextSingle() * 0.2f,
                random.NextSingle() * MathF.Tau, random.NextSingle() * 0.2f)));
        }
        else if (chunkConfiguration.RandomRotation == TerrainConfiguration.RotationRandomization.Full)
        {
            rotation = baseRotation * new Quaternion(Basis.FromEuler(new Vector3(random.NextSingle() * MathF.Tau,
                random.NextSingle() * MathF.Tau, random.NextSingle() * MathF.Tau)));
        }
        else
        {
            rotation = baseRotation * chunkConfiguration.DefaultRotation;
        }

        return rotation;
    }

    private static Quaternion RandomRotationForResourceEntity(Random random)
    {
        return new Quaternion(
            new Vector3(random.NextSingle() + 0.01f, random.NextSingle(), random.NextSingle()).Normalized(),
            random.NextSingle() * MathF.PI + 0.01f);
    }

    private static void SetProjectileComponents(ref Entity entity, CommandBuffer commandBuffer, Vector3 location,
        Vector3 direction,
        float lifetime, Vector3 normalizedDirection, Entity emitter)
    {
        var spawnPosition = location + direction * 1.5f;

        if (emitter.IsAliveAndHas<MulticellularSpeciesMember>() &&
            emitter.Get<MulticellularSpeciesMember>().IsCavity())
        {
            // Cavities can fire from their centre without hitting themselves. Projectiles belong on the gameplay
            // plane rather than at the cavity cell's visual height.
            // This handling is here so that this accounts automatically for all projectile types.
            spawnPosition = emitter.Get<WorldPosition>().Position;
            spawnPosition.Y = 0;
        }

        commandBuffer.Set(entity, new WorldPosition(spawnPosition));
        commandBuffer.Set<SpatialInstance>(entity);

        commandBuffer.Set(entity, new TimedLife
        {
            TimeToLiveRemaining = lifetime,
        });
        commandBuffer.Set(entity, new FadeOutActions
        {
            FadeTime = Constants.EMITTER_DESPAWN_DELAY,
            DisableCollisions = true,
            RemoveVelocity = true,
            DisableParticles = true,
        });

        commandBuffer.Set(entity, new Physics
        {
            Velocity = normalizedDirection * Constants.AGENT_EMISSION_VELOCITY,
            AxisLock = Physics.AxisLockType.YAxisWithRotation,
        });

        // Need to specify a shape like this to make saving work
        commandBuffer.Set(entity, new SimpleShapeCreator(SimpleShapeType.Sphere,
            Constants.TOXIN_PROJECTILE_PHYSICS_SIZE,
            Constants.TOXIN_PROJECTILE_PHYSICS_DENSITY));

        commandBuffer.Set<PhysicsShapeHolder>(entity);
        commandBuffer.Set(entity, new CollisionManagement
        {
            IgnoredCollisionsWith = [emitter],

            // Callbacks are initialized by ToxinCollisionSystem
        });

        // Needed for fade actions
        commandBuffer.Set<ManualPhysicsControl>(entity);
    }

    private static ComponentType[] GetChunkSignature(ChunkComponentFlag flags)
    {
        lock (ChunkComponentSignatureCache)
        {
            if (ChunkComponentSignatureCache.TryGetValue(flags, out var signature))
                return signature;

            // Need to compute a new signature and store it
            // Start from a base. We use memory freely here as once everything is cached, no more memory is used.
            var temp = ChunkSignatureBase.ToList();

            // Add the components based on the flags
            if ((flags & ChunkComponentFlag.SiderophoreTarget) != 0)
                temp.Add(typeof(SiderophoreTarget));
            if ((flags & ChunkComponentFlag.HasAnimation) != 0)
                temp.Add(typeof(AnimationControl));
            if ((flags & ChunkComponentFlag.HasCompounds) != 0)
            {
                temp.Add(typeof(CompoundStorage));

                if ((flags & ChunkComponentFlag.HasRadiation) != 0)
                {
                    temp.Add(typeof(RadiationSource));
                    temp.Add(typeof(PhysicsSensor));
                }

                if ((flags & ChunkComponentFlag.Vents) != 0)
                    temp.Add(typeof(CompoundVenter));
            }

            if ((flags & ChunkComponentFlag.TimedLife) != 0)
            {
                temp.Add(typeof(TimedLife));
                temp.Add(typeof(FadeOutActions));
            }

            temp.Add((flags & ChunkComponentFlag.SimpleShape) != 0 ?
                typeof(SimpleShapeCreator) :
                typeof(CollisionShapeLoader));

            if ((flags & ChunkComponentFlag.Engulfable) != 0)
                temp.Add(typeof(Engulfable));

            if ((flags & ChunkComponentFlag.UsesDamageTouch) != 0)
                temp.Add(typeof(DamageOnTouch));

            if ((flags & ChunkComponentFlag.HasMicrobeShaderParameters) != 0)
            {
                temp.Add(typeof(EntityMaterial));
                temp.Add(typeof(MicrobeShaderParameters));
            }

            // Create the signature and cache it
            signature = temp.ToArray();
            ChunkComponentSignatureCache[flags] = signature;
            return signature;
        }
    }
}

/// <summary>
///   Spawns microbes of a specific species
/// </summary>
public class MicrobeSpawner(Species species, IMicrobeSpawnEnvironment spawnEnvironmentSource) : Spawner
{
    private readonly Random random = new();

    public override bool SpawnsEntities => true;

    public Species Species { get; } = species ?? throw new ArgumentException("species is null");

    public override string Name => ToString();

    /// <summary>
    ///   Gets the radius of the species to spawn. This overestimates things when the colony is spawned partially grown
    ///   in multicellular, but that is safer than underestimating and spawning stuff inside terrain.
    /// </summary>
    public override float TerrainCollisionRadius => spawnEnvironmentSource.GetSpeciesTerrainCollisionRadius(species);

    public override SpawnQueue Spawn(IWorldSimulation worldSimulation, Vector3 location, ISpawnSystem spawnSystem)
    {
        // This should no longer happen, but let's keep this print here to keep track of the situation
        if (Species.Obsolete)
            GD.PrintErr("Obsolete species microbe has spawned");

        var microbeSpecies = Species as MicrobeSpecies;
        var multicellularSpecies = Species as MulticellularSpecies;

        bool bacteria = false;

        GameteType sex;

        if (microbeSpecies != null)
        {
            bacteria = microbeSpecies.IsBacteria;
            sex = GameteType.All;
        }
        else if (multicellularSpecies != null)
        {
            sex = multicellularSpecies.PickSpawnGameteType(random);
        }
        else
        {
            GD.PrintErr("Unknown species type spawned: ", Species.GetType().FullName);
            sex = GameteType.All;
        }

        bool gameteSpawn = random.NextSingle() < Constants.GAMETE_SPAWN_CHANCE
            && multicellularSpecies?.ReproductionMethod is MulticellularReproductionMethod.SexualAnisogamy
                or MulticellularReproductionMethod.SexualIsogamy;

        SingleItemSpawnQueue.Factory spawnMethod = (out entity) =>
        {
            CommandBuffer recorder;
            float weight;

            if (gameteSpawn)
            {
                var initialVelocity = new Quaternion(Vector3.Up, random.Next(0.0f, MathF.PI * 2.0f)) * Vector3.Forward;

                (recorder, weight) = SpawnHelpers.SpawnGameteWithoutFinalizing(worldSimulation, spawnEnvironmentSource,
                    multicellularSpecies!, location, initialVelocity, sex, true, out entity, Entity.Null);
            }
            else
            {
                // The true here is that this is AI-controlled
                (recorder, weight) = SpawnHelpers.SpawnMicrobeWithoutFinalizing(worldSimulation, spawnEnvironmentSource,
                    Species, location, true, (null, 0), sex, out entity, MulticellularSpawnState.ChanceForFullColony);
            }

            ModLoader.ModInterface.TriggerOnMicrobeSpawned(entity, recorder);

            return (recorder, weight);
        };

        SingleItemSpawnQueue.ConfigureAfterSpawn? postSpawnConfiguartion = null;

        if (gameteSpawn)
        {
            postSpawnConfiguartion = (recorder, entity, playerPos) =>
            {
                recorder.Set(entity,
                    new WorldPosition(location, Basis.LookingAt(playerPos - location).GetRotationQuaternion()));
            };
        }

        var firstSpawn = new SingleItemSpawnQueue(spawnMethod, location, SpawnQueue.IsTooCloseToPlayer, this,
            postSpawnConfiguartion);

        if (!bacteria)
        {
            // Simple case of just spawning a single microbe
            return firstSpawn;
        }

        if (microbeSpecies == null)
            throw new Exception("Logic error in microbe species not being set");

        // More complex, first need to do normal spawn and then continue onto bacteria swarm ones, so we use a
        // combined queue specifically written for this use case

        var stateData = SpawnHelpers.CalculateBacteriaSwarmPositions(location, microbeSpecies, random);

        // No swarm wants to spawn
        if (stateData == null)
            return firstSpawn;

        var swarmQueue = new CallbackSpawnQueue<List<Vector3>>((positions, out entity) =>
        {
            var (recorder, weight) = SpawnHelpers.SpawnBacteriaSwarmMember(worldSimulation, spawnEnvironmentSource,
                Species, sex, positions[0], out entity);

            positions.RemoveAt(0);

            return (recorder, weight, positions.Count < 1);
        }, stateData, SpawnQueue.PruneSpawnListPositions, this);

        return new CombinedSpawnQueue(firstSpawn, swarmQueue);
    }

    public override string ToString()
    {
        return $"MicrobeSpawner for {Species.FormattedIdentifier}";
    }
}

/// <summary>
///   Spawns compound clouds of a certain type
/// </summary>
public class CompoundCloudSpawner : Spawner
{
    private readonly Compound compound;
    private readonly CompoundCloudSystem clouds;
    private readonly float amount;
    private readonly Random random = new();

    public CompoundCloudSpawner(Compound compound, CompoundCloudSystem clouds, float amount)
    {
        if (compound == Compound.Invalid)
            throw new ArgumentException("compound is invalid");

        this.compound = compound;
        this.clouds = clouds ?? throw new ArgumentException("clouds is null");
        this.amount = amount;
    }

    public override bool SpawnsEntities => false;

    public override string Name => ToString();

    public override SpawnQueue? Spawn(IWorldSimulation worldSimulation, Vector3 location, ISpawnSystem spawnSystem)
    {
        SpawnHelpers.SpawnCloud(clouds, location, compound, amount, random);

        // We don't spawn entities
        return null;
    }

    public override string ToString()
    {
        return $"CloudSpawner for {compound}";
    }
}

/// <summary>
///   Spawns chunks of a specific type
/// </summary>
public class ChunkSpawner(ChunkConfiguration chunkType) : Spawner
{
    private readonly Random random = new();

    public override bool SpawnsEntities => true;

    public override string Name => ToString();

    public override float TerrainCollisionRadius => chunkType.Radius;

    public override SpawnQueue Spawn(IWorldSimulation worldSimulation, Vector3 location, ISpawnSystem spawnSystem)
    {
        return new SingleItemSpawnQueue((out entity) =>
        {
            var recorder = SpawnHelpers.SpawnChunkWithoutFinalizing(worldSimulation,
                chunkType, location, random, false, out entity);

            ModLoader.ModInterface.TriggerOnChunkSpawned(entity, true, recorder);

            return (recorder, Constants.FLOATING_CHUNK_ENTITY_WEIGHT);
        }, location, SpawnQueue.IsTooCloseToPlayer, this);
    }

    public override string ToString()
    {
        return $"ChunkSpawner for {chunkType.Name}";
    }
}
