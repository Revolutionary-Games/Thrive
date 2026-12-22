namespace ThriveTest.MicrobeStage;

using System.Collections.Generic;
using Components;
using Xunit;

public class ToxinResistanceTests
{
    /// <summary>
    ///   Resisted fraction per organelle (the difficulty setting) used in these tests
    /// </summary>
    private const float Resistance = 0.75f;

    /// <summary>
    ///   Remaining toxin effect multiplier with a single resisting organelle
    /// </summary>
    private const float PerOrganelle = 1 - Resistance;

    [Fact]
    public void ToxinResistance_StacksPerOrganelle()
    {
        Assert.Equal(1, OrganelleContainerHelpers.GetToxinResistanceMultiplier(0, Resistance));
        Assert.Equal(1, OrganelleContainerHelpers.GetToxinResistanceMultiplier(-1, Resistance));
        Assert.Equal(PerOrganelle, OrganelleContainerHelpers.GetToxinResistanceMultiplier(1, Resistance), 0.0001f);
        Assert.Equal(PerOrganelle * PerOrganelle,
            OrganelleContainerHelpers.GetToxinResistanceMultiplier(2, Resistance),
            0.0001f);
    }

    [Fact]
    public void ToxinResistance_DifficultySettingControlsStrength()
    {
        // No resistance at all when the setting is 0, and full immunity when it is 1
        Assert.Equal(1, OrganelleContainerHelpers.GetToxinResistanceMultiplier(3, 0));
        Assert.Equal(0, OrganelleContainerHelpers.GetToxinResistanceMultiplier(1, 1));
        Assert.Equal(0.5f, OrganelleContainerHelpers.GetToxinResistanceMultiplier(1, 0.5f), 0.0001f);

        // Out of range values are clamped
        Assert.Equal(1, OrganelleContainerHelpers.GetToxinResistanceMultiplier(1, -0.5f));
        Assert.Equal(0, OrganelleContainerHelpers.GetToxinResistanceMultiplier(1, 1.5f));

        // Without organelles there is never resistance
        Assert.Equal(1, OrganelleContainerHelpers.GetToxinResistanceMultiplier(0, 1));
    }

    [Fact]
    public void ToxinResistance_OnlyMatchingTypeIsResisted()
    {
        var target = new Dictionary<ToxinType, int> { { ToxinType.Macrolide, 2 } };

        Assert.Equal(PerOrganelle * PerOrganelle,
            OrganelleContainerHelpers.GetToxinResistanceMultiplier(target, ToxinType.Macrolide, Resistance),
            0.0001f);
        Assert.Equal(1,
            OrganelleContainerHelpers.GetToxinResistanceMultiplier(target, ToxinType.Cytotoxin, Resistance));
        Assert.Equal(1,
            OrganelleContainerHelpers.GetToxinResistanceMultiplier(null, ToxinType.Cytotoxin, Resistance));
    }

    [Fact]
    public void IngestedToxinDamage_NoToxinsMeansFullDamage()
    {
        var prey = new Dictionary<ToxinType, int> { { ToxinType.Cytotoxin, 2 } };

        Assert.Equal(1, OrganelleContainerHelpers.CalculateIngestedToxinDamageMultiplier(null, prey, Resistance));
        Assert.Equal(1, OrganelleContainerHelpers.CalculateIngestedToxinDamageMultiplier([], prey, Resistance));
        Assert.Equal(1, OrganelleContainerHelpers.CalculateIngestedToxinDamageMultiplier(prey, null, Resistance));
        Assert.Equal(1, OrganelleContainerHelpers.CalculateIngestedToxinDamageMultiplier(prey, [], Resistance));
    }

    [Fact]
    public void IngestedToxinDamage_MatchingTypeIsReducedPerOrganelle()
    {
        var engulfer = new Dictionary<ToxinType, int> { { ToxinType.Macrolide, 2 } };
        var prey = new Dictionary<ToxinType, int> { { ToxinType.Macrolide, 3 } };

        Assert.Equal(PerOrganelle * PerOrganelle,
            OrganelleContainerHelpers.CalculateIngestedToxinDamageMultiplier(engulfer, prey, Resistance), 0.0001f);
    }

    [Fact]
    public void IngestedToxinDamage_DifferentTypeIsNotResisted()
    {
        var engulfer = new Dictionary<ToxinType, int> { { ToxinType.OxygenMetabolismInhibitor, 5 } };
        var prey = new Dictionary<ToxinType, int> { { ToxinType.Macrolide, 1 } };

        Assert.Equal(1,
            OrganelleContainerHelpers.CalculateIngestedToxinDamageMultiplier(engulfer, prey, Resistance));
    }

    [Fact]
    public void IngestedToxinDamage_MixedPreyToxinsArePartiallyResisted()
    {
        var engulfer = new Dictionary<ToxinType, int> { { ToxinType.Macrolide, 1 } };
        var prey = new Dictionary<ToxinType, int>
        {
            { ToxinType.Macrolide, 2 },
            { ToxinType.Cytotoxin, 1 },
            { ToxinType.ChannelInhibitor, 0 },
        };

        // Two thirds of the toxin is resisted macrolide, the remaining third is unresisted cytotoxin
        Assert.Equal((2 * PerOrganelle + 1) / 3,
            OrganelleContainerHelpers.CalculateIngestedToxinDamageMultiplier(engulfer, prey, Resistance), 0.0001f);
    }
}
