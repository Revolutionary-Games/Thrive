using System.ComponentModel;

/// <summary>
///   Toxin types. See <see cref="ToxinUpgradeNames"/> for what names match each enum value in the upgrade list.
/// </summary>
/// <remarks>
///   <para>
///     Don't reorder the values here as that will cause save compatibility to break
///   </para>
///   <para>
///     When adding a toxin type, update the upper bound in
///     <see cref="AutoEvo.SimulationCache.ToxinProcessAccumulator.Record"/>
///     and add scoring for the new type in <see cref="AutoEvo.SimulationCache.CalculateToxinToolScores"/>.
///   </para>
/// </remarks>
public enum ToxinType
{
    /// <summary>
    ///   Less effective against oxygen using species.
    /// </summary>
    [Description("TOXIN_OXYTOXY_DESCRIPTION")]
    Oxytoxy = 0,

    /// <summary>
    ///   The default toxin type. A basic toxin that targets membranes.
    /// </summary>
    [Description("TOXIN_CYTOTOXIN_DESCRIPTION")]
    Cytotoxin,

    /// <summary>
    ///   A movement (base movement) inhibiting toxin
    /// </summary>
    [Description("TOXIN_MACROLIDE_DESCRIPTION")]
    Macrolide,

    /// <summary>
    ///   ATP production inhibiting toxin
    /// </summary>
    [Description("TOXIN_CHANNEL_INHIBITOR_DESCRIPTION")]
    ChannelInhibitor,

    /// <summary>
    ///   Toxin that gets bonus damage against oxygen users (opposite of <see cref="Oxytoxy"/>)
    /// </summary>
    [Description("TOXIN_OXYGEN_METABOLISM_INHIBITOR_DESCRIPTION")]
    OxygenMetabolismInhibitor,
}
