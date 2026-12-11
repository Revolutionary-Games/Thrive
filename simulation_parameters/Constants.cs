using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Godot;
using LauncherThriveShared;
using Newtonsoft.Json;

/// <summary>
///   Holds some constants that must be kept constant everywhere in the game. Many of these can be tweaked to adjust
///   game balance.
/// </summary>
public static class Constants
{
    /// <summary>
    ///   Used to prevent lag causing massive simulation instability spikes (due to resource consumption etc. scaling
    ///   but storage not scaling)
    /// </summary>
    public const float SIMULATION_MAX_DELTA_TIME = 0.2f;

    public const float SIMULATION_REQUIRED_FAST_MODE_SUCCESS_RATE = 0.45f;

    /// <summary>
    ///   Makes sure that at least this many task threads are left idle when creating membrane generation background
    ///   tasks.
    /// </summary>
    public const int MEMBRANE_TASKS_LEAVE_EMPTY_THREADS = 2;

    /// <summary>
    ///   Default length in seconds for an in-game day. If this is changed, the placeholder values in
    ///   NewGameSettings.tscn should also be changed.
    /// </summary>
    public const int DEFAULT_DAY_LENGTH = 180;

    /// <summary>
    ///   How long the player stays dead before respawning (this is after the animation of dying ends)
    /// </summary>
    public const float PLAYER_RESPAWN_TIME = 2.0f;

    /// <summary>
    ///   The player is guaranteed to die within this time when using the suicide button. This exists to prevent total
    ///   softlocks.
    /// </summary>
    public const float MAX_PLAYER_DYING_TIME = 10;

    /// <summary>
    ///   How long the initial compounds should last (in seconds)
    /// </summary>
    public const float INITIAL_COMPOUND_TIME = 40.0f;

    /// <summary>
    ///   Needed to get the cell positions when creating the actual colonies to line up where they should.
    ///   TODO: figure out a better approach to multicellular cell positioning than this to avoid gaps (or maybe a post
    ///   process step when membranes are ready to pull cells closer to close up any gaps?)
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Lowering this makes up/down direction cells closer to touching, but increases overlap on horizontally next
    ///     to each other.
    ///   </para>
    /// </remarks>
    public const float MULTICELLULAR_CELL_DISTANCE_MULTIPLIER = 1.55f;

    /// <summary>
    ///   Visual displacement of cavity cells below the gameplay plane.
    /// </summary>
    public const float CAVITY_CELL_Y_OFFSET = -5.0f;

    /// <summary>
    ///   How much cavity cell colours are darkened to make them appear in shadow.
    /// </summary>
    public const float CAVITY_CELL_COLOUR_DARKENING = 0.4f;

    /// <summary>
    ///   Minimum number of occupied neighbouring positions a cavity needs in the main body plan.
    /// </summary>
    public const int CAVITY_CELL_MINIMUM_NEIGHBOURS = 4;

    public const float MULTICELLULAR_INITIAL_COMPOUND_MULTIPLIER = 1.5f;

    public const int FULL_INITIAL_GLUCOSE_SMALL_SIZE_LIMIT = 3;

    /// <summary>
    ///   The maximum duration the player is shown being ingested before they are auto-respawned.
    /// </summary>
    public const float PLAYER_ENGULFED_DEATH_DELAY_MAX = 10.0f;

    // Variance in the player position when respawning
    public const float MIN_SPAWN_DISTANCE = -5000.0f;
    public const float MAX_SPAWN_DISTANCE = 5000.0f;

    /// <summary>
    ///   Size of "chunks" used for spawning entities
    /// </summary>
    public const float SPAWN_SECTOR_SIZE = 120.0f;

    public const float MIN_DISTANCE_FROM_PLAYER_FOR_SPAWN = SPAWN_SECTOR_SIZE - 10;

    /// <summary>
    ///   Used to reduce how commonly the player species spawns to make it more likely for the player to encounter
    ///   other species.
    /// </summary>
    public const float PLAYER_SPECIES_SPAWN_MULTIPLIER = 0.5f;

    /// <summary>
    ///   Uniform scale used to render and simulate prokaryotic cells relative to their unscaled true size.
    ///   Eukaryotes use the true scale for their size. So at present this makes bacteria half the size of eukaryotes.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is extracted as a constant to not be a magic value all over the code, however, changing this would be
    ///     a very major thing. So do not touch this! Changing this will break old saves, and some game logic still
    ///     seems to depend on the hardcoded value, so changing this cannot be done easily.
    ///   </para>
    /// </remarks>
    public const float BACTERIA_CELL_SCALE = 0.5f;

    /// <summary>
    ///   Smaller spawn penalty to make binding agents easier to use with better player species spawn rates.
    /// </summary>
    public const float PLAYER_SPECIES_SPAWN_MULTIPLIER_BINDING_AGENTS = 0.7f;

    /// <summary>
    ///   Cells farther than this are forced to move towards the player to get on screen to give better activity
    ///   from our limited entity count. Lower values let farther away cells to just chill without having to move.
    /// </summary>
    public const float ON_STAGE_THRESHOLD_AROUND_PLAYER = 0.71f;

    /// <summary>
    ///   Sets much randomness is added on each axis (X and Z) for a cell's target to move to the player position to
    ///   get "on stage"
    ///   Larger values add more randomness to cells moving towards the player.
    /// </summary>
    public const float ON_STAGE_DESTINATION_RANDOMNESS = 20;

    /// <summary>
    ///   Scale factor for density of compound cloud spawns
    /// </summary>
    public const int CLOUD_SPAWN_DENSITY_SCALE_FACTOR = 10000;

    /// <summary>
    ///   Scale factor for the amount of compound in each spawned cloud
    /// </summary>
    public const float CLOUD_SPAWN_AMOUNT_SCALE_FACTOR = 0.75f;

    /// <summary>
    ///   Threshold under which entities start to spawn around the player
    ///   The value is in the range 0-1 and is the fraction of the maximum
    ///   allowed entities.
    /// </summary>
    public const float ENTITY_SPAWNING_AROUND_PLAYER_THRESHOLD = 0.8f;

    /// <summary>
    ///   Scale factor for how dense microbes spawn (also affected by their populations).
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Due to an earlier problem, old species spawners were never cleared, so they accumulated a lot.
    ///     This multiplier has now been increased quite a bit to try to make the lower number of species spawners
    ///     result in the same level of microbe spawning.
    ///   </para>
    /// </remarks>
    public const float MICROBE_SPAWN_DENSITY_SCALE_FACTOR = 0.022f;

    /// <summary>
    ///   Along with <see cref="MICROBE_SPAWN_DENSITY_SCALE_FACTOR"/> affects spawn density of microbes.
    ///   The lower this multiplier is set, the more even species with different populations are spawned.
    /// </summary>
    public const float MICROBE_SPAWN_DENSITY_POPULATION_MULTIPLIER = 1 / 25.0f;

    /// <summary>
    ///   The (default) size of the hexagons, used in calculations. Don't change this.
    /// </summary>
    public const float DEFAULT_HEX_SIZE = 0.75f;

    /// <summary>
    ///   Don't change this, so much stuff will break
    /// </summary>
    public const int CLOUDS_IN_ONE = 4;

    public const int CLOUD_PLANE_SQUARES_PER_SIDE = 3;
    public const int CLOUD_PLANE_EDGE_WIDTH = 2;

    // NOTE: these 2 constants need to match what is set up in CompoundCloudPlane.tscn
    public const int CLOUD_SIZE = 300;
    public const int CLOUD_EXTENT = CLOUD_SIZE * 2;

    public const float CLOUD_DIFFUSION_RATE = 0.007f;

    // Should be the same as its counterpart in shaders/CompoundCloudPlane.shader
    public const float CLOUD_MAX_INTENSITY_SHOWN = 1000;

    public const float CLOUD_CHEAT_DENSITY = 16000.0f;

    public const float TERRAIN_GRID_SIZE = 200;
    public const float TERRAIN_GRID_SIZE_INV = 1 / TERRAIN_GRID_SIZE;
    public const float TERRAIN_EDGE_PROTECTION_SIZE = 1;

    /// <summary>
    ///   Adds randomness to microbe terrain height so that there's no z-fighting if terrain ends up overlapping
    /// </summary>
    public const float TERRAIN_HEIGHT_RANDOMNESS = 0.001f;

    /// <summary>
    ///   In how big the radius (in terms of grid cells) around the player terrain is spawned in.
    ///   If too low, then pop in is visible and the spawn system can spawn stuff in that then gets covered
    ///   by the terrain.
    /// </summary>
    public const int TERRAIN_SPAWN_AREA_NUMBER = 4;

    public const int MEMBRANE_RESOLUTION = 10;
    public const int MEMBRANE_VERTICAL_RESOLUTION = 7;
    public const float MEMBRANE_HEIGHT_MULTIPLIER = 1.0f;

    public const float MEMBRANE_SMOOTHING_POWER = 3.0f;
    public const float MEMBRANE_SIDE_ROUNDING = 20.0f;

    public const float MEMBRANE_ROOM_FOR_ORGANELLES = 1.9f;
    public const float MEMBRANE_NUMBER_OF_WAVES = 9.0f;
    public const float MEMBRANE_WAVE_HEIGHT_DEPENDENCE_ON_SIZE = 0.3f;
    public const float MEMBRANE_WAVE_HEIGHT_MULTIPLIER = 0.025f;
    public const float MEMBRANE_WAVE_HEIGHT_MULTIPLIER_CELL_WALL = 0.015f;
    public const float MEMBRANE_ENGULF_ANIMATION_DISTANCE = 1.25f;

    public const float MEMBRANE_MAX_STRETCHED_DISTANCE_SQUARED = 50.0f * 50.0f;
    public const float MEMBRANE_POINT_DISTANCE_TOLERANCE = 0.01f;

    public const float MEMBRANE_POINT_DISTANCE_TOLERANCE_SQUARED =
        MEMBRANE_POINT_DISTANCE_TOLERANCE * MEMBRANE_POINT_DISTANCE_TOLERANCE;

    /// <summary>
    ///   BASE MOVEMENT ATP cost. Cancels out a little bit more then one cytoplasm's glycolysis
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     this is applied *per* hex
    ///   </para>
    /// </remarks>
    public const float BASE_MOVEMENT_ATP_COST = 1.0f;

    public const float BASE_MOVEMENT_FORCE = 900.0f;

    public const float MAX_STRAIN_PER_ENTITY = 400.0f;
    public const float MIN_STRAIN_SPRINT_REGAIN = 200.0f;

    public const float PASSIVE_STRAIN_DECREASE_PER_SECOND = 30.0f;

    public const float PASSIVE_STRAIN_DECREASE_PRE_COOLDOWN_MULTIPLIER = 0.3f;

    /// <summary>
    ///   This is multiplied by the strain fraction to get the ATP usage multiplier
    /// </summary>
    public const float STRAIN_TO_ATP_USAGE_COEFFICIENT = 1.5f;

    /// <summary>
    ///   How much strain does not affect ATP usage at first
    /// </summary>
    public const float CANCELED_STRAIN = 10.0f;

    public const float STRAIN_DECREASE_COOLDOWN_SECONDS = 0.5f;

    public const float SPRINTING_STRAIN_INCREASE_PER_SECOND = 72.0f;

    public const float SPRINTING_STRAIN_INCREASE_PER_HEX = 0.15f;

    public const float SPRINTING_FORCE_MULTIPLIER = 1.8f;

    public const float FLAGELLA_ENERGY_COST = 6.0f;

    public const float FLAGELLA_BASE_FORCE = 20.0f;

    public const int FLAGELLA_FORCE_DISPLAY_DIVISOR = 100;

    public const float FLAGELLA_MAX_UPGRADE_LENGHT = 3;
    public const float FLAGELLA_MIN_UPGRADE_LENGHT = -1;

    public const float FLAGELLA_MAX_UPGRADE_FORCE = 15.0f;

    public const float FLAGELLA_MAX_UPGRADE_ATP_USAGE = 4.0f;

    public const float FLAGELLA_MAX_UPGRADE_VISUAL_LENGTH = 0.40f;
    public const float FLAGELLA_MIN_UPGRADE_VISUAL_LENGTH = 0.80f;

    /// <summary>
    ///   ATP cost per actomyosin organelle while a colony is moving.
    /// </summary>
    public const float ACTOMYOSIN_ENERGY_COST = 12.0f;

    /// <summary>
    ///   ATP cost per axon organelle while a colony is moving.
    /// </summary>
    public const float AXON_ENERGY_COST = 12.0f;

    /// <summary>
    ///   As eukaryotes are immediately 50% larger, they get a movement force increase to offset that
    /// </summary>
    public const float EUKARYOTIC_MOVEMENT_FORCE_MULTIPLIER = 2.5f;

    /// <summary>
    ///   Amount of extra base movement given per hex. Only applies between
    ///   <see cref="BASE_MOVEMENT_EXTRA_HEX_START"/> and <see cref="BASE_MOVEMENT_EXTRA_HEX_END"/>
    /// </summary>
    public const float BASE_MOVEMENT_PER_HEX = 130;

    public const int BASE_MOVEMENT_EXTRA_HEX_START = 2;
    public const int BASE_MOVEMENT_EXTRA_HEX_END = 40;

    /// <summary>
    ///   This is used to slightly debuff colony movement
    /// </summary>
    public const float CELL_COLONY_MOVEMENT_FORCE_MULTIPLIER = 0.98f;

    /// <summary>
    ///   The higher this value is, the more the colony rotation will be *buffed* by distance on cells. So farther
    ///   away cells are simulated to have leverage in turning
    /// </summary>
    public const float COLONY_ROTATION_CELL_LEVERAGE_FROM_DISTANCE = 0.005f;

    /// <summary>
    ///   How much the default <see cref="BASE_CELL_DENSITY"/> has volume in a cell. This determines how much
    ///   additional organelles impact the cell. A normal organelle has a weight of 1, so if this value is 4, then the
    ///   base density has as much impact on the average density as 4 organelles.
    /// </summary>
    public const float BASE_CELL_DENSITY_VOLUME = 4;

    public const float BASE_CELL_DENSITY = 1000;

    public const float CONTEXTUAL_ONLY_MUSIC_CHANCE = 0.33f;

    // Note that the rotation speed is reversed, i.e. lower values mean faster
    public const float CELL_MAX_ROTATION = 8.0f;
    public const float CELL_MIN_ROTATION = 0.10f;

    public const float CELL_ROTATION_INFLECTION_INERTIA = 250000000.0f;
    public const float CELL_ROTATION_RADIUS_FACTOR = 150.0f;
    public const float CILIA_ROTATION_FACTOR = 120000000.0f;
    public const float CILIA_RADIUS_FACTOR_MULTIPLIER = 8000000.0f;
    public const float CELL_TURN_INFLECTION_RADIANS = 0.4f;

    public const float CILIA_ROTATION_FORCE_DISPLAY = CILIA_ROTATION_FACTOR / 1000000;

    // TODO: remove if these stay unused
    // // These speed values are also reversed like the above
    // public const float CELL_COLONY_MAX_ROTATION_MULTIPLIER = 2.5f;
    // public const float CELL_COLONY_MIN_ROTATION_MULTIPLIER = 0.05f;
    // public const float CELL_COLONY_MAX_ROTATION_HELP = 0.5f;
    // public const float CELL_COLONY_MEMBER_ROTATION_FACTOR_MULTIPLIER = 0.2f;

    public const float CILIA_ENERGY_COST = 2.0f;
    public const float CILIA_ROTATION_NEEDED_FOR_ATP_COST = 0.03f;
    public const float CILIA_ROTATION_ENERGY_BASE_MULTIPLIER = 4.0f;

    public const float CILIA_DEFAULT_ANIMATION_SPEED = 0.3f;
    public const float CILIA_MIN_ANIMATION_SPEED = 0.15f;
    public const float CILIA_MAX_ANIMATION_SPEED = 1.2f;
    public const float CILIA_ROTATION_ANIMATION_SPEED_MULTIPLIER = 7.0f;

    /// <summary>
    ///   Limits how often the cilia sample the rotation speed it should be at. Also, rate limits how often the cilia
    ///   pull physics is applied.
    /// </summary>
    public const float CILIA_ROTATION_SAMPLE_INTERVAL = 0.1f;

    public const float CILIA_PULLING_FORCE = 200000.0f;
    public const float CILIA_PULLING_FORCE_FIELD_RADIUS = 16.0f;

    /// <summary>
    ///   How much each cilia increase <see cref="CILIA_PULLING_FORCE_FIELD_RADIUS"/>. This is now done like this to
    ///   avoid having to create a ton of physics sensors.
    /// </summary>
    public const float CILIA_PULL_RADIUS_PER_CILIA = 0.70f;

    /// <summary>
    ///   1 means that each cilia counts as 1 in the pulling force.
    ///   Smaller values mean diminishing returns.
    /// </summary>
    public const float CILIA_FORCE_EXPONENT_PER_CILIA = 0.9f;

    public const float CILIA_PULLING_FORCE_FALLOFF_FACTOR = 0.05f;
    public const float CILIA_CURRENT_GENERATION_ANIMATION_SPEED = 5.0f;

    public const float ACTOMYOSIN_DEFAULT_ANIMATION_SPEED = 0.1f;
    public const float ACTOMYOSIN_SPEED_SAMPLE_INTERVAL = 0.1f;
    public const float ACTOMYOSIN_ROTATION_ANIMATION_SPEED_MULTIPLIER = 10.0f;
    public const float ACTOMYOSIN_MIN_ANIMATION_SPEED = 0.5f;
    public const float ACTOMYOSIN_MAX_ANIMATION_SPEED = 5;
    public const float EFFECTIVE_ACTOMYOSIN_MULTIPLIER = 0.05f;
    public const float ACTOMYOSIN_ROTATION_BUFF_PER = 0.25f;
    public const float ACTOMYOSIN_MOVEMENT_BUFF_PER = 0.18f;

    public const float AXON_MOVEMENT_BUFF_PER = 0.15f;
    public const float AXON_ROTATION_BUFF_PER = 0.15f;

    /// <summary>
    ///   Diminishing returns on having multiple axons in a colony. Higher numbers cause harsher scaling.
    /// </summary>
    public const float AXON_DIMINISHING_RETURNS_SCALE = 0.8f;

    // TODO: harsher wording in the tooltip

    public const int MICROBE_SPAWN_RADIUS = 350;

    public const int MICROBE_DESPAWN_RADIUS_SQUARED = (MICROBE_SPAWN_RADIUS + DESPAWN_RADIUS_OFFSET) *
        (MICROBE_SPAWN_RADIUS + DESPAWN_RADIUS_OFFSET);

    public const int CLOUD_SPAWN_RADIUS = 350;

    /// <summary>
    ///   This controls how many entities over the entity limit we allow things to reproduce. This is so that even when
    ///   the spawn system has spawned things until the limit is full, the spawned things can still reproduce.
    /// </summary>
    public const float REPRODUCTION_ALLOW_EXCEED_ENTITY_LIMIT_MULTIPLIER = 1.15f;

    /// <summary>
    ///   If the entity limit is over this once the player has reproduced, force despawning will happen
    /// </summary>
    public const float REPRODUCTION_PLAYER_ALLOWED_ENTITY_LIMIT_EXCEED = 1.25f;

    /// <summary>
    ///   Once reproduced player copies take this much or more of the overall entity limit, they are preferred to
    ///   despawn first.
    /// </summary>
    public const float PREFER_DESPAWN_PLAYER_REPRODUCED_COPY_AFTER = 0.30f;

    /// <summary>
    ///   Multiplier for how much individual cells in a colony contribute to the entity limit. Actually colonies seem
    ///   quite a bit heavier than normal microbes, as such this is set pretty high.
    /// </summary>
    public const float MICROBE_COLONY_MEMBER_ENTITY_WEIGHT_MULTIPLIER = 0.95f;

    /// <summary>
    ///   Extra radius added to the spawn radius of things to allow them to move in the "wrong" direction a bit
    ///   without causing them to despawn instantly. Things despawn outside the despawn radius.
    /// </summary>
    public const int DESPAWN_RADIUS_OFFSET = 50;

    public const float MIN_SPAWN_RADIUS_RATIO = 0.95f;

    /// <summary>
    ///   The maximum force that can be applied by currents in the fluid system
    /// </summary>
    public const float MAX_FORCE_APPLIED_BY_CURRENTS = 2000;

    /// <summary>
    ///   The multiplier to the force that currents apply to cells.
    /// </summary>
    public const float CURRENT_FORCE_CELL_MULTIPLIER = 15;

    public const float CURRENT_COMPOUND_CLOUD_ADVECT_THRESHOLD = 0.15f;

    public const int TRANSLATION_VERY_INCOMPLETE_THRESHOLD = 30;
    public const int TRANSLATION_INCOMPLETE_THRESHOLD = 70;

    public const float LIGHT_LEVEL_UPDATE_INTERVAL = 0.1f;

    /// <summary>
    ///   When night is closer than this number of seconds and a cell spawns, it gets extra resources to survive.
    /// </summary>
    public const float INITIAL_RESOURCE_BUFF_WHEN_NIGHT_CLOSER_THAN = 30.0f;

    /// <summary>
    ///   How many seconds of filling up during the day that a cell can be given when it is spawned close to or during
    ///   the night
    /// </summary>
    public const float NIGHT_RESOURCE_BUFF_MAX_FILL_SECONDS = 45.0f;

    /// <summary>
    ///   How often the microbe AI processes each microbe
    /// </summary>
    public const float MICROBE_AI_THINK_INTERVAL = 0.3f;

    /// <summary>
    ///   This is how often entities emitted signals from other entities are updated.
    ///   This is set relatively high to reduce the performance impact.
    ///   This is used, for example, for AI microbes to detect signalling agents.
    /// </summary>
    public const float ENTITY_SIGNAL_UPDATE_INTERVAL = 0.15f;

    public const float ENTITY_LIGHT_REALISTIC_ATTENUATION = 2;

    /// <summary>
    ///   Max lights a single entity should have. Note that compatibility renderer supports only 8 lights per mesh, so
    ///   we might need to increase that limit.
    /// </summary>
    public const int ENTITY_REASONABLE_MAX_LIGHTS = 6;

    public const float ENTITY_BIOLUMINESCENCE_LIGHT_RANGE = 20;

    public const int INITIAL_SPECIES_POPULATION = 100;

    public const int INITIAL_FREEBUILD_POPULATION_VARIANCE_MIN = 0;
    public const int INITIAL_FREEBUILD_POPULATION_VARIANCE_MAX = 400;

    public const string MICROBE_MOVEMENT_SOUND = "res://assets/sounds/soundeffects/microbe-movement-ambience.ogg";
    public const string MICROBE_TURN_SOUND = "res://assets/sounds/soundeffects/microbe-movement-3.ogg";
    public const string MICROBE_ENGULFING_MODE_SOUND = "res://assets/sounds/soundeffects/engulfment.ogg";
    public const string MICROBE_BINDING_MODE_SOUND = "res://assets/sounds/soundeffects/binding.ogg";

    public const float MICROBE_MOVEMENT_SOUND_EMIT_COOLDOWN = 1.3f;
    public const float MICROBE_MOVEMENT_SOUND_MAX_BASE_VOLUME = 0.4f;

    public const float MICROBE_MOVEMENT_SOUND_SPEED_SCALER = 30.0f;
    public const float MICROBE_MOVEMENT_SOUND_MAX_VOLUME_SCALER = 4.0f;

    // TODO: should this volume be actually 0?
    public const float MICROBE_MOVEMENT_SOUND_START_VOLUME = 0.01f;

    // Turn rates are measured in radians per second
    public const float MICROBE_TURN_SOUND_MIN_RATE = 0.35f;
    public const float MICROBE_TURN_SOUND_FULL_VOLUME_RATE = 9.0f;
    public const float MICROBE_TURN_SOUND_MAX_VOLUME = 0.12f;

    /// <summary>
    ///   Max number of concurrent audio players that may be used per entity.
    /// </summary>
    public const int MAX_CONCURRENT_SOUNDS_PER_ENTITY = 10;

    public const float MICROBE_SOUND_MAX_DISTANCE = 300;
    public const float MICROBE_SOUND_MAX_DISTANCE_SQUARED = MICROBE_SOUND_MAX_DISTANCE * MICROBE_SOUND_MAX_DISTANCE;

    /// <summary>
    ///   Makes sounds played by the non-player cell a bit quieter. This is added because death sounds from other
    ///   entities can get overwhelming otherwise
    /// </summary>
    public const float NON_PLAYER_ENTITY_VOLUME_MULTIPLIER = 0.7f;

    public const int MAX_CONCURRENT_SOUNDS = 100;

    /// <summary>
    ///   Max number of concurrent audio players that may be spawned for UI sounds.
    /// </summary>
    public const int MAX_CONCURRENT_UI_AUDIO_PLAYERS = 10;

    public const float CONTACT_PENETRATION_TO_BUMP_SOUND = 0.1f;

    public const float INTERVAL_BETWEEN_SOUND_CACHE_CLEAR = 0.321f;

    /// <summary>
    ///   How long to keep a played sound in memory in case it will be shortly played again
    /// </summary>
    public const float DEFAULT_SOUND_CACHE_TIME = 30;

    public const float MEMORY_BEFORE_DISK_CACHE_TIME = 120;
    public const float MEMORY_ONLY_CACHE_TIME = 300;
    public const int MEMORY_PHOTO_CACHE_MAX_ITEMS = 250;

    public const float MEMORY_PHOTO_CACHE_CLEAN_INTERVAL = 37;
    public const float DISK_CACHE_CHECK_INTERVAL = 47;
    public const float DISK_CACHE_IDLE_SAVE_INTERVAL = 53;
    public const int DISK_CACHE_IDLE_SAVE_ITEMS = 3;

    public const int DISK_CACHE_SAVES_PER_RUN = 5;
    public const float DISK_CACHE_SAVE_RESUME_CHECK_INTERVAL = 1.17f;

    public const float DISK_CACHE_DEFAULT_KEEP = 30 * 24 * 60 * 60;
    public const long DISK_CACHE_DEFAULT_MAX_SIZE = MEBIBYTE * 1024;
    public const int DISK_CACHE_MAX_DELETES_TO_QUEUE_AT_ONCE = 500;

    // Base randomness for visual hashes to make different types not conflict
    public const ulong VISUAL_HASH_CELL = 2106240777368515371UL;
    public const ulong VISUAL_HASH_HEX_LAYOUT = 6086113318220891786UL;
    public const ulong VISUAL_HASH_PATH = 16930532057563531237UL;

    /// <summary>
    ///   Controls with how much speed agents are fired
    /// </summary>
    public const float AGENT_EMISSION_VELOCITY = 25.0f;

    public const float OXYTOXY_DAMAGE = 20.0f;

    public const float CYTOTOXIN_DAMAGE = 14.0f;

    public const float OXYGEN_INHIBITOR_DAMAGE = 19.0f;

    public const float CHANNEL_INHIBITOR_ATP_DEBUFF = 0.5f;
    public const float CHANNEL_INHIBITOR_DEBUFF_DURATION = 15;

    public const float MACROLIDE_BASE_MOVEMENT_DEBUFF = 0.8f;
    public const float MACROLIDE_DEBUFF_DURATION = 5;

    public const float TOXIN_TOXICITY_DAMAGE_MODIFIER_STRENGTH = 0.5f;
    public const float DEFAULT_TOXICITY = 0.0f;

    /// <summary>
    ///   Each oxygen using organelle in a cell increases damage caused by oxygen-inhibiting toxin by this amount,
    ///   up to a cap.
    /// </summary>
    public const float OXYGEN_INHIBITOR_DAMAGE_BUFF_PER_ORGANELLE = 0.05f;

    public const float OXYGEN_INHIBITOR_DAMAGE_BUFF_MAX = 0.5f;

    public const float OXYTOXY_DAMAGE_DEBUFF_PER_ORGANELLE = 0.05f;

    public const float OXYTOXY_DAMAGE_DEBUFF_MAX = 0.75f;

    /// <summary>
    ///   If the player has more than this much health, a single damage event cannot kill them. Instead, it leaves
    ///   just a bit of health (1% or 0.1 whichever is more).
    /// </summary>
    public const float PLAYER_INSTANT_KILL_PROTECTION_HEALTH_THRESHOLD = 5.0f;

    /// <summary>
    ///   How much a cell's speed is slowed when travelling through slime
    /// </summary>
    public const float MUCILAGE_IMPEDE_FACTOR = 5.0f;

    /// <summary>
    ///   How much a cell's speed is increased when secreting slime (scaling with secreted compound amount)
    /// </summary>
    public const float MUCILAGE_JET_FACTOR = 2200.0f;

    /// <summary>
    ///   Minimum stored slime needed to start secreting
    /// </summary>
    public const float MUCILAGE_MIN_TO_VENT = 0.01f;

    /// <summary>
    ///   Length in seconds for slime secretion cooldown
    /// </summary>
    public const float MUCILAGE_COOLDOWN_TIMER = 1.5f;

    /// <summary>
    ///   How many times cell gets slowed down with mucocyst (slime jet upgrade) on
    /// </summary>
    public const float MUCOCYST_SPEED_MULTIPLIER = 0.01f;

    /// <summary>
    ///   What fraction of the mucilage capacity is required to activate mucocyst (slime jet upgrade)
    /// </summary>
    public const float MUCOCYST_ACTIVATION_MUCILAGE_FRACTION = 0.5f;

    /// <summary>
    ///   How much mucocyst (slime jet upgrade) drains mucilage per second
    /// </summary>
    public const float MUCOCYST_MUCILAGE_DRAIN = 0.7f;

    public const float TOXIN_PROJECTILE_PHYSICS_SIZE = 1;

    public const float TOXIN_PROJECTILE_PHYSICS_DENSITY = 700;

    public const float CHUNK_PHYSICS_DAMPING = 0.2f;
    public const float MICROBE_PHYSICS_DAMPING = 0.99f;

    /// <summary>
    ///   This only really matters when cells are dead
    /// </summary>
    public const float MICROBE_PHYSICS_DAMPING_ANGULAR = 0.9f;

    /// <summary>
    ///   Delay when a toxin hits or expires until it is destroyed. This is used to give some time for the effect to
    ///   fade so this must always be at least as long as how long the despawn effect takes visually
    /// </summary>
    public const float EMITTER_DESPAWN_DELAY = 3;

    public const float AGENT_EMISSION_DISTANCE_OFFSET = 0.5f;

    /// <summary>
    ///   How long a toxin projectile can fly for before despawning if it doesn't hit anything before that
    /// </summary>
    public const float EMITTED_AGENT_LIFETIME = 5.0f;

    public const int MAX_EMITTED_AGENTS_ON_DEATH = 5;

    /// <summary>
    ///   Percentage of the compounds that compose the organelle
    ///   released upon death (between 0.0 and 1.0).
    /// </summary>
    public const float COMPOUND_MAKEUP_RELEASE_FRACTION = 0.9f;

    public const float COMPOUND_RELEASE_FRACTION = 0.9f;

    public const float PHYSICS_ALLOWED_Y_AXIS_DRIFT = 0.1f;

    /// <summary>
    ///   Buffers bigger than this number of elements will never be cached so if many entities track more than this
    ///   many collisions that's going to be bad in terms of memory allocations
    /// </summary>
    public const int MAX_COLLISION_CACHE_BUFFER_RETURN_SIZE = 50;

    /// <summary>
    ///   Physics layer ground is on (used for finding ground with raycast)
    /// </summary>
    public const int GROUND_COLLISION_LAYER = 3;

    /// <summary>
    ///   Collision mask for only hitting <see cref="GROUND_COLLISION_LAYER"/>
    /// </summary>
    public const uint GROUND_COLLISION_MASK = 1u << (GROUND_COLLISION_LAYER - 1);

    /// <summary>
    ///   How many buffers of similar length can be in the collision cache. This is quite high to ensure that basically
    ///   all entities' buffers can go to the cache for example when loading a save while in game. That is required
    ///   because most entities have the exact same buffer length.
    /// </summary>
    public const int MAX_COLLISION_CACHE_BUFFERS_OF_SIMILAR_LENGTH = 500;

    /// <summary>
    ///   How many collisions each normal entity can detect at once (if more collisions happen during an update the
    ///   rest are lost and can't be detected by the game logic)
    /// </summary>
    public const int MAX_SIMULTANEOUS_COLLISIONS_SMALL = 8;

    /// <summary>
    ///   A very small limit of collisions for entities that don't need to be able to detect many collisions. Note
    ///   that this is specifically picked to be lower by a power of two than the small limit to make collision
    ///   recording buffer cache work better (as it should hopefully put these two categories to separate buckets)
    /// </summary>
    public const int MAX_SIMULTANEOUS_COLLISIONS_TINY = 4;

    /// <summary>
    ///   How many collisions a default sensor can detect at once
    /// </summary>
    public const int MAX_SIMULTANEOUS_COLLISIONS_SENSOR = 20;

    public const int MAX_SIMULTANEOUS_COLLISIONS_RADIATION_SENSOR = 32;

    /// <summary>
    ///   Cooldown between agent emissions, in seconds.
    /// </summary>
    public const float AGENT_EMISSION_COOLDOWN = 2.2f;

    /// <summary>
    ///   The minimum amount of oxytoxy (or any agent) fired in one shot.
    /// </summary>
    public const float MINIMUM_AGENT_EMISSION_AMOUNT = MathUtils.EPSILON;

    /// <summary>
    ///   The maximum amount of oxytoxy (or any agent) fired in one shot.
    /// </summary>
    public const float MAXIMUM_AGENT_EMISSION_AMOUNT = 2.0f;

    /// <summary>
    ///   AI only consider shooting a toxin possible if it has this much toxin stored or more
    /// </summary>
    public const float AI_SHOOT_TOXIN_AFTER = 0.15f;

    /// <summary>
    ///   The time (in seconds) it takes a cloud being absorbed to halve its compounds.
    /// </summary>
    public const float CLOUD_ABSORPTION_HALF_LIFE = 0.02291666666f;

    /// <summary>
    ///   How much of a compound is actually given to a cell when absorbed
    /// </summary>
    public const float ABSORPTION_RATIO = 0.0000125f;

    /// <summary>
    ///   Should be greater than ABSORPTION_RATIO
    /// </summary>
    public const float SKIP_TRYING_TO_ABSORB_RATIO = 0.0002f;

    /// <summary>
    ///   How many compounds a cell can vent per second
    /// </summary>
    public const float COMPOUNDS_TO_VENT_PER_SECOND = 5.0f;

    public const float DEFAULT_MICROBE_VENT_THRESHOLD = 2.0f;

    public const float CELL_ADJACENCY_SPECIALIZATION_BONUS = 0.05f;

    /// <summary>
    ///   How many hexes in total (summed across all cells in the body plan) a multicellular organism can have before
    ///   the organism size penalty starts to apply
    /// </summary>
    public const int ORGANISM_SIZE_PENALTY_FREE_HEXES = 50;

    /// <summary>
    ///   Base strength of the organism size penalty per hex above <see cref="ORGANISM_SIZE_PENALTY_FREE_HEXES"/>.
    ///   With small amounts of extra hexes this is pretty much the fraction of specialization lost per extra hex.
    /// </summary>
    public const float ORGANISM_SIZE_PENALTY_PER_HEX = 0.0003f;

    /// <summary>
    ///   Controls how fast the exponential part of the size penalty grows. Each time this many extra hexes are
    ///   added, the per hex penalty strength is multiplied by e. Lower values make the penalty ramp up faster.
    /// </summary>
    public const float ORGANISM_SIZE_PENALTY_EXPONENTIAL_SCALE = 1500.0f;

    /// <summary>
    ///   The lowest the size penalty multiplier can go. Needs to stay above 0 as specialization factors must be
    ///   positive.
    /// </summary>
    public const float ORGANISM_SIZE_PENALTY_MIN_MULTIPLIER = 0.01f;

    /// <summary>
    ///   Multiplier for the adjacency specialization bonus given by a cavity cell to its neighbours.
    /// </summary>
    public const float CAVITY_CELL_ADJACENCY_BONUS_MULTIPLIER = 2.0f;

    /// <summary>
    ///   How many existing cell-to-cell adjacencies a player may break when repositioning a cell in the manual body
    ///   plan layout editor.
    /// </summary>
    public const int MANUAL_LAYOUT_MAX_IGNORED_CELL_ADJACENCIES = 2;

    /// <summary>
    ///   The minimum number of a moved cell's existing adjacent cells that must remain adjacent in the manual body
    ///   plan layout editor.
    /// </summary>
    public const int MANUAL_LAYOUT_MINIMUM_RETAINED_CELL_ADJACENCIES = 1;

    /// <summary>
    ///   How many empty hexes may separate cells that count as adjacent in the manual body plan layout editor.
    /// </summary>
    public const int MANUAL_LAYOUT_MAXIMUM_CELL_ADJACENCY_GAP = 2;

    /// <summary>
    ///   How many organelles a cell needs to have to be considered fully specialized. (i.e. the full specialization
    ///   bonus is granted)
    /// </summary>
    public const int CELL_SPECIALIZATION_STRENGTH_FULL_AT = 10;

    /// <summary>
    ///   Controls how strong the cell specialization effect is (this is a flat multiplier right now, but we could use
    ///   something like a power curve or another function for diminishing returns)
    /// </summary>
    public const float CELL_SPECIALIZATION_STRENGTH_MULTIPLIER = 0.5f;

    /// <summary>
    ///   Controls how much having a nucleus boosts the cell specialization effect
    /// </summary>
    public const float CELL_SPECIALIZATION_NUCLEUS_MULTIPLIER = 2.0f;

    /// <summary>
    ///   If more chunks exist at once than this, then some are forced to despawn immediately. In reality the effective
    ///   value is higher as spawned and microbe corpse chunks have now their individual limits (so the real limit is
    ///   double this)
    /// </summary>
    public const int FLOATING_CHUNK_MAX_COUNT = 45;

    public const float CHUNK_VENT_COMPOUND_MULTIPLIER = 5000.0f;

    public const float MICROBE_VENT_COMPOUND_MULTIPLIER = 10000.0f;

    public const float FLOATING_CHUNKS_DISSOLVE_SPEED = 0.3f;

    public const int DESPAWNING_CHUNK_LIFETIME = 150;

    public const float MEMBRANE_DISSOLVE_SPEED = 0.3f;

    public const float INTERACTION_BUTTONS_FULL_UPDATE_INTERVAL = 0.1f;

    public const int INTERACTION_BUTTONS_MAX_COUNT = 50;

    public const float INTERACTION_BUTTON_DEFAULT_Y_OFFSET = 1.0f;

    public const int INTERACTION_BUTTON_SIZE = 32;
    public const int INTERACTION_BUTTON_X_PIXEL_OFFSET = -INTERACTION_BUTTON_SIZE / 2;
    public const int INTERACTION_BUTTON_Y_PIXEL_OFFSET = -INTERACTION_BUTTON_SIZE / 2;

    public const float INTERACTION_DEFAULT_VISIBILITY_DISTANCE = 20.0f;
    public const float INTERACTION_DEFAULT_INTERACT_DISTANCE = 8.5f;

    public const float INTERACTION_MAX_ANGLE_TO_VIEW = MathF.PI;

    public const float WORLD_PROGRESS_BAR_FULL_UPDATE_INTERVAL = 0.1f;
    public const float WORLD_PROGRESS_BAR_MAX_DISTANCE = 15.0f;
    public const float WORLD_PROGRESS_BAR_MAX_COUNT = 15;
    public const float WORLD_PROGRESS_BAR_DEFAULT_WIDTH = 125;
    public const float WORLD_PROGRESS_BAR_MIN_WIDTH_TO_SHOW = 20;
    public const float WORLD_PROGRESS_BAR_DEFAULT_HEIGHT = 18;
    public const float WORLD_PROGRESS_BAR_MIN_HEIGHT = 6;
    public const float WORLD_PROGRESS_BAR_DISTANCE_SIZE_SCALE = 1.0f;
    public const float WORLD_PROGRESS_DEFAULT_Y_OFFSET = 3.5f;

    public const float INVENTORY_DRAG_START_ALLOWANCE = 0.15f;

    public const float NAME_LABELS_FULL_UPDATE_INTERVAL = 0.2f;
    public const int NAME_LABELS_MAX_COUNT_PER_CATEGORY = 30;
    public const float NAME_LABEL_VISIBILITY_DISTANCE = 300.0f;

    /// <summary>
    ///   Maximum number of damage events allowed for an entity. More than this are not recorded and is an error.
    /// </summary>
    public const int MAX_DAMAGE_EVENTS = 1000;

    /// <summary>
    ///   The maximum amount of ATP for a cell to take damage from lack of ATP. This used to be a hard-coded zero
    ///   but while under strain, ATP never reached that low, so an extra margin for ATP damage was added.
    /// </summary>
    public const float ATP_DAMAGE_THRESHOLD = 0.05f;

    /// <summary>
    ///   ATP storage fraction that is treated as full for HUD display purposes.
    /// </summary>
    public const float ATP_BAR_FULL_DISPLAY_FRACTION = 0.9f;

    /// <summary>
    ///   Minimum ATP margin that is treated as full for HUD display purposes.
    /// </summary>
    public const float ATP_BAR_FULL_DISPLAY_MINIMUM_MARGIN = 0.1f;

    /// <summary>
    ///   Amount of health per second regenerated
    /// </summary>
    public const float HEALTH_REGENERATION_RATE = 1.5f;

    /// <summary>
    ///   Time until a cell can regenerate after taking damage;
    /// </summary>
    public const float HEALTH_REGENERATION_COOLDOWN = 5.0f;

    /// <summary>
    ///   This much damage has to be caused in a single instance to prevent health regen. This is pretty high to avoid
    ///   small trickle damage the player can't notice from preventing health regen.
    /// </summary>
    public const float HEALTH_REGEN_STOP_DAMAGE_THRESHOLD = 0.15f;

    public const float HYDROGEN_SULFIDE_DAMAGE_INTERVAL = 0.75f;

    public const float HYDROGEN_SULFIDE_DAMAGE_THESHOLD = 0.05f;

    public const float HYDROGEN_SULFIDE_DAMAGE = 2.0f;

    public const float HYDROGEN_SULFIDE_DAMAGE_COMPOUND_DRAIN = 0.2f;

    public const float RADIATION_STRENGTH_MULTIPLIER = 0.02f;

    /// <summary>
    ///   Fraction of radiation (from the max amount) that starts to cause damage?
    /// </summary>
    public const float RADIATION_DAMAGE_THRESHOLD = 0.6f;

    public const float RADIATION_WARNING = RADIATION_DAMAGE_THRESHOLD - 0.15f;

    public const float RADIATION_DAMAGE_MULTIPLIER = 5.1f;

    /// <summary>
    ///   How often the radiation damage system runs (so the damage is applied)
    /// </summary>
    public const float RADIATION_DAMAGE_INTERVAL = 0.6f;

    public const float RADIATION_NATURAL_DECAY = 0.03f;

    public const float RADIATION_NATURAL_DECAY_WHEN_TAKING_DAMAGE = 5 * RADIATION_NATURAL_DECAY;

    public const float RADIATION_PROTECTION_PER_ORGANELLE = 0.1f;

    public const float ROCK_RADIATION_RADIUS = 25;

    public const float SCREEN_DAMAGE_FLASH_THRESHOLD = 0.2f;

    public const float SCREEN_DAMAGE_FLASH_DECAY_SPEED = 1.0f;

    public const float MICROBE_CAMERA_MIN_HEIGHT = 3.0f;

    public const float MICROBE_CAMERA_MAX_HEIGHT = 80.0f;

    public const float MULTICELLULAR_CAMERA_MIN_HEIGHT = 8.0f;

    /// <summary>
    ///   Multiplier for the maximum multicellular stage camera vision range when controlling a large colony.
    ///   Note that this cannot still cause the value to exceed <see cref="MULTICELLULAR_CAMERA_MAX_HEIGHT"/>
    /// </summary>
    public const float MULTICELLULAR_CAMERA_MAX_VISION_RANGE_MULTIPLIER = 1.15f;

    public const float MULTICELLULAR_EXTRA_VIEW_PER_CELL = 3;

    /// <summary>
    ///   The highest that the dynamic multicellular camera max height can get. This cannot be increased further
    ///   without adjusting game systems as that otherwise would cause pop in and compound cloud plane movement glitch
    ///   visuals.
    /// </summary>
    public const float MULTICELLULAR_CAMERA_MAX_HEIGHT = 110.0f;

    /// <summary>
    ///   Cells need at least this much ATP to regenerate health passively. This is now less than one to allow cells
    ///   with 1 storage to regenerate health. As reaching exactly full storage of ATP is not really possible due to
    ///   constant osmoregulation and processes running.
    /// </summary>
    public const float HEALTH_REGENERATION_ATP_THRESHOLD = 0.9f;

    /// <summary>
    ///   If a cell doesn't fulfil <see cref="HEALTH_REGENERATION_ATP_THRESHOLD"/> it can still be allowed if it is
    ///   this full on ATP (this allows small cells to heal with just 0.5 storage).
    /// </summary>
    public const float HEALTH_REGENERATION_ALTERNATIVE_ATP_FRACTION = 0.9f;

    /// <summary>
    ///   How often in seconds ATP damage is checked and applied if cell has no ATP
    /// </summary>
    public const float ATP_DAMAGE_CHECK_INTERVAL = 0.9f;

    /// <summary>
    ///   Because reproduction progress is most often time limited,
    ///   the bars can go to the reproduction ready state way too early, so this being false prevents that.
    /// </summary>
    public const bool ALWAYS_SHOW_STORED_COMPOUNDS_IN_REPRODUCTION_PROGRESS = false;

    /// <summary>
    ///   Multiplier on how much total compounds can be absorbed by organelles to grow per second compared to the free
    ///   compounds amount. Value of 2 means that having available compounds in storage can make reproduction 2x the
    ///   speed of just using free compounds.
    /// </summary>
    public const float MICROBE_REPRODUCTION_MAX_COMPOUND_USE = 2.25f;

    /// <summary>
    ///   Controls how many "free" compounds a microbe absorbs out of thin air (or water, really) per second for
    ///   reproduction use. Note this limit applies to all compounds combined, not to each individual compound type.
    ///   This is because it is way easier to implement that way.
    /// </summary>
    public const float MICROBE_REPRODUCTION_FREE_COMPOUNDS = 0.25f;

    /// <summary>
    ///   Bonus per hex given to the free compound rate (<see cref="MICROBE_REPRODUCTION_FREE_COMPOUNDS"/>)
    /// </summary>
    public const float MICROBE_REPRODUCTION_FREE_RATE_FROM_HEX = 0.02f;

    /// <summary>
    ///   A multiplier for <see cref="MICROBE_REPRODUCTION_MAX_COMPOUND_USE"/> and
    ///   <see cref="MICROBE_REPRODUCTION_FREE_COMPOUNDS"/> for multicellular microbes
    /// </summary>
    public const float MULTICELLULAR_REPRODUCTION_COMPOUND_MULTIPLIER = 2;

    public const float MULTICELLULAR_REPRODUCTION_COMPOUND_FROM_EACH_EXTRA_CELL = 0.9f;

    /// <summary>
    ///   A multiplier for <see cref="MICROBE_REPRODUCTION_MAX_COMPOUND_USE"/> for multicellular microbes
    /// </summary>
    public const float MULTICELLULAR_REPRODUCTION_COMPOUND_MAX_USE_MULTIPLIER = 3;

    /// <summary>
    ///   How much ammonia a microbe needs on top of the organelle initial compositions to reproduce
    /// </summary>
    public const float MICROBE_REPRODUCTION_COST_BASE_AMMONIA = 16;

    public const float MICROBE_REPRODUCTION_COST_BASE_PHOSPHATES = 16;

    /// <summary>
    ///   This is a base cost taken after the full colony has grown. So this can be increased to lengthen the time the
    ///   player plays as a full colony.
    /// </summary>
    public const float MULTICELLULAR_BASE_REPRODUCTION_COST_MULTIPLIER = 1.6f;

    /// <summary>
    ///   This modifies <see cref="MULTICELLULAR_BASE_REPRODUCTION_COST_MULTIPLIER"/> per cell. So each cost gets extra
    ///   multiplier on top <c>(cell count * this value) * cost</c>.
    /// </summary>
    public const float MULTICELLULAR_BASE_REPRODUCTION_COST_MULTIPLIER_PER_CELL = 0.08f;

    /// <summary>
    ///   Determines how big of a fraction of damage (of total health)
    ///   is dealt to a microbe at a time when it is out of ATP.
    /// </summary>
    public const float NO_ATP_DAMAGE_FRACTION = 0.04f;

    /// <summary>
    ///   Organelles won't take compounds if there is less available than this amount
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This is no longer zero as rounding can otherwise make compounds just disappear
    ///   </para>
    /// </remarks>
    public const float ORGANELLE_GROW_STORAGE_MUST_HAVE_AT_LEAST = 0.0001f;

    /// <summary>
    ///   Cost of moving the rigidity slider by one step in the microbe editor
    /// </summary>
    public const int MEMBRANE_RIGIDITY_COST_PER_STEP = 2;

    /// <summary>
    ///   Number used to convert between the value from the rigidity slider and the actual value
    /// </summary>
    public const float MEMBRANE_RIGIDITY_SLIDER_TO_VALUE_RATIO = 10;

    /// <summary>
    ///   How much fully rigid membrane adds hitpoints
    /// </summary>
    public const float MEMBRANE_RIGIDITY_HITPOINTS_MODIFIER = 30;

    /// <summary>
    ///   How much fully rigid membrane reduces movement factor of a cell
    /// </summary>
    public const float MEMBRANE_RIGIDITY_BASE_MOBILITY_MODIFIER = 0.1f;

    /// <summary>
    ///   How much ATP does engulf mode cost per second
    /// </summary>
    public const float ENGULFING_ATP_COST_PER_SECOND = 1.5f;

    /// <summary>
    ///   The speed reduction (multiplies the movement force) when a cell is in engulfing mode.
    /// </summary>
    public const float ENGULFING_MOVEMENT_MULTIPLIER = 0.588f;

    /// <summary>
    ///   The minimum size ratio between a cell and a possible engulfing victim.
    /// </summary>
    public const float ENGULF_SIZE_RATIO_REQ = 1.5f;

    /// <summary>
    ///   How much increased "size" things that are attached (microbe colony members, for example) get in engulfability
    ///   calculations. This is purely for being the target and doesn't help eating other things.
    /// </summary>
    public const float ENGULF_SIZE_ATTACHED_MULTIPLIER = 2;

    public const float EUKARYOTIC_ENGULF_SIZE_MULTIPLIER = 2.0f;

    /// <summary>
    ///   The duration for which an engulfable object can't be engulfed after being expelled.
    /// </summary>
    public const float ENGULF_EJECTED_COOLDOWN = 2.5f;

    public const float ENGULF_EJECTION_VELOCITY = 3.0f;

    /// <summary>
    ///   How many directions around an engulfer that is part of a colony are checked when looking for a direction to
    ///   eject things in that doesn't point at other colony members
    /// </summary>
    public const int ENGULF_EJECTION_COLONY_DIRECTION_CANDIDATES = 24;

    /// <summary>
    ///   Extra distance added to the radius of other colony members when checking if an ejection direction would
    ///   send the ejected object into them
    /// </summary>
    public const float ENGULF_EJECTION_COLONY_CLEARANCE = 0.5f;

    /// <summary>
    ///   Offsets how far should the chunks for expelled partially digested objects be spawned from the membrane.
    ///   0 means no offset and chunks are spawned directly on the membrane point.
    /// </summary>
    public const float EJECTED_PARTIALLY_DIGESTED_CELL_CORPSE_CHUNKS_SPAWN_OFFSET = 2.0f;

    /// <summary>
    ///   The measure of which beyond this threshold an engulfable is considered partially digested.
    ///   Used to determine whether a cell should be able to heal after being expelled from engulfment.
    /// </summary>
    public const float PARTIALLY_DIGESTED_THRESHOLD = 0.8f;

    /// <summary>
    ///   The maximum digestion progress in which an engulfable is considered fully digested. Do not change this.
    ///   It is assumed elsewhere that 1 means fully digested so this will break a bunch of stuff if you change this.
    /// </summary>
    public const float FULLY_DIGESTED_LIMIT = 1.0f;

    /// <summary>
    ///   The speed of which a cell can absorb compounds from digestible engulfed objects.
    /// </summary>
    public const float ENGULF_COMPOUND_ABSORBING_PER_SECOND = 0.3f;

    /// <summary>
    ///   How much compounds in relation to real compound amount can be absorbed from digestible engulfed objects.
    /// </summary>
    public const float ENGULF_BASE_COMPOUND_ABSORPTION_YIELD = 0.5f;

    /// <summary>
    ///   How long can cell be in engulf mode after activating without ATP
    /// </summary>
    public const float ENGULF_NO_ATP_TIME = 3.0f;

    /// <summary>
    ///   How much cell is damaged from engulfing while without ATP
    /// </summary>
    public const float ENGULF_NO_ATP_DAMAGE = 10.0f;

    /// <summary>
    ///   If cell has less than this ATP, then it triggers forced mode enter and takes damage.
    ///   <see cref="Components.MicrobeControlHelpers.EnterEngulfModeForcedState"/>
    /// </summary>
    public const float ENGULF_NO_ATP_TRIGGER_THRESHOLD = 0.7f;

    /// <summary>
    ///   On top of <see cref="ENGULF_NO_ATP_TRIGGER_THRESHOLD"/> ATP needs to be less than this fraction of storage.
    ///   This is to protect small cells that have only like max of 1 storage.
    /// </summary>
    public const float ENGULF_NO_ATP_FRACTION_OF_STORAGE_BELOW = 0.45f;

    /// <summary>
    ///   How often in seconds damage is checked and applied when cell digests a toxic cell
    /// </summary>
    public const float TOXIN_DIGESTION_DAMAGE_CHECK_INTERVAL = 0.9f;

    /// <summary>
    ///   Determines how damage is dealt to a microbe at a time when it digests a toxic cell.
    /// </summary>
    public const float TOXIN_DIGESTION_DAMAGE = 4.0f;

    /// <summary>
    ///   Lowest remaining health fraction where the most risk-taking AI microbes start considering ejecting a toxic
    ///   engulfed cell.
    /// </summary>
    public const float AI_TOXIC_ENGULFED_EJECT_MIN_HEALTH_FRACTION = 0.25f;

    /// <summary>
    ///   Highest remaining health fraction where the most cautious AI microbes start considering ejecting a toxic
    ///   engulfed cell.
    /// </summary>
    public const float AI_TOXIC_ENGULFED_EJECT_MAX_HEALTH_FRACTION = 0.75f;

    /// <summary>
    ///   Lowest chance for risk-taking AI microbes to eject a toxic engulfed cell when past the health threshold.
    ///   These are calculated per-damage tick which is why these are quite low to not make ejection guaranteed.
    /// </summary>
    public const float AI_TOXIC_ENGULFED_EJECT_MIN_CHANCE = 0.05f;

    /// <summary>
    ///   Highest chance for cautious AI microbes to eject a toxic engulfed cell when past the health threshold.
    /// </summary>
    public const float AI_TOXIC_ENGULFED_EJECT_MAX_CHANCE = 0.40f;

    /// <summary>
    ///   Each enzyme addition grants a fraction, set by this variable, increase in digestion speed.
    /// </summary>
    public const float ENZYME_DIGESTION_SPEED_UP_FRACTION = 0.1f;

    /// <summary>
    ///   Each enzyme addition grants this fraction increase in compounds yield.
    /// </summary>
    public const float ENZYME_DIGESTION_EFFICIENCY_BUFF_FRACTION = 0.15f;

    /// <summary>
    ///   The maximum cap for efficiency of digestion.
    /// </summary>
    public const float ENZYME_DIGESTION_EFFICIENCY_MAXIMUM = 1.0f;

    public const float THERMOPLAST_MIN_ATP_TEMPERATURE = 20.0f;
    public const float THERMOPLAST_MAX_ATP_TEMPERATURE = 120.0f;
    public const float OPTIMAL_THERMOPLAST_TEMPERATURE = 100.0f;
    public const float THERMOPLAST_GUI_MAX_TEMPERATURE = 140.0f;

    public const float TEMPERATURE_CHANGE_TO_TEMPERATURE_MULTIPLIER = 40.0f;
    public const float THERMOPLAST_HEAT_UP_SPEED = 0.25f;

    /// <summary>
    ///   Biases the noise used for local temperature variations. Should correspond to what is set in
    ///   "HeatGradientPlane.tscn"
    /// </summary>
    public const float MICROBE_HEAT_NOISE_MIDDLE_POINT = 0.5f;

    public const float MICROBE_HEAT_NOISE_TO_WORLD_RATIO = 1 / MICROBE_HEAT_AREA_REPEAT_EVERY_WORLD_COORDINATE;
    public const float MICROBE_HEAT_AREA_REPEAT_EVERY_WORLD_COORDINATE = 400;

    public const float ADDITIONAL_DIGESTIBLE_GLUCOSE_AMOUNT_MULTIPLIER = 0.9f;

    public const string LIPASE_ENZYME = "lipase";

    public const string CHITINASE_ENZYME = "chitinase";

    public const string CELLULASE_ENZYME = "cellulase";

    public const string VACUOLE_DEFAULT_COMPOUND_NAME = "glucose";

    /// <summary>
    ///   How much the capacity of a specialized vacuole should be multiplied
    /// </summary>
    public const float VACUOLE_SPECIALIZED_MULTIPLIER = 2.0f;

    /// <summary>
    ///   How much ATP does binding mode cost per second
    /// </summary>
    public const float BINDING_ATP_COST_PER_SECOND = 2.0f;

    /// <summary>
    ///   Damage a single pilus stab does. Scaled by penetration depth so this is now much higher than before.
    /// </summary>
    public const float PILUS_BASE_DAMAGE = 235.0f;

    /// <summary>
    ///   Maximum damage a single pilus hit does, even if the penetration depth is very high
    /// </summary>
    public const float PILUS_MAX_DAMAGE = 45;

    public const float PILUS_MIN_DAMAGE = 2;

    public const float PILUS_PHYSICS_SIZE = 4.6f;

    /// <summary>
    ///   Damage a single injectisome stab does
    /// </summary>
    public const float INJECTISOME_BASE_DAMAGE = 15.0f;

    public const string PILUS_INJECTISOME_UPGRADE_NAME = "injectisome";

    /// <summary>
    ///   How much time (in seconds) an injectisome applies invulnerability upon damage. Note the invulnerability is
    ///   not against all other damage types, but just the pilus.
    /// </summary>
    public const float INJECTISOME_INVULNERABLE_TIME = 0.35f;

    /// <summary>
    ///   How long the shortest pilus cooldown is after dealing damage. This is applied if the damage just barely
    ///   crosses <see cref="PILUS_MIN_DAMAGE_TRIGGER_COOLDOWN"/>
    /// </summary>
    public const float PILUS_MIN_COOLDOWN = 0.2f;

    public const float PILUS_MAX_COOLDOWN = 0.45f;

    public const float PILUS_MIN_DAMAGE_TRIGGER_COOLDOWN = PILUS_MIN_DAMAGE;

    /// <summary>
    ///   Osmoregulation ATP cost per second per hex
    /// </summary>
    public const float ATP_COST_FOR_OSMOREGULATION = 1.0f;

    public const float MICROBE_FLASH_DURATION = 0.6f;

    public const float HUD_BAR_FLASH_DURATION = 0.67f;

    // Darwinian Evo Values
    public const int CREATURE_DEATH_POPULATION_LOSS = -30;
    public const int CREATURE_REPRODUCE_POPULATION_GAIN = 50;
    public const int CREATURE_REPRODUCE_SEXUAL_POPULATION_GAIN = CREATURE_REPRODUCE_POPULATION_GAIN * 3;

    /// <summary>
    ///   Gametes are shot a lot, so their population gain is limited
    /// </summary>
    public const int CREATURE_PRODUCE_GAMETE_POPULATION_GAIN = 5;

    // TODO: https://github.com/Revolutionary-Games/Thrive/issues/4694
    public const int CREATURE_KILL_POPULATION_GAIN = 50;
    public const int CREATURE_SCAVENGE_POPULATION_GAIN = 10;
    public const int CREATURE_ESCAPE_POPULATION_GAIN = 50;

    /// <summary>
    ///   How often a microbe can get the engulf escape population bonus
    /// </summary>
    public const float CREATURE_ESCAPE_INTERVAL = 5;

    public const int PLAYER_DEATH_POPULATION_LOSS_CONSTANT = -20;
    public const float PLAYER_DEATH_POPULATION_LOSS_COEFFICIENT = 1 / 1.5f;
    public const int PLAYER_REPRODUCTION_POPULATION_GAIN_CONSTANT = 50;
    public const float PLAYER_REPRODUCTION_POPULATION_GAIN_COEFFICIENT = 1.2f;
    public const int PLAYER_PATCH_EXTINCTION_POPULATION_LOSS_CONSTANT = -35;
    public const float PLAYER_PATCH_EXTINCTION_POPULATION_LOSS_COEFFICIENT = 1 / 1.2f;

    public const double MICROBE_POPULATION_MULTIPLIER = 1000000000000;
    public const string MICROBE_POPULATION_SUFFIX = "T";

    public const int BASE_MUTATION_POINTS = 100;

    /// <summary>
    ///   Used to limit single edit costs to allow doing them even at double the MP cost.
    /// </summary>
    public const int MAX_SINGLE_EDIT_MP_COST = 100;

    /// <summary>
    ///   As mutation points are now calculated with floats, there can be situations where the player just barely
    ///   cannot afford something they should be able to afford, so we allow going negative by this much.
    /// </summary>
    public const double ALLOWED_MP_OVERSHOOT = -0.0001;

    public const double SMALL_MP_COST = 0.1;

    public const int MUTATION_POINTS_DECIMALS = 1;

    public const int ORGANELLE_REMOVE_COST = 10;
    public const int ORGANELLE_MOVE_COST = 5;
    public const int ORGANELLE_CHEAPEST_COST = 20;

    // This can be set per cell type, but is currently always constant
    public const int CELL_ADD_COST = 15;

    public const int CELL_REMOVE_COST = 5;

    public const int MULTICELLULAR_REPRODUCTION_METHOD_CHANGE_COST = 50;

    public const int MULTICELLULAR_ANISOGAMY_UPGRADE_COST = 55;

    public const int MASS_BUDDING_CELL_COUNT_CHANGE_COST = 10;
    public const int MASS_BUDDING_MINIMUM_BUD_SIZE = 2;

    public const string ORGANELLE_UPGRADE_SPECIAL_NONE = "none";

    public const int METABALL_ADD_COST = 7;
    public const int METABALL_REMOVE_COST = 5;
    public const int METABALL_MOVE_COST = 3;
    public const int METABALL_RESIZE_COST = 3;

    public const float METABALL_MIN_SIZE = 0.4f;
    public const float METABALL_SIZE_STEP = 0.1f;
    public const float METABALL_MAX_SIZE = 5.0f;

    public const float GAMETE_MERGE_DISTANCE_SQUARED = 4 * 4;
    public const float GAMETE_INITIAL_VELOCITY = 90;
    public const float GAMETE_SENSOR_RADIUS_BEYOND_MEMBRANE = 15;

    /// <summary>
    ///   Automatically stops the player gamete shoot signal after this time
    /// </summary>
    public const float SIGNAL_GAMETE_TURN_OFF_AFTER = 20;

    public const float GAMETE_FORCE_SHOOT_INTERVAL = 10;

    /// <summary>
    ///   Max distance between the closest cells of an AI colony and the colony that signals it to shoot a gamete for
    ///   the AI to react
    /// </summary>
    public const float GAMETE_FORCE_SHOOT_DISTANCE_SQUARED = 90 * 90;

    public const float GAMETE_MATE_CALL_MAX_DISTANCE_SQUARED = 550 * 550;

    /// <summary>
    ///   How close (between the closest cells of the colonies) an AI responding to a mate call tries to get
    /// </summary>
    public const float GAMETE_MATE_CALL_TARGET_DISTANCE_SQUARED = 40 * 40;

    /// <summary>
    ///   How often an AI re-evaluates whether it should respond to a mate call (in seconds)
    /// </summary>
    public const float GAMETE_MATE_CALL_RECHECK_INTERVAL = 10;

    /// <summary>
    ///   This timer makes a colony fire a gamete even if it cannot turn to face the player within this many seconds
    /// </summary>
    public const float GAMETE_SHOOT_AFTER_ANGLE_FAILS_FOR = 12;

    public const float MICROBE_MATE_FORCE_SPAWN_INTERVAL = 90;
    public const float MATE_FORCE_SPAWN_ERROR_REPORT_INTERVAL = 15;

    public const float GAMETE_FUSION_ANIMATION_DURATION = 5.0f;

    /// <summary>
    ///   The chance that a gamete spawns instead of a colony. Only works for species with sexual reproduction
    /// </summary>
    public const float GAMETE_SPAWN_CHANCE = 0.2f;

    /// <summary>
    ///   The compound gaining threshold that determines if an AI-controlled spore can germinate or not.
    /// </summary>
    public const float AI_SPORE_GERMINATION_COMPOUND_THRESHOLD = 0.6f;

    // Corpse info
    public const int CORPSE_CHUNK_MINIMUM = 1;
    public const int CORPSE_CHUNK_DIVISOR = 4;
    public const float CORPSE_CHUNK_AMOUNT_MULTIPLIER = 1.0f;
    public const int CORPSE_CHUNK_AMOUNT_CAP = 6;
    public const string DEFAULT_CHUNK_MODEL_NAME = "cytoplasm";

    // TODO: remove the drag variables if https://github.com/Revolutionary-Games/Thrive/issues/4719 is not decided to
    // be implemented
    /// <summary>
    ///   The drag force is calculated by taking the current velocity
    ///   and multiplying it by this. This must be negative!
    /// </summary>
    public const float CELL_DRAG_MULTIPLIER = -0.12f;

    public const float CELL_SIZE_DRAG_MULTIPLIER = -0.003f;

    /// <summary>
    ///   If drag is below this it isn't applied to let the cells come to a halt properly
    /// </summary>
    public const float CELL_REQUIRED_DRAG_BEFORE_APPLY = 0.0033f;

    public const float CHEMORECEPTOR_RANGE_MIN = 2;
    public const float CHEMORECEPTOR_RANGE_MAX = 700;
    public const float CHEMORECEPTOR_RANGE_DEFAULT = 350;
    public const float CHEMORECEPTOR_AMOUNT_MIN = 1;
    public const float CHEMORECEPTOR_AMOUNT_MAX = 5000;
    public const float CHEMORECEPTOR_AMOUNT_DEFAULT = 100;
    public const float CHEMORECEPTOR_SEARCH_UPDATE_INTERVAL = 0.25f;
    public const Compound CHEMORECEPTOR_DEFAULT_COMPOUND = Compound.Glucose;

    /// <summary>
    ///   Size, in radians, of the gaps between directions the chemoreceptor checks for compounds
    /// </summary>
    public const double CHEMORECEPTOR_ARC_SIZE = Math.PI / 24.0;

    /// <summary>
    ///   This should be the max needed hexes (nucleus {10} * 6-way symmetry)
    /// </summary>
    public const int MAX_HOVER_HEXES = 60;

    public const int MAX_SYMMETRY = 6;

    // Cell Colors
    public const float MIN_COLOR = 0.0f;
    public const float MAX_COLOR = 0.9f;

    public const float MIN_COLOR_MUTATION = -0.2f;
    public const float MAX_COLOR_MUTATION = 0.2f;

    public const float MIN_OPACITY = 0.5f;
    public const float MAX_OPACITY = 1.8f;

    public const float MIN_OPACITY_CHITIN = 0.4f;
    public const float MAX_OPACITY_CHITIN = 1.2f;

    public const float ORGANELLE_TINT_STRENGTH = 0.1f;

    // Min Opacity Mutation
    public const float MIN_OPACITY_MUTATION = -0.01f;
    public const float MAX_OPACITY_MUTATION = 0.01f;

    // Mutation Variables
    public const int MAX_VARIANTS_PER_MUTATION = 50;
    public const int MAX_VARIANTS_IN_MUTATIONS = 25;
    public const float MUTATION_BACTERIA_TO_EUKARYOTE = 0.01f;
    public const float MUTATION_CREATION_RATE = 0.25f;
    public const float MUTATION_NEW_ORGANELLE_CHANCE = 0.25f;
    public const float MUTATION_DELETION_RATE = 0.05f;
    public const float MUTATION_REPLACEMENT_RATE = 0.1f;

    public const int DIRECTION_ORGANELLE_CHECK_MAX_DISTANCE = 500;

    // Max fear and aggression and activity
    public const float MAX_SPECIES_AGGRESSION = 400.0f;
    public const float MAX_SPECIES_FEAR = 400.0f;
    public const float MAX_SPECIES_ACTIVITY = 400.0f;
    public const float MAX_SPECIES_FOCUS = 400.0f;
    public const float MAX_SPECIES_OPPORTUNISM = 400.0f;

    public const float DEFAULT_BEHAVIOUR_VALUE = 100.0f;
    public const float SESSILE_ACTIVITY_THRESHOLD = MAX_SPECIES_ACTIVITY / 10;

    /// <summary>
    ///   Minimum extra bacteria to spawn
    /// </summary>
    public const int MIN_BACTERIAL_SWARM_SIZE = 0;

    /// <summary>
    ///   Maximum extra bacteria to spawn
    /// </summary>
    public const int MAX_BACTERIAL_SWARM_SIZE = 3;

    /// <summary>
    ///   If a species has this many hexes then <see cref="MAX_BACTERIAL_SWARM_SIZE"/> is debuffed by one for this
    ///   species. This value is divided by 2 as the hex size of bacteria only count for half of a "full" hex. When
    ///   tweaking only change the first number for future readability (and not the division by 2 part).
    /// </summary>
    public const float REDUCE_BACTERIAL_SWARM_AFTER_HEX_COUNT = 6 / 2.0f;

    /// <summary>
    ///   Even more reduces the bacteria swarm size of a species that is this big when spawning
    /// </summary>
    public const float FURTHER_REDUCE_BACTERIAL_SWARM_AFTER_HEX_COUNT = 10 / 2.0f;

    /// <summary>
    ///   Probability, rolled at each AI step (which happens very often), that the AI will try to engulf something
    ///   it can't eat
    /// </summary>
    public const float AI_BAD_ENGULF_CHANCE = 0.15f;

    // Average number of calls to think method before doing expensive cloud-finding calculations
    public const int AI_STEPS_PER_SMELL = 20;

    /// <summary>
    ///   Threshold to not be stuck in tiny local maxima during gradient ascent algorithms.
    /// </summary>
    public const float AI_GRADIENT_DETECTION_THRESHOLD = 0.005f;

    public const float AI_BASE_MOVEMENT = 1.0f;
    public const float AI_ENGULF_STOP_DISTANCE = 0.8f;

    public const float AI_BECOME_AGGRESSIVE_DISTANCE_SQUARED = 120 * 120;
    public const float AI_FOLLOW_DISTANCE_SQUARED = 60 * 60;
    public const float AI_FLEE_DISTANCE_SQUARED = 85 * 85;
    public const float AI_MOVE_DISTANCE_SQUARED = 240 * 240;

    public const float AI_SIGNALING_CHANCE = 0.05f;

    public const float AI_BASE_TOXIN_SHOOT_ANGLE_PRECISION = 5;

    /// <summary>
    ///   How much less active cells are during the night
    /// </summary>
    public const float AI_ACTIVITY_NIGHT_MULTIPLIER = 0.5f;

    public const float AI_ACTIVITY_NIGHT_MULTIPLIER_SESSILE = 0.02f;

    public const float AI_ACTIVITY_TO_BE_FULLY_ACTIVE_DURING_NIGHT = 340;
    public const float AI_ACTIVITY_TO_BE_SESSILE_DURING_NIGHT = 50;

    // Personality Mutation
    public const float MAX_SPECIES_PERSONALITY_MUTATION = 40.0f;
    public const float MIN_SPECIES_PERSONALITY_MUTATION = -40.0f;

    // Genus splitting and name mutation
    public const int MUTATION_WORD_EDIT = 10;
    public const int DIFFERENCES_FOR_GENUS_SPLIT = 1;

    /// <summary>
    ///   Populations of species that are under this will be killed off by auto-evo (perhaps should depend on size?)
    /// </summary>
    public const int AUTO_EVO_MINIMUM_VIABLE_POPULATION = 5;

    // Auto evo population algorithm tweak variables
    // TODO: move all of these into auto-evo_parameters.json
    public const int AUTO_EVO_MINIMUM_MOVE_POPULATION = 50;
    public const float AUTO_EVO_MINIMUM_MOVE_POPULATION_FRACTION = 0.1f;
    public const float AUTO_EVO_MAXIMUM_MOVE_POPULATION_FRACTION = 0.4f;

    public const float AUTO_EVO_ENGULF_PREDATION_SCORE = 150;
    public const float AUTO_EVO_PILUS_PREDATION_SCORE = 5000;
    public const float AUTO_EVO_PILUS_DEFENSE_SCORE = 2000;
    public const float AUTO_EVO_TOXIN_PREDATION_SCORE = 90000;
    public const float AUTO_EVO_TOXIN_ENGULFMENT_DEFENSE_MODIFIER = 0.007f;
    public const float AUTO_EVO_TOXIN_AFFECTED_PROPORTION_SCALING = 0.00008f;
    public const float AUTO_EVO_SIZE_AFFECTED_PROJECTILE_MISS_FACTOR = 0.5f;
    public const float AUTO_EVO_TOXICITY_HIT_MODIFIER = 4.0f;
    public const float AUTO_EVO_SLIME_JET_SCORE = 30;
    public const float AUTO_EVO_MUCOCYST_SCORE = 40;
    public const float AUTO_EVO_PULL_CILIA_MODIFIER = 0.8f;
    public const float AUTO_EVO_ENGULF_LUCKY_CATCH_PROBABILITY = 0.1f;
    public const float AUTO_EVO_CHEMORECEPTOR_PREDATION_BASE_MODIFIER = 1.2f;
    public const float AUTO_EVO_CHEMORECEPTOR_PREDATION_VARIABLE_MODIFIER = 0.8f;
    public const float AUTO_EVO_CHEMORECEPTOR_BASE_SCORE = 0.4f;
    public const float AUTO_EVO_CHEMORECEPTOR_VARIABLE_CLOUD_SCORE = 8;
    public const float AUTO_EVO_CHEMORECEPTOR_VARIABLE_CHUNK_SCORE = 0.00007f;
    public const float AUTO_EVO_CHUNK_LEAK_MULTIPLIER = 0.2f;
    public const float AUTO_EVO_PREDATION_ENERGY_MULTIPLIER = 0.1f;
    public const float AUTO_EVO_COMPOUND_ENERGY_AMOUNT = 2400;
    public const float AUTO_EVO_CHUNK_ENERGY_AMOUNT = 90000000;
    public const float AUTO_EVO_CHUNK_AMOUNT_NERF = 0.01f;
    public const float AUTO_EVO_PASSIVE_COMPOUND_COLLECTION_FRACTION = 0.1f;
    public const float AUTO_EVO_REPRODUCTION_COMPOUND_PRODUCTION_SCORE = 3000.0f;
    public const float AUTO_EVO_REPRODUCTION_COMPOUND_COST_WEAKENING_MODIFIER = 0.2f;
    public const float AUTO_EVO_SPRINTING_CONSUMPTION = 0.1f;

    public const float AUTO_EVO_MAX_AGGRESSION_ENERGY_PENALTY = 0.8f;
    public const float AUTO_EVO_MAX_AGGRESSION_GATHERING_PENALTY = 0.1f;
    public const float AUTO_EVO_MAX_FEAR_ENERGY_PENALTY = 0.005f;
    public const float AUTO_EVO_MAX_FEAR_GATHERING_PENALTY = 0.000f;
    public const float AUTO_EVO_MAX_OPPORTUNISM_BONUS = 0.4f;
    public const float AUTO_EVO_MAX_OPPORTUNISM_PENALTY = 0.05f;
    public const float AUTO_EVO_MAX_FOCUS_CHUNK_BONUS = 0.9f;
    public const float AUTO_EVO_MAX_FOCUS_CLOUD_BONUS = 0.5f;
    public const float AUTO_EVO_MAX_FOCUS_PENALTY = 0.1f;

    public const float AUTO_EVO_PREDATION_DEFENSE_SCORE_MODIFIER = 0.5f;

    public const float AUTO_EVO_ARTIFICIAL_UPGRADE_BONUS_SMALL = 1.5f;
    public const float AUTO_EVO_ARTIFICIAL_UPGRADE_BONUS = 20.0f;

    /// <summary>
    ///   Auto-evo energy cost benefit to match the current (possibly temporary) gameplay effect of the binding agent
    /// </summary>
    public const float AUTO_EVO_COLONY_OSMOREGULATION_BONUS = 0.08f;

    /// <summary>
    ///   Auto-evo effect bonus from using the signalling agent to bring help
    /// </summary>
    public const float AUTO_EVO_SIGNALLING_BONUS = 1.4f;

    public const int AUTO_EVO_MAX_CELL_COUNT = 20;
    public const int AUTO_EVO_CUTOFF_CELL_COUNT = 25;

    public const int AI_FOLLOW_PLAYER_MIGRATION_TO_EMPTY_PATCH_THRESHOLD = 2;

    public const int AI_FOLLOW_FREE_POPULATION_GIVEN = 100;

    /// <summary>
    ///   Default cell's score, value is compared to <see cref="AutoEvoLysosomeEnzymesScores"/>
    /// </summary>
    public const float AUTO_EVO_BASE_DIGESTION_SCORE = 1;

    public const float AUTO_EVO_NIGHT_STORAGE_NOT_ENOUGH_PENALTY = 0.1f;
    public const float AUTO_EVO_NIGHT_SESSILITY_COLLECTING_PENALTY_MULTIPLIER = 1.2f;
    public const float AUTO_EVO_MAX_NIGHT_SESSILITY_COLLECTING_PENALTY = 0.7f;

    public const float AUTO_EVO_MAX_BONUS_FROM_ENVIRONMENTAL_STORAGE = 2.5f;

    public const float AUTO_EVO_COLOR_CHANGE_MAX_STEP = 0.5f;

    public const float AUTO_EVO_MUTATION_RIGIDITY_STEP = 0.35f;
    public const float AUTO_EVO_MUTATION_TOXICITY_STEP = 0.2f;

    public const int AUTO_EVO_THRESHOLD_MICHE_MAX_SCORE = 1;

    public const int AUTO_EVO_MAX_MUTATION_RECURSIONS = 3;

    public const int AUTO_EVO_ORGANELLE_ADD_ATTEMPTS = 15;
    public const int AUTO_EVO_ORGANELLE_REMOVE_ATTEMPTS = 10;
    public const int AUTO_EVO_ORGANELLE_UPGRADE_ATTEMPTS = 5;

    /// <summary>
    ///   If a species is adapted to its environment, this is the chance it will try to perfectly adapt anyway
    /// </summary>
    public const float AUTO_EVO_TOLERANCE_PERFECT_CHANCE_IF_ADAPTED = 0.001f;

    /// <summary>
    ///   When a species is getting tolerance changes, this is the chance it will also try to perfectly adapt another
    ///   stat that was already good enough. Note that this being too high can interfere with a species adapting to new
    ///   conditions normally.
    /// </summary>
    public const float AUTO_EVO_TOLERANCE_PERFECT_CHANCE_OTHER = 0.01f;

    public const float AUTO_EVO_PREDICTION_UPDATE_INTERVAL = 0.95f;

    /// <summary>
    ///   When doing an auto-evo prediction, this much free population is placed into the moved-to patch if the player
    ///   is not in the patch yet.
    ///   Helps to give some indication on how well adapted the player species is to the target patch.
    /// </summary>
    public const int AUTO_EVO_PREDICTION_MOVE_EMPTY_EXTRA_POPULATION = 50;

    public const bool AUTO_EVO_TRACK_STEP_TIME = false;

    public const float AUTO_EVO_SINGLE_STEP_WARNING_TIME = 0.4f;

    public const int EDITOR_TIME_JUMP_MILLION_YEARS = 50;
    public const float GLUCOSE_MIN = 0.0f;

    // Tweak variable for how fast compounds diffuse between patches
    public const float COMPOUND_DIFFUSE_BASE_MOVE_AMOUNT_SIMPLE = 0.8f;

    // More complex square root distance movement calculation variables:
    public const float COMPOUND_DIFFUSE_BASE_MOVE_AMOUNT = 1;
    public const float COMPOUND_DIFFUSE_BASE_DISTANCE = 1;

    // Configuration for how much marine snow there is based on existing species
    public const float MINIMUM_MARINE_SNOW_DENSITY = 0.00008f;
    public const long MINIMUM_MARINE_SNOW_POPULATION = 200;
    public const float NORMAL_HIGH_MARINE_SNOW_DENSITY = 0.0001f;
    public const long NORMAL_HIGH_MARINE_SNOW_POPULATION = 10000;
    public const float MAXIMUM_MARINE_SNOW_DENSITY = 0.0004f;
    public const long MAXIMUM_MARINE_SNOW_POPULATION = 20000;

    /// <summary>
    ///   Reduces marine snow the farther it needs to fall down
    /// </summary>
    public const float MARINE_SNOW_LOSS_MULTIPLIER_PER_PATCH = 0.7f;

    // Volcanism co2 production configuration
    public const float VOLCANISM_VENTS_CO2_STRENGTH = 0.19f;
    public const float VOLCANISM_VENTS_CO2_THRESHOLD = 0.3f;

    public const float VOLCANISM_SURFACE_CO2_STRENGTH = 0.050f;
    public const float VOLCANISM_SURFACE_CO2_THRESHOLD = 0.15f;

    public const float VOLCANISM_FLOOR_CO2_STRENGTH = 0.010f;
    public const float VOLCANISM_FLOOR_CO2_THRESHOLD = 0.1f;

    public const float MIN_HYDROGEN_SULFIDE_FRACTION = 0.517f;
    public const double HYDROGEN_SULFIDE_ENVIRONMENT_EATING_MULTIPLIER = 0.00000001;
    public const float HYDROGEN_SULFIDE_NATURAL_DECAY_FACTOR = 0.3f;

    public const float HYDROGEN_SULFIDE_NATURAL_DECAY_INCREASE_PER_OXYGEN = 0.021f;
    public const float HYDROGEN_SULFIDE_NATURAL_DECAY_FACTOR_OXYGEN = 0.1f;
    public const float HYDROGEN_SULFIDE_OXYGEN_TOTAL_CUTOFF = 0.01f;

    public const double AMMONIA_ENVIRONMENT_CONSUMPTION_MULTIPLIER = 0.00000000001;
    public const double AMMONIA_ENVIRONMENT_PRODUCTION_MULTIPLIER = 0.0000001;
    public const float AMMONIA_ENVIRONMENT_SPEED_MULTIPLIER = 0.9f;

    /// <summary>
    ///   Ammonia cloud size to use when ammonia production adds ammonia to a patch that has no ammonia clouds.
    ///   at the time of writing, matches the ammonia cloud size the runoff event uses in the same situation.
    /// </summary>
    public const float AMMONIA_PRODUCTION_DEFAULT_CLOUD_AMOUNT = 90000;

    /// <summary>
    ///   Below this value oxygen doesn't cause iron chunks to become less common
    /// </summary>
    public const float MIN_OXYGEN_BEFORE_OXIDATION = 0.01f;

    public const float MIN_IRON_DENSITY_OXIDATION = 0.35f;
    public const float CHUNK_OXIDATION_SPEED = 0.3f;

    // These control the safe levels of nitrogen in a patch (due to other effects, the max is also not really an
    // absolute)
    public const float MAX_NITROGEN_LEVEL = 0.75f;
    public const float SOFT_MIN_NITROGEN_LEVEL = 0.3f;

    /// <summary>
    ///   Controls how fast the "other" category of gases disappears
    /// </summary>
    public const float OTHER_GASES_DECAY_SPEED = 0.08f;

    // Patch event variables
    public const float VENT_ERUPTION_CHANCE = 0.15f;
    public const float VENT_ERUPTION_HYDROGEN_SULFIDE_INCREASE = 0.0005f;
    public const float VENT_ERUPTION_CARBON_DIOXIDE_INCREASE = 0.3f;

    public const float GLOBAL_GLACIATION_OXYGEN_THRESHOLD = 0.055f;
    public const float GLOBAL_GLACIATION_PATCHES_THRESHOLD = 0.55f;
    public const float GLOBAL_GLACIATION_CHANCE = 0.53f;
    public const int GLOBAL_GLACIATION_MIN_DURATION = 2;
    public const int GLOBAL_GLACIATION_MAX_DURATION = 6;
    public const int GLOBAL_GLACIATION_HEADS_UP_DURATION = 1;
    public const float GLOBAL_GLACIATION_SUNLIGHT_MULTIPLICATION = 0.5f;

    public const float METEOR_IMPACT_CHANCE = 0.28f;
    public const float METEOR_IMPACT_SUNLIGHT_MULTIPLICATION = 0.75f;

    public const int RUNOFF_MIN_DURATION = 2;
    public const int RUNOFF_MAX_DURATION = 4;
    public const float RUNOFF_INITIAL_CHANCE = 0.35f;
    public const float RUNOFF_FINAL_CHANCE = 0.1f;
    public const int RUNOFF_CHANCE_DIMINISH_DURATION = 15;
    public const float RUNOFF_CHANCE_OF_AFFECTING_ANOTHER_COMPOUND = 0.8f;
    public const float RUNOFF_COMPOUND_CHANGE = 0.00002f;
    public const float RUNOFF_MIN_CHUNK_DENSITY_MULTIPLIER = 20.0f;
    public const float RUNOFF_MAX_CHUNK_DENSITY_MULTIPLIER = 40.0f;

    public const int UPWELLING_MIN_DURATION = 2;
    public const int UPWELLING_MAX_DURATION = 4;
    public const float UPWELLING_INITIAL_CHANCE = 0.35f;
    public const float UPWELLING_FINAL_CHANCE = 0.1f;
    public const int UPWELLING_CHANCE_DIMINISH_DURATION = 15;
    public const float UPWELLING_CHANCE_OF_AFFECTING_ANOTHER_COMPOUND = 0.8f;
    public const float UPWELLING_DILUTION_COMPOUND_CHANGE = 0.00002f;

    public const int CURRENT_DILUTION_MIN_DURATION = 2;
    public const int CURRENT_DILUTION_MAX_DURATION = 4;
    public const float CURRENT_DILUTION_INITIAL_CHANCE = 0.4f;
    public const float CURRENT_DILUTION_FINAL_CHANCE = 0.11f;
    public const int CURRENT_DILUTION_CHANCE_DIMINISH_DURATION = 18;
    public const float CURRENT_DILUTION_CHANCE_OF_AFFECTING_ANOTHER_COMPOUND = 0.8f;
    public const float CURRENT_DILUTION_COMPOUND_CHANGE = -0.000025f;
    public const float CURRENT_DILUTION_MIN_CHUNK_DENSITY_MULTIPLIER = 20.0f;
    public const float CURRENT_DILUTION_MAX_CHUNK_DENSITY_MULTIPLIER = 40.0f;

    // These control how many game entities can exist at once
    public const int TINY_MAX_SPAWNED_ENTITIES = 80;
    public const int VERY_SMALL_MAX_SPAWNED_ENTITIES = 150;
    public const int SMALL_MAX_SPAWNED_ENTITIES = 220;
    public const int NORMAL_MAX_SPAWNED_ENTITIES = 300;
    public const int LARGE_MAX_SPAWNED_ENTITIES = 400;
    public const int VERY_LARGE_MAX_SPAWNED_ENTITIES = 500;
    public const int HUGE_MAX_SPAWNED_ENTITIES = 600;
    public const int EXTREME_MAX_SPAWNED_ENTITIES = 800;

    /// <summary>
    ///   Controls how fast entities are allowed to spawn
    /// </summary>
    public const int MAX_SPAWNS_PER_FRAME = 1;

    /// <summary>
    ///   Delete a max of this many entities per step to reduce lag from deleting tons of entities at once.
    ///   Note that this is a raw count and not a weighted count as game instability is probably related to the number
    ///   of deleted world child Nodes and not their complexity.
    /// </summary>
    public const int MAX_DESPAWNS_PER_FRAME = 4;

    /// <summary>
    ///   Multiplier for how many organelles inside spawned cells contribute to the entity count.
    /// </summary>
    public const float ORGANELLE_ENTITY_WEIGHT = 0.1f;

    public const float MICROBE_BASE_ENTITY_WEIGHT = 2;

    public const float FLOATING_CHUNK_ENTITY_WEIGHT = 1;

    /// <summary>
    ///   How often despawns happen on top of the normal despawns that are part of the spawn cycle
    /// </summary>
    public const float DESPAWN_INTERVAL = 0.08f;

    public const float CHANCE_MULTICELLULAR_SPAWNS_GROWN = 0.1f;
    public const float CHANCE_MULTICELLULAR_SPAWNS_PARTLY_GROWN = 0.3f;
    public const float CHANCE_MULTICELLULAR_PARTLY_GROWN_CELL_CHANCE = 0.4f;

    public const float TIME_BEFORE_TUTORIAL_CAN_PAUSE = 0.01f;

    /// <summary>
    ///   Time in the microbe stage (not counting when the game is paused) after which the movement type prompt can
    ///   be shown.
    ///   This doesn't count paused time. This value has to be long enough to not conflict with the microbe welcome
    ///   tutorial.
    /// </summary>
    public const float MOVEMENT_MODE_SELECTION_DELAY = 1.55f;

    /// <summary>
    ///   The size ratio an entity has to be in relation to the player for the engulfable tutorial to point to it.
    ///   This is to increase the chances of catching the target entity during the tutorial to reduce player
    ///   frustration. Increase the value to target bigger and slower entities, but less of them.
    /// </summary>
    public const float TUTORIAL_ENGULFABLE_SIZE_RATIO = 0.35f;

    public const float MICROBE_MOVEMENT_EXPLAIN_TUTORIAL_DELAY = 12.0f;
    public const float MICROBE_MOVEMENT_EXPLAIN_TUTORIAL_DELAY_CONTROLLER = 1.0f;
    public const float MICROBE_MOVEMENT_TUTORIAL_REQUIRE_DIRECTION_PRESS_TIME = 2.2f;
    public const float TUTORIAL_ENTITY_POSITION_UPDATE_INTERVAL = 0.2f;
    public const float TUTORIAL_GLUCOSE_MAKE_EMPTY_SPACE_AT_LEAST = 0.15f;
    public const float GLUCOSE_TUTORIAL_TRIGGER_ENABLE_FREE_STORAGE_SPACE = 0.03f;
    public const float GLUCOSE_TUTORIAL_COLLECT_BEFORE_COMPLETE = 0.21f;
    public const float MICROBE_REPRODUCTION_TUTORIAL_DELAY = 10;
    public const float HIDE_MICROBE_STAYING_ALIVE_TUTORIAL_AFTER = 60;
    public const float HIDE_MICROBE_DAY_NIGHT_TUTORIAL_AFTER = 40;
    public const float HIDE_MICROBE_ORGANELLE_DIVISION_TUTORIAL_AFTER = 60;
    public const float HIDE_MICROBE_ENGULFED_TUTORIAL_AFTER = 35;
    public const float OPEN_MICROBE_BECOME_MULTICELLULAR_TUTORIAL_AFTER = 30;
    public const float MICROBE_EDITOR_BUTTON_TUTORIAL_DELAY = 20;
    public const float HIDE_MICROBE_RESOURCE_SPLIT_TUTORIAL_AFTER = 60;
    public const float HIDE_MICROBE_SPECIES_MEMBER_DIED_AFTER = 60;

    public const float DAY_NIGHT_TUTORIAL_LIGHT_MIN = 0.01f;

    public const int TRIGGER_BINDING_AGENTS_TUTORIAL_AFTER_SESSIONS_WITH_NUCLEUS = 7;

    /// <summary>
    ///   Used to limit how often the hover indicator panels are updated. The default value is every 0.1 seconds.
    /// </summary>
    public const float HOVER_PANEL_UPDATE_INTERVAL = 0.1f;

    public const int MAX_RAY_HITS_FOR_INSPECT = 20;

    public const float TOOLTIP_OFFSET = 20;
    public const float TOOLTIP_DEFAULT_DELAY = 1.0f;
    public const float TOOLTIP_FADE_SPEED = 0.25f;

    public const float EDITOR_ARROW_OFFSET = 3.5f;
    public const float EDITOR_ARROW_INTERPOLATE_SPEED = 0.5f;

    public const float EDITOR_DEFAULT_CAMERA_HEIGHT = 10;

    public const float CELL_BILLBOARD_DEFAULT_SCALE_MULTIPLIER = 1.8f;

    /// <summary>
    ///   Length of one full flash cycle in seconds when a cell billboard is slowly flashing a warning
    /// </summary>
    public const float CELL_BILLBOARD_SLOW_WARNING_FLASH_PERIOD = 1.2f;

    /// <summary>
    ///   Length of one full flash cycle in seconds when a cell billboard is rapidly flashing a warning
    /// </summary>
    public const float CELL_BILLBOARD_FAST_WARNING_FLASH_PERIOD = 0.3f;

    public const float MAX_SPECIES_NAME_LENGTH_PIXELS = 230.0f;

    /// <summary>
    ///   Multiplier for cell editor actions in the multicellular editor
    /// </summary>
    public const float MULTICELLULAR_EDITOR_COST_FACTOR = 0.5f;

    /// <summary>
    ///   Multiplier for mutation point costs after entering the multicellular editor through sexual reproduction
    /// </summary>
    public const float SEXUAL_REPRODUCTION_MP_COST_FACTOR = 0.8f;

    public const float MINIMUM_RUNNABLE_PROCESS_FRACTION = 0.00001f;

    public const float DEFAULT_PROCESS_SPINNER_SPEED = MathF.PI * 2.0f;
    public const float DEFAULT_PROCESS_STATISTICS_AVERAGE_INTERVAL = 0.4f;

    public const int COLONY_SIZE_REQUIRED_FOR_MULTICELLULAR = 5;

    public const int COLONY_SIZE_REQUIRED_FOR_MACROSCOPIC = 15;
    public const int CELL_TYPES_REQUIRED_FOR_MACROSCOPIC = 3;
    public const float SPECIALIZATION_REQUIRED_FOR_MACROSCOPIC = 0.4f;
    public const float AVERAGE_ADJACENCY_REQUIRED_FOR_MACROSCOPIC = 0.1f;

    public const float BRAIN_POWER_REQUIRED_FOR_AWARE = 0.5f;
    public const float BRAIN_POWER_REQUIRED_FOR_AWAKENING = 5;

    /// <summary>
    ///   Squared distance after which a timed action is canceled due to moving too much
    /// </summary>
    public const float ACTION_CANCEL_DISTANCE = 5;

    /// <summary>
    ///   Main menu cancel priority. Main menu handles the cancel action for sub menus that don't have special needs
    ///   regarding exiting them <see cref="PAUSE_MENU_CANCEL_PRIORITY"/>
    /// </summary>
    public const int MAIN_MENU_CANCEL_PRIORITY = -3;

    /// <summary>
    ///   Pause menu has a lower cancel priority to avoid handling canceling being in the menu if an open submenu
    ///   has special actions it needs to do
    /// </summary>
    public const int PAUSE_MENU_CANCEL_PRIORITY = -2;

    public const int SUBMENU_CANCEL_PRIORITY = -1;

    /// <summary>
    ///   Popups have the highest priority to ensure they can react first.
    /// </summary>
    public const int POPUP_CANCEL_PRIORITY = int.MaxValue;

    public const int CUSTOM_FOCUS_DRAWER_RADIUS = 12;
    public const int CUSTOM_FOCUS_DRAWER_RADIUS_POINTS = 12;
    public const int CUSTOM_FOCUS_DRAWER_WIDTH = 3;
    public const bool CUSTOM_FOCUS_DRAWER_ANTIALIAS = true;

    /// <summary>
    ///   Performance in FPS below this value triggers the main menu low-performance warning (if 3D backgrounds are
    ///   enabled)
    /// </summary>
    public const float MAIN_MENU_LOW_PERFORMANCE_FPS = 28.5f;

    /// <summary>
    ///   How many seconds until a low-performance warning can be triggered after the main menu is started
    /// </summary>
    public const float MAIN_MENU_LOW_PERFORMANCE_CHECK_AFTER = 28.5f;

    /// <summary>
    ///   Maximum number of snapshots to store in patch history.
    /// </summary>
    public const int PATCH_HISTORY_RANGE = 10;

    /// <summary>
    ///   The maximum limit for number of events by time period to store in <see cref="GameWorld"/>.
    /// </summary>
    public const int GLOBAL_EVENT_LOG_CAP = 20;

    /// <summary>
    ///   Buffs small bacteria
    /// </summary>
    public const float MICROBE_MIN_ABSORB_RADIUS = 3;

    public const float PROCEDURAL_CACHE_CLEAN_INTERVAL = 9.3f;
    public const float PROCEDURAL_CACHE_MEMBRANE_KEEP_TIME = 500;
    public const float PROCEDURAL_CACHE_MICROBE_SHAPE_TIME = 7000;
    public const float PROCEDURAL_CACHE_LOADED_SHAPE_KEEP_TIME = 1000;
    public const float PROCEDURAL_CACHE_SIMPLE_SHAPE_KEEP_TIME = 1000;

    // TODO: convert prototypes over to an ECS system as well

    public const string ENTITY_TAG_CREATURE = "creature";

    public const string INTERACTABLE_GROUP = "interactable";

    public const string CITY_ENTITY_GROUP = "city";
    public const string NAME_LABEL_GROUP = "labeled";

    public const string PLANET_ENTITY_GROUP = "planet";
    public const string SPACE_FLEET_ENTITY_GROUP = "fleet";
    public const string SPACE_STRUCTURE_ENTITY_GROUP = "s_structure";

    /// <summary>
    ///   Group for entities that can show a progress bar above them in the GUI
    /// </summary>
    public const string PROGRESS_ENTITY_GROUP = "progress";

    public const string STRUCTURE_ENTITY_GROUP = "structure";

    public const string CITIZEN_GROUP = "citizen";

    public const string CONFIGURATION_FILE = "user://thrive_settings.json";
    public const string WORKSHOP_DATA_FILE = "user://workshop_data.json";

    public const string SAVE_FOLDER = "user://saves";
    public const string FOSSILISED_SPECIES_FOLDER = "user://fossils";
    public const string AUTO_EVO_EXPORT_FOLDER = "user://auto-evo_exports";

    public const string ACHIEVEMENTS_CONFIGURATION = "res://simulation_parameters/common/achievements.json";
    public const string ACHIEVEMENTS_PROGRESS_SAVE = "user://achievements.bin";
    public const string ACHIEVEMENTS_PROGRESS_SAVE_TEMP = "user://achievements.bin.new";

    public const string TUTORIAL_DATA_FILE = "user://tutorials.json.gz";

    public const string CACHE_FOLDER = "user://cache";
    public const string CACHE_IMAGES_FOLDER = "user://cache/img";

    public const string EXPLICIT_PATH_PREFIX = "file://";

    /// <summary>
    ///   This is used in Steam mode, so don't remove even if this shows as unused
    /// </summary>
    public const int MAX_PATH_LENGTH = 1024;

    public const string SCREENSHOT_FOLDER = "user://screenshots";

    /// <summary>
    ///   How long to wait after the latest screenshot before showing the screenshot saved notification. This delay
    ///   exists so that the notification text doesn't end up in screenshots taken in quick succession.
    /// </summary>
    public const float SCREENSHOT_NOTIFICATION_DELAY = 0.3f;

    public const float SCREENSHOT_NOTIFICATION_VISIBLE_TIME = 1.2f;

    public const string LOGS_FOLDER = "user://" + ThriveLauncherSharedConstants.LOGS_FOLDER_NAME;

    public const string JSON_DEBUG_OUTPUT_FILE = LOGS_FOLDER + "/" + JSON_DEBUG_OUTPUT_FILE_NAME;
    public const string JSON_DEBUG_OUTPUT_FILE_NAME = "json_debug.txt";

    public const string STARTUP_ATTEMPT_INFO_FILE = "user://startup_attempt.json";

    public const string LATEST_START_INFO_FILE =
        "user://" + ThriveLauncherSharedConstants.LATEST_START_INFO_FILE_NAME;

    public const string LAST_PLAYED_VERSION_FILE = "user://last_played_version.txt";

    public const string ASSETS_README = "res://assets/README.txt";
    public const string ASSETS_LICENSE_FILE = "res://assets/LICENSE.txt";
    public const string GODOT_LICENSE_FILE = "res://doc/GodotLicense.txt";
    public const string OFL_LICENSE_FILE = "res://assets/OFL.txt";
    public const string GPL_LICENSE_FILE = "res://gpl.txt";
    public const string EXTRA_THRIVE_LICENSE_FILE = "res://doc/LicenseTexts.txt";
    public const string RUNTIME_LICENSE_FILE = "res://doc/RuntimeLicenses.txt";

    public const string ASSETS_GUI_BEVEL_FOLDER = "res://assets/textures/gui/bevel";

    public const float GUI_FOCUS_GRABBER_PROCESS_INTERVAL = 0.1f;
    public const float GUI_FOCUS_SETTER_PROCESS_INTERVAL = 0.2f;

    public const string PHYSICS_DUMP_PATH = LOGS_FOLDER + "/physics_dump.bin";

    public const bool VERBOSE_SIMULATION_PARAMETER_LOADING = false;

    /// <summary>
    ///   Internal Godot name for the default audio output device
    /// </summary>
    public const string DEFAULT_AUDIO_OUTPUT_DEVICE_NAME = "Default";

    public const string OS_WINDOWS_NAME = "Windows";

    /// <summary>
    ///   This is just here to make it easier to debug saves JSON data
    /// </summary>
    public const Formatting SAVE_FORMATTING = Formatting.None;

    /// <summary>
    ///   If set to false, saving related errors are re-thrown to make debugging easier
    /// </summary>
    public const bool CATCH_SAVE_ERRORS = true;

    /// <summary>
    ///   JSON traces longer than this are not printed to the console
    /// </summary>
    public const int MAX_JSON_ERROR_LENGTH_FOR_CONSOLE = 20000;

    public const string FILE_NAME_DISALLOWED_CHARACTERS = "<>:\"/\\|?*\0";
    public const string SAVE_EXTENSION = "thrivesave";
    public const string SAVE_EXTENSION_WITH_DOT = "." + SAVE_EXTENSION;
    public const string SAVE_BACKUP_SUFFIX = ".backup" + SAVE_EXTENSION_WITH_DOT;

    public const int SAVE_LIST_SCREENSHOT_HEIGHT = 720;
    public const int SAVE_LIST_LAZY_LOAD_PADDING = 5;
    public const int FOSSILISED_PREVIEW_IMAGE_HEIGHT = 400;

    public const string FOSSIL_EXTENSION = "thrivefossil";
    public const string FOSSIL_EXTENSION_WITH_DOT = "." + FOSSIL_EXTENSION;

    /// <summary>
    ///   How long the main menu needs to be ready before game startup is considered successful
    /// </summary>
    public const float MAIN_MENU_TIME_BEFORE_STARTUP_SUCCESS = 1.25f;

    public const int KIBIBYTE = 1024;
    public const int MEBIBYTE = 1024 * KIBIBYTE;

    /// <summary>
    ///   Max bytes to allocate on the stack, any bigger data needs to allocate heap memory
    /// </summary>
    public const int MAX_STACKALLOC = 1024;

    /// <summary>
    ///   Delay for the compound row to hide when standing still and compound amount is 0.
    /// </summary>
    public const float COMPOUND_HOVER_INFO_REMOVE_DELAY = 0.5f;

    /// <summary>
    ///   Compound changes below this value are ignored while mouse world position doesn't change.
    /// </summary>
    public const float COMPOUND_HOVER_INFO_THRESHOLD = 2.5f;

    /// <summary>
    ///   Minimum amount for the very little category in the hover info.
    /// </summary>
    public const float COMPOUND_DENSITY_CATEGORY_VERY_LITTLE = 0.5f;

    /// <summary>
    ///   Minimum amount for the little category in the hover info.
    /// </summary>
    public const float COMPOUND_DENSITY_CATEGORY_LITTLE = 10.0f;

    /// <summary>
    ///   Minimum amount for some category in the hover info.
    /// </summary>
    public const float COMPOUND_DENSITY_CATEGORY_SOME = 50.0f;

    /// <summary>
    ///   Minimum amount for the fair amount category in the hover info.
    /// </summary>
    public const float COMPOUND_DENSITY_CATEGORY_FAIR_AMOUNT = 200.0f;

    /// <summary>
    ///   Minimum amount for the quite a bit category in the hover info.
    /// </summary>
    public const float COMPOUND_DENSITY_CATEGORY_QUITE_A_BIT = 800.0f;

    /// <summary>
    ///   Minimum amount for an abundance category in the hover info.
    /// </summary>
    public const float COMPOUND_DENSITY_CATEGORY_AN_ABUNDANCE = 3000.0f;

    public const int ATMOSPHERIC_COMPOUND_DISPLAY_DECIMALS = 2;
    public const int PATCH_CONDITIONS_COMPOUND_DISPLAY_DECIMALS = 2;
    public const int DETAILED_PATCH_CONDITIONS_COMPOUND_DISPLAY_DECIMALS = 3;

    public const float COMPOUND_BAR_VALUE_ANIMATION_TIME = 0.10f;

    /// <summary>
    ///   How much a compound bar's fill fraction (range 0-1) needs to change before the visual bar is updated. This
    ///   is to avoid creating new tweens each frame for changes that are too small to be visible.
    /// </summary>
    public const float COMPOUND_BAR_MIN_VISIBLE_FILL_CHANGE = 0.001f;

    public const float COMPOUND_BAR_COMPACT_WIDTH = 64;
    public const float COMPOUND_BAR_NORMAL_WIDTH = 220;
    public const float COMPOUND_BAR_NARROW_COMPACT_WIDTH = 73;
    public const float COMPOUND_BAR_NARROW_NORMAL_WIDTH = 162;

    public const float PHOTO_STUDIO_CAMERA_FOV = 70;
    public const float PHOTO_STUDIO_CAMERA_HALF_ANGLE = PHOTO_STUDIO_CAMERA_FOV / 2.0f;
    public const float PHOTO_STUDIO_CELL_RADIUS_MULTIPLIER = 1.1f;

    public const int PHOTO_STUDIO_DEFAULT_RESOLUTION = 600;

    public const int RESOURCE_LOAD_TARGET_MIN_FPS = 60;
    public const float RESOURCE_TIME_BUDGET_PER_FRAME = 1.0f / RESOURCE_LOAD_TARGET_MIN_FPS;
    public const bool TRACK_ACTUAL_RESOURCE_LOAD_TIMES = false;
    public const bool REPORT_ALL_LOAD_TIMES = false;
    public const float REPORT_LOAD_TIMES_OF_BY = 0.100f;

    public const int GALLERY_THUMBNAIL_MAX_WIDTH = 500;

    /// <summary>
    ///   Regex for species name validation.
    /// </summary>
    public const string SPECIES_NAME_REGEX = "^(?<genus>[a-zA-Z0-9]+) (?<epithet>[a-zA-Z0-9]+)$";

    public const string MOD_INFO_FILE_NAME = "thrive_mod.json";

    public const int MEMBRANE_RENDER_PRIORITY = 20;

    /// <summary>
    ///   Minimum hex distance before the same render priority.
    /// </summary>
    public const int HEX_RENDER_PRIORITY_DISTANCE = 4;

    public const int HEX_MAX_RENDER_PRIORITY = HEX_RENDER_PRIORITY_DISTANCE * HEX_RENDER_PRIORITY_DISTANCE;

    /// <summary>
    ///   How many endosymbionts in total prokaryotes can have
    /// </summary>
    public const int ENDOSYMBIOSIS_MAX_FOR_PROKARYOTE = 1;

    /// <summary>
    ///   How many times a target species needs to be engulfed for it to be completed (in the base case, this is
    ///   lowered with more organelle instances)
    /// </summary>
    public const int ENDOSYMBIOSIS_COST_BASE = 5;

    public const int ENDOSYMBIOSIS_COST_REDUCTION_PER_ORGANELLE = 1;

    public const int ENDOSYMBIOSIS_COST_MIN = 2;

    /// <summary>
    ///   If the membrane scene is updated this should be updated as well
    /// </summary>
    public const int MICROBE_DEFAULT_RENDER_PRIORITY = 18;

    public const float COLOUR_PICKER_PICK_INTERVAL = 0.2f;

    public const float DEFAULT_MICROBE_DISTORTION_STRENGHT = 0.6f;

    // Min/max values for each customizable difficulty option
    public const float MIN_MP_MULTIPLIER = 0.2f;
    public const float MAX_MP_MULTIPLIER = 2;
    public const float MIN_AI_MUTATION_RATE = 0.7f;
    public const float MAX_AI_MUTATION_RATE = 3;
    public const float MIN_COMPOUND_DENSITY = 0.2f;
    public const float MAX_COMPOUND_DENSITY = 2;

    /// <summary>
    ///   Do not set below 1 as that *gives* population when it should be lost
    /// </summary>
    public const float MIN_PLAYER_DEATH_POPULATION_PENALTY = 1;

    public const float MAX_PLAYER_DEATH_POPULATION_PENALTY = 5;

    public const float MIN_GLUCOSE_DECAY = 0.3f;
    public const float MAX_GLUCOSE_DECAY = 0.95f;
    public const float MIN_ENERGYCOST_MULTIPLIER = 0.2f;
    public const float MAX_ENERGYCOST_MULTIPLIER = 2;
    public const float MIN_SIZE_COST_MULTIPLIER = 0.1f;
    public const float MAX_SIZE_COST_MULTIPLIER = 1.5f;
    public const float MIN_AUTO_EVO_STRENGTH_MULTIPLIER = 0.01f;
    public const float MAX_AUTO_EVO_STRENGTH_MULTIPLIER = 1.0f;

    // Min/max values for each customizable planet generation option
    public const int TEMPERATURE_COLD_MIN = -4;
    public const int TEMPERATURE_COLD_MAX = 1;
    public const int TEMPERATURE_TEMPERATE_MIN = -2;
    public const int TEMPERATURE_TEMPERATE_MAX = 2;
    public const int TEMPERATURE_WARM_MIN = 0;
    public const int TEMPERATURE_WARM_MAX = 6;

    public const float COMPOUND_LEVEL_VERY_LOW_MIN = 0.3f;
    public const float COMPOUND_LEVEL_VERY_LOW_MAX = 0.5f;
    public const float COMPOUND_LEVEL_LOW_MIN = 0.7f;
    public const float COMPOUND_LEVEL_LOW_MAX = 0.8f;
    public const float COMPOUND_LEVEL_AVERAGE_MIN = 0.9f;
    public const float COMPOUND_LEVEL_AVERAGE_MAX = 1.1f;
    public const float COMPOUND_LEVEL_HIGH_MIN = 1.1f;
    public const float COMPOUND_LEVEL_HIGH_MAX = 1.2f;
    public const float COMPOUND_LEVEL_VERY_HIGH_MIN = 1.3f;
    public const float COMPOUND_LEVEL_VERY_HIGH_MAX = 1.5f;

    public const float CURRENT_MAP_PATCH_INDICATOR_HALF_BLINK_INTERVAL = 0.5f;

    // Constants for the procedural patch map
    public const float PATCH_NODE_RECT_LENGTH = 80.0f;
    public const float PATCH_AND_REGION_MARGIN = 14.0f;
    public const float PATCH_REGION_CONNECTION_LINE_WIDTH = 4.0f;
    public const float PATCH_REGION_BORDER_WIDTH = 6.0f;
    public const float PATCH_REGION_MARGIN = 5.0f;
    public const int PATCH_GENERATION_MAX_RETRIES = 100;
    public const float PATCH_LIFE_INDICATOR_RADIUS_BASE = 40.0f;
    public const float PATCH_LIFE_INDICATOR_RADIUS_SCALE = 30.0f;
    public const float INDICATORS_NUMBER_PER_POPULATION_SQUARED = 0.2f;
    public const float MULTICELLULAR_LIFE_INDICATOR_MODIFIER = 5.0f;

    public const float PATCH_GENERATION_CHANCE_BANANA_BIOME = 0.03f;

    public const float TOLERANCE_DISPLAY_BOUND_HEIGHT = 15.0f;
    public const float TOLERANCE_DISPLAY_MIDDLE_HEIGHT = 6.0f;
    public const float TOLERANCE_DISPLAY_MARKER_WIDTH = 2.0f;
    public const float TOLERANCE_DISPLAY_MAIN_LINE_WIDTH = 4.0f;
    public const float TOLERANCE_DISPLAY_CONNECTOR_BEND_Y_OFFSET = 1.5f;

    /// <summary>
    ///   The vertical distance in pixels from the top of each <see cref="ToleranceRangeDisplay"/> to the center of
    ///   the grabber of the related slider.
    /// </summary>
    public const float TOLERANCE_DISPLAY_SLIDER_GRABBER_Y_OFFSET = 28.0f;

    /// <summary>
    ///   Temperature flexibility value at which you can get the maximum bonus.
    ///   Should be equal to the minimum value of
    ///   <see cref="TolerancesEditorSubComponent.temperatureToleranceRangeSlider"/>.
    /// </summary>
    public const float TOLERANCE_PERFECT_THRESHOLD_TEMPERATURE = 2;

    /// <summary>
    ///   Maximum temperature flexibility value.
    ///   Should be equal to the maximum value of
    ///   <see cref="TolerancesEditorSubComponent.temperatureToleranceRangeSlider"/>.
    /// </summary>
    public const float TOLERANCE_MAXIMUM_TEMPERATURE_RANGE = 15;

    public const float TOLERANCE_INITIAL_TEMPERATURE_RANGE = 10;
    public const float TOLERANCE_MAXIMUM_SURVIVABLE_TEMPERATURE_DIFFERENCE = 10;
    public const float TOLERANCE_PERFECT_TEMPERATURE_SCORE = 0.1f;

    public const float TOLERANCE_MAXIMUM_SURVIVABLE_PRESSURE_DIFFERENCE = 15000000;
    public const float TOLERANCE_PERFECT_PRESSURE_SCORE = 0.1f;

    /// <summary>
    ///   Maximum pressure.
    ///   Should be equal to the maximum value of <see cref="TolerancesEditorSubComponent.pressureSlider"/>.
    /// </summary>
    public const float TOLERANCE_PRESSURE_MAX = 80000000;

    /// <summary>
    ///   Pressure flexibility value at which you can get the maximum bonus.
    ///   Should be equal to the minimum value of
    ///   <see cref="TolerancesEditorSubComponent.pressureToleranceRangeSlider"/>.
    /// </summary>
    public const float TOLERANCE_PERFECT_THRESHOLD_PRESSURE = 3000000;

    /// <summary>
    ///   Maximum pressure flexibility value.
    ///   Should be equal to the maximum value of
    ///   <see cref="TolerancesEditorSubComponent.pressureToleranceRangeSlider"/>.
    /// </summary>
    public const float TOLERANCE_MAXIMUM_PRESSURE_RANGE = 25000000;

    public const float TOLERANCE_INITIAL_PRESSURE_RANGE = 15000000;

    // These values must be the same as in the editor
    public const float TOLERANCE_OXYGEN_RANGE_MAX = 0.2f;
    public const float TOLERANCE_OXYGEN_STEP = 0.01f;
    public const float TOLERANCE_UV_RANGE_MAX = 0.2f;
    public const float TOLERANCE_UV_STEP = 0.01f;

    /// <summary>
    ///   UV effects only appear once this amount of UV is in a patch
    /// </summary>
    public const float TOLERANCE_UV_APPLY_AFTER = 0.01f;

    public const float TOLERANCE_UV_DEFAULT_VALUE = 1.0f;
    public const float TOLERANCE_UV_HEX_DEBUFF = 0.02f;

    public const float TOLERANCE_OXYGEN_APPLY_AFTER = 0.01f;

    // How much it costs to edit various tolerances in the editor
    public const float TOLERANCE_CHANGE_MP_PER_TEMPERATURE = 1.0f;
    public const float TOLERANCE_CHANGE_MP_PER_TEMPERATURE_INVERTED = 1.0f / TOLERANCE_CHANGE_MP_PER_TEMPERATURE;
    public const float TOLERANCE_CHANGE_MP_PER_TEMPERATURE_TOLERANCE = 4.0f;

    public const float TOLERANCE_CHANGE_MP_PER_TEMPERATURE_TOLERANCE_INVERTED = 1.0f
        / TOLERANCE_CHANGE_MP_PER_TEMPERATURE_TOLERANCE;

    public const float TOLERANCE_CHANGE_MP_PER_OXYGEN = 150.0f;
    public const float TOLERANCE_CHANGE_MP_PER_OXYGEN_INVERTED = 1.0f / TOLERANCE_CHANGE_MP_PER_OXYGEN;

    public const float TOLERANCE_CHANGE_MP_PER_UV = 100.0f;

    public const float TOLERANCE_CHANGE_MP_PER_UV_INVERTED = 1.0f
        / TOLERANCE_CHANGE_MP_PER_UV;

    /// <summary>
    ///   As pressure values are massive, this is a double to get reasonable MP costs
    /// </summary>
    public const double TOLERANCE_CHANGE_MP_PER_PRESSURE_MINIMUM = 0.000002;

    public const double TOLERANCE_CHANGE_MP_PER_PRESSURE_TOLERANCE = 0.00001;

    // Environmental tolerance debuff / buff tweak variables
    public const float TOLERANCE_TEMPERATURE_SPEED_MODIFIER_MIN = 0.8f;
    public const float TOLERANCE_TEMPERATURE_OSMOREGULATION_MAX = 1.2f;
    public const float TOLERANCE_TEMPERATURE_HEALTH_MIN = 0.8f;
    public const float TOLERANCE_TEMPERATURE_SPEED_BUFF_MAX = 0.1f;

    public const float TOLERANCE_PRESSURE_SPEED_MODIFIER_MIN = 0.8f;
    public const float TOLERANCE_PRESSURE_OSMOREGULATION_MAX = 1.1f;
    public const float TOLERANCE_PRESSURE_HEALTH_MIN = 0.5f;
    public const float TOLERANCE_PRESSURE_HEALTH_BUFF_MAX = 0.2f;

    public const float TOLERANCE_OXYGEN_HEALTH_MIN = 0.5f;
    public const float TOLERANCE_OXYGEN_SPEED_MODIFIER_MAX = 0.8f;
    public const float TOLERANCE_OXYGEN_OSMOREGULATION_MODIFIER = 1.0f;
    public const float TOLERANCE_OXYGEN_OSMOREGULATION_COST_MAX = 0.3f;

    public const float TOLERANCE_UV_HEALTH_MIN = 0.5f;
    public const float TOLERANCE_UV_SPEED_MODIFIER_MAX = 0.8f;
    public const float TOLERANCE_UV_OSMOREGULATION_MODIFIER = 1.0f;
    public const float TOLERANCE_UV_OSMOREGULATION_COST_MAX = 0.3f;

    /// <summary>
    ///   This is an additional modifier on top of the averaging effect applied to make the values less extreme.
    /// </summary>
    public const float TOLERANCE_ORGANELLE_EFFECT_MULTIPLIER_IN_MULTICELLULAR = 1.0f;

    /// <summary>
    ///   If set to true, then physics debug draw gets enabled when the game starts
    /// </summary>
    public const bool AUTOMATICALLY_TURN_ON_PHYSICS_DEBUG_DRAW = false;

    public const int CREATURE_MESH_RESOLUTION = 3;

    /// <summary>
    ///   Extra time passed to <see cref="HUDMessages"/> when exiting the editor. Needs to be close to (or higher)
    ///   than the long message time as defined in <see cref="HUDMessages.TimeToFadeFromDuration"/>
    /// </summary>
    public const float HUD_MESSAGES_EXTRA_ELAPSE_TIME_FROM_EDITOR = 11.2f;

    public const float SOCIETY_STAGE_ENTER_ANIMATION_DURATION = 15;

    public const float SOCIETY_STAGE_BUILDING_PROCESS_INTERVAL = 0.05f;

    public const float SOCIETY_STAGE_CITIZEN_PROCESS_INTERVAL = 0.05f;

    public const float SOCIETY_STAGE_CITIZEN_SPAWN_INTERVAL = 5.0f;

    public const float SOCIETY_STAGE_RESEARCH_PROGRESS_INTERVAL = 1.0f;

    public const float SOCIETY_CAMERA_ZOOM_INDUSTRIAL_EQUIVALENT = INDUSTRIAL_STAGE_SIZE_MULTIPLIER;

    /// <summary>
    ///   Scale of the world in industrial stage compared to the society stage
    /// </summary>
    public const float INDUSTRIAL_STAGE_SIZE_MULTIPLIER = 5.0f;

    public const float INDUSTRIAL_STAGE_CITY_PROCESS_INTERVAL = 0.1f;

    public const float CITY_SCREEN_UPDATE_INTERVAL = 0.1f;

    public const int CITY_MAX_BUILD_QUEUE_LENGTH = 10;

    public const int CITY_MAX_GARRISONED_UNITS = 10;

    public const float SPACE_TO_INDUSTRIAL_SCALE_FACTOR = 0.1f;

    public const float INDUSTRIAL_TO_SPACE_CAMERA_PAN_DURATION = 2.5f;

    public const float INDUSTRIAL_TO_SPACE_CAMERA_ROCKET_FOLLOW_START = 12;
    public const float INDUSTRIAL_TO_SPACE_CAMERA_ROCKET_FOLLOW_SPEED = 0.1f;
    public const float INDUSTRIAL_TO_SPACE_CAMERA_MIN_HEIGHT_MULTIPLIER = 0.6f;
    public const float INDUSTRIAL_TO_SPACE_CAMERA_ZOOM_SPEED = 0.6f;
    public const float INDUSTRIAL_TO_SPACE_FADE_DURATION = 4;

    public const float INDUSTRIAL_TO_SPACE_ROCKET_ACCELERATION = 0.009f;

    public const float INDUSTRIAL_TO_SPACE_END_ROCKET_HEIGHT = 400;

    public const float PLANET_SCREEN_UPDATE_INTERVAL = 0.1f;
    public const float UNIT_SCREEN_UPDATE_INTERVAL = 0.05f;

    public const float SPACE_STAGE_PLANET_PROCESS_INTERVAL = 0.1f;

    /// <summary>
    ///   How often (in game time) a planet can gain one population member when it has enough food
    /// </summary>
    public const float SPACE_STAGE_PLANET_POPULATION_GROWTH_INTERVAL = 0.1f;

    public const float SPACE_STAGE_STRUCTURE_PROCESS_INTERVAL = 0.1f;

    public const float SPACE_FLEET_MODEL_SCALE = 0.1f;

    public const float SPACE_INITIAL_ANIMATION_MIN_ZOOM_SCALE = 0.3f;
    public const float SPACE_INITIAL_ANIMATION_ZOOM_SPEED = 0.08f;

    public const float SPACE_ASCEND_ANIMATION_MIN_ZOOM_SCALE = 0.2f;
    public const float SPACE_ASCEND_ANIMATION_DURATION = 2.5f;
    public const float SPACE_ASCEND_ANIMATION_ZOOM_SPEED = 0.5f;
    public const float SPACE_ASCEND_SCREEN_FADE = 0.8f;

    public const float SPACE_FLEET_SELECTION_RADIUS = 1.7f;

    /// <summary>
    ///   Names like "Pangonia Primus" are cool, so we use those until it makes more sense to switch to roman numerals
    /// </summary>
    public const int NAMING_SWITCH_TO_ROMAN_NUMERALS_AFTER = 10;

    /// <summary>
    ///   How many pixels the cursor needs to be from a screen edge to activate edge panning
    /// </summary>
    public const int EDGE_PAN_PIXEL_THRESHOLD = 4;

    public const ControllerType DEFAULT_CONTROLLER_TYPE = ControllerType.XboxSeriesX;
    public const float MINIMUM_DELAY_BETWEEN_INPUT_TYPE_CHANGE = 0.3f;

    // If we update our Godot project base resolution, these *may* need to be adjusted for mouse input to feel the same
    public const float BASE_VERTICAL_RESOLUTION_FOR_INPUT = 720;
    public const float BASE_HORIZONTAL_RESOLUTION_FOR_INPUT = 1280;

    public const float MOUSE_INPUT_SENSITIVITY_STEP = 0.0001f;
    public const float CONTROLLER_INPUT_SENSITIVITY_STEP = 0.04f;

    public const float CONTROLLER_AXIS_REBIND_REQUIRED_STRENGTH = 0.5f;

    /// <summary>
    ///   Used to allow bindings like CTRL+A to happen while also allowing CTRL to be bound by itself if no further
    ///   keys are pressed for this amount of time.
    /// </summary>
    public const float MODIFIER_KEY_REBIND_DELAY = 0.5f;

    public const float CONTROLLER_DEFAULT_DEADZONE = 0.2f;

    /// <summary>
    ///   Configures a fraction of extra margin that is added on top of a calibrated deadzone
    /// </summary>
    public const float CONTROLLER_DEADZONE_CALIBRATION_MARGIN = 0.1f;

    /// <summary>
    ///   Constant value added to the calibration value to make the deadzones not as tight, especially at low values
    /// </summary>
    public const float CONTROLLER_DEADZONE_CALIBRATION_MARGIN_CONSTANT = 0.007f;

    public const int FORCE_CLOSE_AFTER_TRIES = 3;

    /// <summary>
    ///   Controls whether benchmarks start off showing the hardware info, or only after some results are generated
    /// </summary>
    public const bool BENCHMARKS_SHOW_HARDWARE_INFO_IMMEDIATELY = true;

    public const int MAX_NEWS_FEED_ITEMS_TO_SHOW = 15;
    public const int MAX_NEWS_FEED_ITEM_LENGTH = 1000;

    public const string CLICKABLE_TEXT_BBCODE = "[color=#3796e1]";
    public const string CLICKABLE_TEXT_BBCODE_END = "[/color]";

    public const string CONDITION_GREEN_COLOUR = "#70f423";
    public const string CONDITION_RED_COLOUR = "#ff4d4d";

    public const ulong ACHIEVEMENT_DATA_VALUE = 7484237571489941;
    public const bool IGNORE_CHEATS_FOR_ACHIEVEMENTS_IN_DEBUG = false;

    /// <summary>
    ///   Also see <see cref="AUTO_EVO_BASE_DIGESTION_SCORE"/>
    /// </summary>
    public static readonly Dictionary<string, float> AutoEvoLysosomeEnzymesScores = new()
    {
        [LIPASE_ENZYME] = 3,
        [CHITINASE_ENZYME] = 4.5f,
        [CELLULASE_ENZYME] = 4.5f,
    };

    /// <summary>
    ///   The duration for which a save is considered recently performed.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Not a const because TimeSpan is not a primitive.
    ///   </para>
    /// </remarks>
    public static readonly TimeSpan RecentSaveTime = TimeSpan.FromSeconds(15);

    /// <summary>
    ///   Colour of the custom focus highlight elements. Should be the same as what it set in the Thrive theme
    /// </summary>
    public static readonly Color CustomFocusDrawerColour = new("#00bfb6");

    /// <summary>
    ///   Locations mods are searched in. The last location is considered to be the user openable and editable folder
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     These must be preprocessed with GlobalizePath as otherwise relative paths will break when the first mod
    ///     .pck file is loaded.
    ///     TODO: might be nice to move to some other place as this got pretty long and complicated due to pck loading
    ///     messing with the current working directory.
    ///   </para>
    /// </remarks>
    public static readonly IReadOnlyList<string> ModLocations = new[]
    {
        Engine.IsEditorHint() ?
            ProjectSettings.GlobalizePath("res://mods") :
            Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ??
                throw new InvalidOperationException("no current executable path"), "mods"),
        "user://mods",
    };

    // Regex expressions to categorize different file types.
    public static readonly Regex BackupRegex = new(@"^.*\.backup\." + SAVE_EXTENSION + "$");
    public static readonly Regex AutoSaveRegex = new(@"^auto_save_\d+\." + SAVE_EXTENSION + "$");
    public static readonly Regex QuickSaveRegex = new(@"^quick_save_\d+\." + SAVE_EXTENSION + "$");

    /// <summary>
    ///   When any action is triggered matching any of these, input method change is prevented.
    ///   This is used to allow taking screenshots with the keyboard while playing with a controller, for example.
    /// </summary>
    public static readonly IReadOnlyCollection<string> ActionsThatDoNotChangeInputMethod = new[]
    {
        "screenshot",
        "toggle_FPS",
    };

    public static readonly Uri MainSiteFeedURL = new("https://thrivefeeds.b-cdn.net/feed.rss");

    public static readonly Regex NewsFeedRegexDeleteContent =
        new(@"\s*The\spost\s*.*appeared\sfirst\son.*Revolutionary\sGames\sStudio.*$");

    // Following is a hacky way to ensure some conditions apply on the constants defined here.
    // When the constants don't follow a set of conditions a warning is raised, which CI treats as an error.
    // Or maybe it raises an actual error. Anyway this seems good enough for now to do some stuff

#pragma warning disable CA1823 // unused fields

    // ReSharper disable UnreachableCode HeuristicUnreachableCode
    private const uint MinimumMovePopIsHigherThanMinimumViable =
        AUTO_EVO_MINIMUM_MOVE_POPULATION * AUTO_EVO_MINIMUM_MOVE_POPULATION_FRACTION >=
        AUTO_EVO_MINIMUM_VIABLE_POPULATION ?
            0 :
            -42;

    private const uint MinimumRunnableProcessFractionIsAboveEpsilon =
        (MINIMUM_RUNNABLE_PROCESS_FRACTION > MathUtils.EPSILON) ? 0 : -42;

    private const uint FreeCompoundAmountIsLessThanUsePerSecond =
        (MICROBE_REPRODUCTION_FREE_COMPOUNDS < MICROBE_REPRODUCTION_MAX_COMPOUND_USE) ? 0 : -42;

    private const uint ReproductionTutorialDelaysAreSensible =
        (MICROBE_REPRODUCTION_TUTORIAL_DELAY + 1 < MICROBE_EDITOR_BUTTON_TUTORIAL_DELAY) ? 0 : -42;

    private const uint PlayerMaxDyingTimeIsOverDeathAnimationLength =
        (1 / MEMBRANE_DISSOLVE_SPEED * 2 <= MAX_PLAYER_DYING_TIME) ? 0 : -42;

    private const uint FurtherSwarmReductionIsHigherThanSmallReduction =
        (FURTHER_REDUCE_BACTERIAL_SWARM_AFTER_HEX_COUNT > REDUCE_BACTERIAL_SWARM_AFTER_HEX_COUNT) ? 0 : -42;

    // Needed to be true by InputManager
    private const uint GodotJoystickAxesStartAtZero = (JoyAxis.LeftX == 0) ? 0 : -42;

    // ReSharper restore UnreachableCode HeuristicUnreachableCode
#pragma warning restore CA1823

    private const string VERSION_HASH_SUFFIX_REGEX = @"\+[0-9a-f]+$";

    private static readonly Lazy<string> GameVersion = new(FetchVersion);

    private static readonly Lazy<string> GameVersionSimple = new(FetchVersionWithoutHashSuffix);

    private static readonly Lazy<string?> VersionCommitInternal = new(FetchVersionJustCommit);

    /// <summary>
    ///   Game version
    /// </summary>
    public static string Version => GameVersionSimple.Value;

    /// <summary>
    ///   Game version including all suffixes like current commit
    /// </summary>
    public static string VersionFull => GameVersion.Value;

    /// <summary>
    ///   Just the commit hash part of the <see cref="VersionFull"/>
    /// </summary>
    public static string? VersionCommit => VersionCommitInternal.Value;

    public static string UserFolderAsNativePath => OS.GetUserDataDir().Replace('\\', '/');

    private static string FetchVersion()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            var version = assembly.GetName().Version ?? throw new Exception("Version missing from assembly");
            var versionSuffix =
                (AssemblyInformationalVersionAttribute[])assembly.GetCustomAttributes(
                    typeof(AssemblyInformationalVersionAttribute), false);

            var versionStr = version.ToString();

            string versionSuffixStr;

            if (versionSuffix.Length > 0)
            {
                // If there is no informational version, it equals the same as the version itself, so needs to be
                // skipped in that case
                if (!versionSuffix[0].InformationalVersion.StartsWith(versionStr))
                {
                    versionSuffixStr = versionSuffix[0].InformationalVersion;
                }
                else
                {
                    versionSuffixStr = string.Empty;
                }
            }
            else
            {
                versionSuffixStr = string.Empty;
            }

            return $"{version}" + versionSuffixStr;
        }
        catch (Exception error)
        {
            GD.Print("Error getting version: ", error);
            return "error (" + error.GetType().Name + ")";
        }
    }

    private static string FetchVersionWithoutHashSuffix()
    {
        var suffixRegex = new Regex(VERSION_HASH_SUFFIX_REGEX);

        return suffixRegex.Replace(VersionFull, string.Empty);
    }

    private static string? FetchVersionJustCommit()
    {
        var suffixRegex = new Regex(VERSION_HASH_SUFFIX_REGEX);

        // TODO: apparently this just stopped working at some point (the hash suffix is now gone)
        var match = suffixRegex.Match(VersionFull);

        if (!match.Success)
        {
            GD.PrintErr("Version doesn't include commit hash");
            return null;
        }

        return match.Value.TrimStart('+');
    }
}
