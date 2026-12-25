using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using AutoEvo;

/// <summary>
///   A specific mutation strategy for toxin-launching organelles
///   applies a fixed toxin type based on a given upgradeName
///   and randomly adjusts toxicity upward, downward, or in both directions
/// </summary>
public class UpgradeToxinOrganelle : ModifyOrganelleBase
{
    private readonly MutationDirection direction;
    private readonly string upgradeName;
    private readonly bool isDefault;

    /// <summary>
    ///   Updates a toxin-launching organelle with a given toxin type, updating the toxin type in custom data to match,
    ///   and randomly moves toxicity in a given direction.
    /// </summary>
    /// <param name="criteria">Organelle requirement to apply</param>
    /// <param name="upgradeName">The name of the upgrade (from organelles.json) to apply</param>
    /// <param name="isDefault">Must be true when the upgrade name is the default upgrade</param>
    /// <param name="direction">"increase", "decrease", or "both" to decide what to do with toxicity</param>
    public UpgradeToxinOrganelle(Func<OrganelleDefinition, bool> criteria, string upgradeName, bool isDefault,
        MutationDirection direction) : base(criteria, true)
    {
        this.upgradeName = upgradeName;
        this.isDefault = isDefault;
        this.direction = direction;
    }

    /// <summary>
    ///   Direction for toxicity mutation
    /// </summary>
    public enum MutationDirection
    {
        Increase,
        Decrease,
        Both,
    }

    public override bool ExpectedToCostMP => true;

    protected override bool CanModifyOrganelle(OrganelleTemplate organelle, double mpRemaining)
    {
        var upgrade = GetUnselectedUpgrade(organelle);

        // Keep the original comparison to preserve behaviour when mpRemaining is NaN.
        // Using <= instead would reject the upgrade in that case.
        if (upgrade == null || upgrade.MPCost > mpRemaining)
            return false;

        return true;
    }

    protected override bool ApplyOrganelleUpgrade(double mpRemaining, OrganelleTemplate originalOrganelle,
        ref double mpCost, [NotNullWhen(true)] out OrganelleTemplate? upgradedOrganelle, Random random)
    {
        var upgrade = GetUnselectedUpgrade(originalOrganelle);
        if (upgrade == null)
        {
            upgradedOrganelle = null;
            return false;
        }

        var toxinType = ToxinUpgradeNames.ToxinTypeFromName(upgradeName);
        mpCost += upgrade.MPCost;

        if (mpCost > mpRemaining)
        {
            upgradedOrganelle = null;
            return false;
        }

        // Start applying changes
        upgradedOrganelle = originalOrganelle.Clone(false);

        ToxinUpgrades toxinData;
        if (originalOrganelle.Upgrades?.CustomUpgradeData is not ToxinUpgrades)
        {
            toxinData = new ToxinUpgrades(toxinType, 0.0f);
            upgradedOrganelle.ModifiableUpgrades = new OrganelleUpgrades
            {
                CustomUpgradeData = toxinData,
            };
        }
        else
        {
            upgradedOrganelle.ModifiableUpgrades = originalOrganelle.Upgrades.Clone();
            toxinData = (ToxinUpgrades?)upgradedOrganelle.ModifiableUpgrades?.CustomUpgradeData ??
                throw new InvalidOperationException("Clone didn't clone custom data");
            toxinData.BaseType = toxinType;
        }

        // Don't stack all of the toxin types, only one can be active at a time
        upgradedOrganelle.ModifiableUpgrades.ModifiableUnlockedFeatures.Clear();
        if (!isDefault)
        {
            upgradedOrganelle.ModifiableUpgrades.ModifiableUnlockedFeatures.Add(upgradeName);
        }

        // Adjust toxicity
        var change = (float)(random.NextDouble() * Constants.AUTO_EVO_MUTATION_TOXICITY_STEP);

        switch (direction)
        {
            case MutationDirection.Increase:
                toxinData.Toxicity = Math.Clamp(toxinData.Toxicity + change, -1.0f, 1.0f);
                break;

            case MutationDirection.Decrease:
                toxinData.Toxicity = Math.Clamp(toxinData.Toxicity - change, -1.0f, 1.0f);
                break;

            case MutationDirection.Both:
                change *= random.NextDouble() < 0.5 ? -1.0f : 1.0f;
                toxinData.Toxicity = Math.Clamp(toxinData.Toxicity + change, -1.0f, 1.0f);
                break;
        }

        return true;
    }

    private AvailableUpgrade? GetUnselectedUpgrade(OrganelleTemplate organelle)
    {
        if (!organelle.Definition.AvailableUpgrades.TryGetValue(upgradeName, out var upgrade) ||
            IsUpgradeSelected(organelle))
        {
            return null;
        }

        return upgrade;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsUpgradeSelected(OrganelleTemplate organelle)
    {
        if (organelle.Upgrades == null)
            return isDefault;

        if (organelle.Upgrades.UnlockedFeatures.Contains(upgradeName))
            return true;

        // If missing from the list, is the default if the list is empty
        if (organelle.Upgrades.UnlockedFeatures.Count < 1)
            return isDefault;

        return false;
    }
}
