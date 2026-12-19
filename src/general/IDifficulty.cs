using SharedBase.Archive;
using ThriveScriptsShared;

/// <summary>
///   Game difficulty data
/// </summary>
public interface IDifficulty : IRegistryAssignable, IArchivable
{
    /// <summary>
    ///   Multiplier for MP costs in the editor
    /// </summary>
    public float MPMultiplier { get; }

    /// <summary>
    ///   Multiplier for AI species mutation rate
    /// </summary>
    public float AIMutationMultiplier { get; }

    /// <summary>
    ///   Multiplier for compound cloud density in the environment
    /// </summary>
    public float CompoundDensity { get; }

    /// <summary>
    ///   Multiplier for player species population loss after player death
    /// </summary>
    public float PlayerDeathPopulationPenalty { get; }

    /// <summary>
    ///   Multiplier for the rate of glucose decay in the environment
    /// </summary>
    public float GlucoseDecay { get; }

    /// <summary>
    ///   Multiplier for player species osmoregulation cost
    /// </summary>
    public float EnergyCostMultiplier { get; }

    /// <summary>
    ///   Multiplier for organism size related costs (the size penalty on specialization). Unlike
    ///   <see cref="EnergyCostMultiplier"/> this applies to all species (not just the player) so that auto-evo can
    ///   still make effective species similar to the player's species.
    /// </summary>
    public float SizeCostMultiplier { get; }

    /// <summary>
    ///   Cells resist toxin types they produce themselves. This is the fraction (0-1) of a toxin type's effects
    ///   (damage and debuff durations) a cell resists per organelle it has producing that same toxin type. Applies to
    ///   all species (and auto-evo) and stacks multiplicatively with more organelles.
    /// </summary>
    public float ToxinResistancePerOrganelle { get; }

    /// <summary>
    ///   Multiplier on how strong of an effect the auto-evo has on the player population (0-1).
    ///   Easier difficulties have this lower as players might struggle in keeping their species in a state that
    ///   auto-evo likes it.
    /// </summary>
    public float PlayerAutoEvoStrength { get; }

    /// <summary>
    ///   Whether the player starts with a free glucose cloud each time they exit the editor
    /// </summary>
    public bool FreeGlucoseCloud { get; }

    /// <summary>
    ///   How strongly members of the player species dying affect the player's population
    /// </summary>
    public float PlayerSpeciesAIPopulationStrength { get; }

    /// <summary>
    ///   Sets what happens when the player reproduces to their stored compounds
    /// </summary>
    public ReproductionCompoundHandling ReproductionCompounds { get; }

    /// <summary>
    ///   Whether the player is allowed to switch to a related species on extinction (so can continue instead of
    ///   losing the game)
    /// </summary>
    public bool SwitchSpeciesOnExtinction { get; }

    /// <summary>
    ///   Whether microbes are limited in how fast they can consume reproduction compounds to grow
    /// </summary>
    public bool LimitGrowthRate { get; }

    /// <summary>
    ///   Sets how intense the fog-of-war should be
    /// </summary>
    public FogOfWarMode FogOfWarMode { get; }

    public bool InstantKillProtection { get; }

    /// <summary>
    ///   Whether organelle unlocks are enabled or not. If false, all organelles are unlocked by default.
    /// </summary>
    public bool OrganelleUnlocksEnabled { get; }

    /// <summary>
    ///   When true, a compatible mate will spawn when the player calls for one if one doesn't exist
    /// </summary>
    public bool SpawnCompatibleMateOnCall { get; }

    /// <summary>
    ///   Shows to the player the mate's position
    /// </summary>
    public bool ShowMatePosition { get; }

    /// <summary>
    ///   Sets a temporary value that overrides the normal growth rate
    /// </summary>
    public void SetGrowthRateLimitCheatOverride(bool limitGrowthRate);

    public void ClearGrowthRateLimitOverride();
}

public static class DifficultyHelpers
{
    public static CustomDifficulty Clone(this IDifficulty difficulty)
    {
        return new CustomDifficulty
        {
            MPMultiplier = difficulty.MPMultiplier,
            AIMutationMultiplier = difficulty.AIMutationMultiplier,
            CompoundDensity = difficulty.CompoundDensity,
            PlayerDeathPopulationPenalty = difficulty.PlayerDeathPopulationPenalty,
            GlucoseDecay = difficulty.GlucoseDecay,
            EnergyCostMultiplier = difficulty.EnergyCostMultiplier,
            SizeCostMultiplier = difficulty.SizeCostMultiplier,
            ToxinResistancePerOrganelle = difficulty.ToxinResistancePerOrganelle,
            PlayerAutoEvoStrength = difficulty.PlayerAutoEvoStrength,
            PlayerSpeciesAIPopulationStrength = difficulty.PlayerSpeciesAIPopulationStrength,
            FreeGlucoseCloud = difficulty.FreeGlucoseCloud,
            ReproductionCompounds = difficulty.ReproductionCompounds,
            SwitchSpeciesOnExtinction = difficulty.SwitchSpeciesOnExtinction,
            LimitGrowthRate = difficulty.LimitGrowthRate,
            FogOfWarMode = difficulty.FogOfWarMode,
            InstantKillProtection = difficulty.InstantKillProtection,
            OrganelleUnlocksEnabled = difficulty.OrganelleUnlocksEnabled,
            SpawnCompatibleMateOnCall = difficulty.SpawnCompatibleMateOnCall,
            ShowMatePosition = difficulty.ShowMatePosition,
        };
    }

    public static string GetDescriptionString(this IDifficulty difficulty)
    {
        if (difficulty is DifficultyPreset preset)
            return $"{preset.InternalName} preset";

        return $"custom: MP multiplier: {difficulty.MPMultiplier}" +
            $", AI mutation multiplier: {difficulty.AIMutationMultiplier}" +
            $", Compound density: {difficulty.CompoundDensity}" +
            $", Player death population penalty: {difficulty.PlayerDeathPopulationPenalty}" +
            $", Glucose decay: {difficulty.GlucoseDecay}" +
            $", Energy cost multiplier: {difficulty.EnergyCostMultiplier}" +
            $", Size cost multiplier: {difficulty.SizeCostMultiplier}" +
            $", Toxin resistance per organelle: {difficulty.ToxinResistancePerOrganelle}" +
            $", auto-evo strength: {difficulty.PlayerAutoEvoStrength}" +
            $", AI dying strength: {difficulty.PlayerSpeciesAIPopulationStrength}" +
            $", Free glucose cloud: {difficulty.FreeGlucoseCloud}" +
            $", Switch on Extinction: {difficulty.SwitchSpeciesOnExtinction}" +
            $", Limit Growth Rate: {difficulty.LimitGrowthRate}" +
            $", Fog Of War Mode: {difficulty.FogOfWarMode}" +
            $", Instant Kill Protection: {difficulty.InstantKillProtection}" +
            $", Organelle Unlocks Enabled: {difficulty.OrganelleUnlocksEnabled}" +
            $", Spawn Compatible Mate On Call: {difficulty.SpawnCompatibleMateOnCall}" +
            $", Show Mate Position: {difficulty.ShowMatePosition}";
    }
}
