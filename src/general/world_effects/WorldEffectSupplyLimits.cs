/// <summary>
///   Reusable working memory for calculating self-supply limits of species in world effects. See
///   <see cref="Systems.ProcessSystem.CalculateSpeciesActiveProcessListForEffect"/>.
/// </summary>
public class WorldEffectSupplyLimits
{
    public SelfSupplySolver Solver { get; } = new();

    /// <summary>
    ///   Limits with average compound amounts (used for the energy balance of the species)
    /// </summary>
    public SelfSupplyLimits Average { get; } = new();

    /// <summary>
    ///   Limits with biome compound amounts (used for the process speeds in the effects)
    /// </summary>
    public SelfSupplyLimits Biome { get; } = new();
}
