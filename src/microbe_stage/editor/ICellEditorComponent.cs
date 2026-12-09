public interface ICellEditorComponent : IEditorComponent
{
    public bool ApplyOrganelleUpgrade(OrganelleUpgradeActionData actionData);

    /// <summary>
    ///   Shows the cost of an in-progress (not yet applied) organelle upgrade in the MP bar
    /// </summary>
    /// <param name="previewAction">
    ///   The action that would be performed with the current upgrade settings. Null if the current settings can't
    ///   be applied, in which case no cost is shown.
    /// </param>
    public void ShowOrganelleUpgradeCostPreview(OrganelleUpgradeActionData? previewAction);

    /// <summary>
    ///   Stops showing an organelle upgrade cost preview started with <see cref="ShowOrganelleUpgradeCostPreview"/>
    /// </summary>
    public void EndOrganelleUpgradeCostPreview();
}
