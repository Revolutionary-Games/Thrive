using System;
using System.ComponentModel;
using SharedBase.Archive;
using Xoshiro.PRNG64;

/// <summary>
///   Player-configurable options for creating the game world
/// </summary>
public class WorldGenerationSettings : IArchivable
{
    public const ushort SERIALIZATION_VERSION = 5;

    public WorldGenerationSettings()
    {
        // Default to normal difficulty unless otherwise specified
        Difficulty = SimulationParameters.Instance.GetDifficultyPreset("normal");

        var defaultDayNight = SimulationParameters.Instance.GetDayNightCycleConfiguration();

        HoursPerDay = defaultDayNight.HoursPerDay;
        DaytimeFraction = defaultDayNight.DaytimeFraction;
    }

    // Archive constructor
    private WorldGenerationSettings(IDifficulty difficulty)
    {
        Difficulty = difficulty;
    }

    /// <summary>
    ///   Represents possible origins of life.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Do not reorder, remove, or change values without updating the OptionButton in corresponding scene files.
    ///     The GUI depends on these specific enum values and their order for correct mapping.
    ///     Also, saving uses these exact values, so you should not change the underlying values.
    ///   </para>
    /// </remarks>
    public enum LifeOrigin
    {
        [Description("LIFE_ORIGIN_VENTS")]
        Vent = 0,

        [Description("LIFE_ORIGIN_POND")]
        Pond = 1,

        [Description("LIFE_ORIGIN_PANSPERMIA")]
        Panspermia = 2,
    }

    /// <summary>
    ///   The possible world sizes used in Planet customization
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     If changing the WorldSizeEnum members, always synchronize with the
    ///     explicit values in the WorldSize OptionButton
    ///   </para>
    /// </remarks>
    public enum WorldSizeEnum
    {
        [Description("WORLD_SIZE_SMALL")]
        Small = 0,

        [Description("WORLD_SIZE_MEDIUM")]
        Medium = 1,

        [Description("WORLD_SIZE_LARGE")]
        Large = 2,
    }

    /// <summary>
    ///   The possible temperature settings for the planet
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Do not reorder, remove, or change values without updating the OptionButton in corresponding scene files.
    ///     The GUI depends on these specific enum values and their order for correct mapping.
    ///   </para>
    /// </remarks>
    public enum WorldTemperatureEnum
    {
        [Description("WORLD_TEMPERATURE_COLD")]
        Cold = 0,

        [Description("WORLD_TEMPERATURE_TEMPERATE")]
        Temperate = 1,

        [Description("WORLD_TEMPERATURE_WARM")]
        Warm = 2,
    }

    /// <summary>
    ///   The possible sea level options for the planet
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Do not reorder, remove, or change values without updating the OptionButton in corresponding scene files.
    ///     The GUI depends on these specific enum values and their order for correct mapping.
    ///   </para>
    /// </remarks>
    public enum WorldOceanicCoverageEnum
    {
        [Description("WORLD_OCEANIC_COVERAGE_SMALL")]
        Small = 0,

        [Description("WORLD_OCEANIC_COVERAGE_MEDIUM")]
        Medium = 1,

        [Description("WORLD_OCEANIC_COVERAGE_LARGE")]
        Large = 2,
    }

    /// <summary>
    ///   The geological activity levels of the planet
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Do not reorder, remove, or change values without updating the OptionButton in corresponding scene files.
    ///     The GUI depends on these specific enum values and their order for correct mapping.
    ///   </para>
    /// </remarks>
    public enum GeologicalActivityEnum
    {
        [Description("GEOLOGICAL_ACTIVITY_DORMANT")]
        Dormant = 0,

        [Description("GEOLOGICAL_ACTIVITY_AVERAGE")]
        Average = 1,

        [Description("GEOLOGICAL_ACTIVITY_ACTIVE")]
        Active = 2,
    }

    /// <summary>
    ///   The possible climate instability settings for the planet
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Do not reorder, remove, or change values without updating the OptionButton in corresponding scene files.
    ///     The GUI depends on these specific enum values and their order for correct mapping.
    ///   </para>
    /// </remarks>
    public enum ClimateInstabilityEnum
    {
        [Description("CLIMATE_STABILITY_STABLE")]
        Low = 0,

        [Description("CLIMATE_STABILITY_AVERAGE")]
        Medium = 1,

        [Description("CLIMATE_STABILITY_UNSTABLE")]
        High = 2,
    }

    /// <summary>
    ///   The possible compound levels settings for the planet
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Do not reorder, remove, or change values without updating the OptionButton in corresponding scene files.
    ///     The GUI depends on these specific enum values and their order for correct mapping.
    ///   </para>
    /// </remarks>
    public enum CompoundLevel
    {
        [Description("COMPOUND_LEVEL_NONE")]
        None = 0,

        [Description("COMPOUND_LEVEL_VERY_LOW")]
        VeryLow = 1,

        [Description("COMPOUND_LEVEL_LOW")]
        Low = 2,

        [Description("COMPOUND_LEVEL_AVERAGE")]
        Average = 3,

        [Description("COMPOUND_LEVEL_HIGH")]
        High = 4,

        [Description("COMPOUND_LEVEL_VERY_HIGH")]
        VeryHigh = 5,
    }

    /// <summary>
    ///   How much compound level options affect events' compound production. E.g. if a compound level option is set to
    ///   zero, <see cref="CompoundOptionsEffectOnEvents.Full"/> would mean that events wouldn't produce this compound.
    /// </summary>
    public enum CompoundOptionsEffectOnEvents
    {
        [Description("COMPOUND_LEVEL_OPTION_EFFECT_ON_EVENTS_NONE")]
        None = 0,

        [Description("COMPOUND_LEVEL_OPTION_EFFECT_ON_EVENTS_MEDIUM")]
        Medium = 1,

        [Description("COMPOUND_LEVEL_OPTION_EFFECT_ON_EVENTS_FULL")]
        Full = 2,
    }

    /// <summary>
    ///   Whether this game is restricted to only LAWK parts and abilities
    /// </summary>
    public bool LAWK { get; set; }

    /// <summary>
    ///   Whether experimental features are enabled this game
    /// </summary>
    public bool ExperimentalFeatures { get; set; }

    /// <summary>
    ///   Chosen difficulty for this game
    /// </summary>
    public IDifficulty Difficulty { get; set; }

    /// <summary>
    ///   Origin of life (starting location) on this planet
    /// </summary>
    public LifeOrigin Origin { get; set; } = LifeOrigin.Vent;

    /// <summary>
    ///   Random seed for generating this game's planet
    /// </summary>
    public long Seed { get; set; } = new XoShiRo256starstar().Next64();

    /// <summary>
    ///   Size of World
    /// </summary>
    public WorldSizeEnum WorldSize { get; set; } = WorldSizeEnum.Medium;

    /// <summary>
    ///   Temperature of World
    /// </summary>
    public WorldTemperatureEnum WorldTemperature { get; set; } = WorldTemperatureEnum.Temperate;

    /// <summary>
    ///   Sea level of World
    /// </summary>
    public WorldOceanicCoverageEnum WorldOceanicCoverage { get; set; } = WorldOceanicCoverageEnum.Medium;

    /// <summary>
    ///   Geological activity of World
    /// </summary>
    public GeologicalActivityEnum GeologicalActivity { get; set; } = GeologicalActivityEnum.Average;

    /// <summary>
    ///   Climate instability of World
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     This value should not be changed as it might break world restoring from global glaciation event
    ///     <see cref="GlobalGlaciationEvent"/>. If it needs to be changed then the way the world is restored
    ///     needs to be changed as well.
    ///   </para>
    /// </remarks>
    public ClimateInstabilityEnum ClimateInstability { get; set; } = ClimateInstabilityEnum.Medium;

    public CompoundLevel HydrogenSulfideLevel { get; set; } = CompoundLevel.Average;

    public CompoundLevel GlucoseLevel { get; set; } = CompoundLevel.Average;

    public CompoundLevel IronLevel { get; set; } = CompoundLevel.Average;

    public CompoundLevel AmmoniaLevel { get; set; } = CompoundLevel.Average;

    public CompoundLevel PhosphatesLevel { get; set; } = CompoundLevel.Average;

    public CompoundLevel RadiationLevel { get; set; } = CompoundLevel.Average;

    public CompoundOptionsEffectOnEvents CompoundLevelEffect { get; set; } = CompoundOptionsEffectOnEvents.Full;

    // The following are helper proxies to the values from the difficulty
    public float MPMultiplier => Difficulty.MPMultiplier;
    public float AIMutationMultiplier => Difficulty.AIMutationMultiplier;
    public float CompoundDensity => Difficulty.CompoundDensity;
    public float PlayerDeathPopulationPenalty => Difficulty.PlayerDeathPopulationPenalty;
    public float GlucoseDecay => Difficulty.GlucoseDecay;
    public float EnergyCostMultiplier => Difficulty.EnergyCostMultiplier;

    /// <summary>
    ///   Size related cost multiplier. This applies to all species, but AI species should use
    ///   <see cref="AISizeCostMultiplier"/> (or <see cref="GetSizeCostMultiplier"/>) to allow differentiating them in
    ///   the future.
    /// </summary>
    public float SizeCostMultiplier => Difficulty.SizeCostMultiplier;

    /// <summary>
    ///   Size cost multiplier for non-player species. For now this is the same as <see cref="SizeCostMultiplier"/>
    ///   as auto-evo can't make effective species similar to the player if the costs differ, but this exists so
    ///   that a separate AI value is easy to add if needed.
    /// </summary>
    public float AISizeCostMultiplier => SizeCostMultiplier;

    /// <summary>
    ///   Fraction of a toxin type's effects resisted per organelle producing that same toxin type
    /// </summary>
    public float ToxinResistancePerOrganelle => Difficulty.ToxinResistancePerOrganelle;

    public float PlayerAutoEvoStrength => Difficulty.PlayerAutoEvoStrength;
    public FogOfWarMode FogOfWarMode => Difficulty.FogOfWarMode;
    public bool FreeGlucoseCloud => Difficulty.FreeGlucoseCloud;
    public bool SwitchSpeciesOnExtinction => Difficulty.SwitchSpeciesOnExtinction;
    public bool LimitReproductionCompoundUseSpeed => Difficulty.LimitGrowthRate;

    /// <summary>
    ///   Whether the day/night cycle in this game is enabled
    /// </summary>
    public bool DayNightCycleEnabled { get; set; } = true;

    /// <summary>
    ///   Real-time length of a full day on the planet in seconds
    /// </summary>
    public int DayLength { get; set; } = Constants.DEFAULT_DAY_LENGTH;

    /// <inheritdoc cref="DayNightConfiguration.HoursPerDay"/>
    public float HoursPerDay { get; set; }

    /// <inheritdoc cref="DayNightConfiguration.DaytimeFraction"/>
    public float DaytimeFraction { get; set; }

    /// <summary>
    ///   Whether Easter eggs are enabled in this game
    /// </summary>
    public bool EasterEggs { get; set; } = true;

    /// <summary>
    ///   Sets whether to reset the gameplay space whenever leaving the editor, instead of only when the player moves
    ///   to a different patch
    /// </summary>
    public bool AlwaysResetEnvironment { get; set; }

    /// <summary>
    ///   The auto-evo configuration this world uses
    /// </summary>
    public IAutoEvoConfiguration AutoEvoConfiguration { get; set; } =
        SimulationParameters.Instance.AutoEvoConfiguration;

    public ushort CurrentArchiveVersion => SERIALIZATION_VERSION;
    public ArchiveObjectType ArchiveObjectType => (ArchiveObjectType)ThriveArchiveObjectType.WorldGenerationSettings;
    public bool CanBeReferencedInArchive => true;

    public static WorldGenerationSettings ReadFromArchive(ISArchiveReader reader, ushort version, int referenceId)
    {
        if (version is > SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION);

        var difficulty = reader.ReadObject<IDifficulty>();

        // Older saves didn't have the size cost multiplier so they need to have it fixed at 1 to not change the
        // balance (custom difficulty already defaults to 1 when loading an old version)
        if (version < 4 && Math.Abs(difficulty.SizeCostMultiplier - 1) > MathUtils.EPSILON)
        {
            var upgraded = difficulty.Clone();
            upgraded.SizeCostMultiplier = 1;
            difficulty = upgraded;
        }

        // Older saves didn't have toxin resistance, so it is disabled for them to not change the balance (custom
        // difficulty already defaults to 0 when loading an old version)
        if (version < 5 && Math.Abs(difficulty.ToxinResistancePerOrganelle) > MathUtils.EPSILON)
        {
            var upgraded = difficulty.Clone();
            upgraded.ToxinResistancePerOrganelle = 0;
            difficulty = upgraded;
        }

        var instance = new WorldGenerationSettings(difficulty);

        reader.ReportObjectConstructorDone(instance, referenceId);

        instance.AutoEvoConfiguration = reader.ReadObject<IAutoEvoConfiguration>();

        instance.LAWK = reader.ReadBool();
        instance.ExperimentalFeatures = reader.ReadBool();
        instance.Origin = (LifeOrigin)reader.ReadInt32();
        instance.Seed = reader.ReadInt64();
        instance.WorldSize = (WorldSizeEnum)reader.ReadInt32();
        instance.WorldTemperature = (WorldTemperatureEnum)reader.ReadInt32();
        instance.WorldOceanicCoverage = (WorldOceanicCoverageEnum)reader.ReadInt32();
        instance.GeologicalActivity = (GeologicalActivityEnum)reader.ReadInt32();
        instance.ClimateInstability = (ClimateInstabilityEnum)reader.ReadInt32();
        instance.HydrogenSulfideLevel = (CompoundLevel)reader.ReadInt32();
        instance.GlucoseLevel = (CompoundLevel)reader.ReadInt32();
        instance.IronLevel = (CompoundLevel)reader.ReadInt32();
        instance.AmmoniaLevel = (CompoundLevel)reader.ReadInt32();
        instance.PhosphatesLevel = (CompoundLevel)reader.ReadInt32();
        instance.RadiationLevel = (CompoundLevel)reader.ReadInt32();
        instance.DayNightCycleEnabled = reader.ReadBool();
        instance.DayLength = reader.ReadInt32();
        instance.HoursPerDay = reader.ReadFloat();
        instance.DaytimeFraction = reader.ReadFloat();

        // Old include multicellular flag
        _ = reader.ReadBool();

        instance.EasterEggs = reader.ReadBool();

        // AlwaysResetEnvironment should default to false for older saves
        if (version < 2)
        {
            instance.AlwaysResetEnvironment = false;
        }
        else
        {
            instance.AlwaysResetEnvironment = reader.ReadBool();
        }

        if (version < 3)
        {
            // Preserves old behaviour
            instance.CompoundLevelEffect = CompoundOptionsEffectOnEvents.None;

            // To compensate for the new NONE option
            ++instance.HydrogenSulfideLevel;
            ++instance.GlucoseLevel;
            ++instance.IronLevel;
            ++instance.AmmoniaLevel;
            ++instance.PhosphatesLevel;
            ++instance.RadiationLevel;
        }
        else
        {
            instance.CompoundLevelEffect = (CompoundOptionsEffectOnEvents)reader.ReadInt32();
        }

        return instance;
    }

    public void WriteToArchive(ISArchiveWriter writer)
    {
        writer.WriteObject(Difficulty);
        writer.WriteObject(AutoEvoConfiguration);

        writer.Write(LAWK);
        writer.Write(ExperimentalFeatures);
        writer.Write((int)Origin);
        writer.Write(Seed);
        writer.Write((int)WorldSize);
        writer.Write((int)WorldTemperature);
        writer.Write((int)WorldOceanicCoverage);
        writer.Write((int)GeologicalActivity);
        writer.Write((int)ClimateInstability);
        writer.Write((int)HydrogenSulfideLevel);
        writer.Write((int)GlucoseLevel);
        writer.Write((int)IronLevel);
        writer.Write((int)AmmoniaLevel);
        writer.Write((int)PhosphatesLevel);
        writer.Write((int)RadiationLevel);
        writer.Write(DayNightCycleEnabled);
        writer.Write(DayLength);
        writer.Write(HoursPerDay);
        writer.Write(DaytimeFraction);

        // Old include multicellular flag
        writer.Write(true);

        writer.Write(EasterEggs);

        writer.Write(AlwaysResetEnvironment);

        writer.Write((int)CompoundLevelEffect);
    }

    /// <summary>
    ///   Gets the size cost multiplier to use for a species
    /// </summary>
    /// <param name="isPlayerSpecies">True when the species is the player species</param>
    /// <returns>The multiplier to use</returns>
    public float GetSizeCostMultiplier(bool isPlayerSpecies)
    {
        return isPlayerSpecies ? SizeCostMultiplier : AISizeCostMultiplier;
    }

    /// <summary>
    ///   Generates a formatted string containing translated difficulty details.
    /// </summary>
    public string GetTranslatedDifficultyString()
    {
        var translatedDifficulty = Difficulty is DifficultyPreset difficulty ?
            difficulty.Name :
            Localization.Translate("DIFFICULTY_PRESET_CUSTOM");

        var mainDetails = Localization.Translate("DIFFICULTY_DETAILS_STRING").FormatSafe(translatedDifficulty,
            MPMultiplier,
            AIMutationMultiplier,
            CompoundDensity,
            PlayerDeathPopulationPenalty,
            Localization.Translate("PERCENTAGE_VALUE").FormatSafe(Math.Round(GlucoseDecay * 100, 1)),
            EnergyCostMultiplier,
            TranslationHelper.TranslateFeatureFlag(FreeGlucoseCloud),
            TranslationHelper.TranslateFeatureFlag(LimitReproductionCompoundUseSpeed));

        // This is a separate string to not need to invalidate all existing translations of the main string
        return mainDetails + "\n" + Localization.Translate("DIFFICULTY_DETAILS_SIZE_COST_MULTIPLIER").FormatSafe(
                Localization.Translate("PERCENTAGE_VALUE").FormatSafe(Math.Round(SizeCostMultiplier * 100))) + "\n" +
            Localization.Translate("DIFFICULTY_DETAILS_TOXIN_RESISTANCE_PER_ORGANELLE").FormatSafe(
                Localization.Translate("PERCENTAGE_VALUE").FormatSafe(Math.Round(ToxinResistancePerOrganelle * 100)));
    }

    /// <summary>
    ///   Generates a formatted string containing translated planet details.
    /// </summary>
    public string GetTranslatedPlanetString()
    {
        return Localization.Translate("PLANET_DETAILS_STRING").FormatSafe(TranslationHelper.TranslateFeatureFlag(LAWK),
            Localization.Translate(Origin.GetAttribute<DescriptionAttribute>().Description),
            TranslationHelper.TranslateFeatureFlag(DayNightCycleEnabled),
            DayLength,
            Seed);
    }

    /// <summary>
    ///   Generates a formatted string containing translated miscellaneous details.
    /// </summary>
    public string GetTranslatedMiscString()
    {
        return Localization.Translate("WORLD_MISC_DETAILS_STRING_2").FormatSafe(
            TranslationHelper.TranslateFeatureFlag(EasterEggs));
    }

    public override string ToString()
    {
        return "World generation settings: [" +
            $"LAWK: {LAWK}" +
            $", Difficulty: {Difficulty.GetDescriptionString()}" +
            $", Life origin: {Origin}" +
            $", Seed: {Seed}" +
            $", Size: {WorldSize}" +
            $", Day/night cycle enabled: {DayNightCycleEnabled}" +
            $", Day length: {DayLength}" +
            $", Easter eggs: {EasterEggs}" +
            $", Always reset environment after Editor: {AlwaysResetEnvironment}" +
            "]";
    }
}
