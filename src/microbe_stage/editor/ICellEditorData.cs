using System.Collections.Generic;
using UnlockConstraints;

/// <summary>
///   Data needed by the cell editor to function / apply the modifications
/// </summary>
public interface ICellEditorData : IHexEditor, IEditorWithPatches, IEditorWithActions
{
    /// <summary>
    ///   Modifier applied to mutation point costs shown and calculated by the editor.
    /// </summary>
    public float MutationPointCostModifier { get; }

    /// <summary>
    ///   Properties of the edited cell. Note that organelles aren't updated while an edit is in progress, for that see
    ///   <see cref="EditedCellOrganelles"/>
    /// </summary>
    public ICellDefinition? EditedCellProperties { get; }

    /// <summary>
    ///   Access to the latest edited organelle data
    /// </summary>
    public IReadOnlyList<OrganelleTemplate>? EditedCellOrganelles { get; }

    public WorldAndPlayerDataSource UnlocksDataSource { get; }

    /// <summary>
    ///   Calculates the plain tolerance result with the current organelles and edited tolerances.
    /// </summary>
    /// <param name="excludePositiveBuffs">
    ///   If set to true, perfect adaptation bonuses will be excluded from the result. This is used to display
    ///   tolerance-related debuffs in a more sensible way where partial bonuses are not allowed to leak into the
    ///   results.
    /// </param>
    /// <returns>The calculated tolerance values</returns>
    public ToleranceResult CalculateRawTolerances(bool excludePositiveBuffs = false);

    /// <summary>
    ///   Trigger a tolerances change and notify all editor components. This method exists so that a component that
    ///   causes a tolerance change can notify all other components that might need to know.
    /// </summary>
    /// <param name="newTolerances">The new tolerance values that were just updated</param>
    public void OnTolerancesChanged(EnvironmentalTolerances newTolerances);

    /// <summary>
    ///   Needs to calculate the optimal tolerances for the currently selected patch. Required by the tolerance editor
    ///   component to function. This method throws if called before the editor is fully initialized.
    /// </summary>
    /// <returns>Calculated tolerances for the currently selected patch</returns>
    public EnvironmentalTolerances GetOptimalTolerancesForCurrentPatch();

    /// <summary>
    ///   Get current tolerance status with the edits and current patch. Needed for tolerance GUI.
    /// </summary>
    /// <param name="calculationTolerances">Tolerances that are used in the calculation as a base</param>
    /// <returns>Just the normal tolerance result</returns>
    public ToleranceResult CalculateCurrentTolerances(EnvironmentalTolerances calculationTolerances);

    /// <summary>
    ///   Generate a breakdown for the tolerance GUI to show to the player
    /// </summary>
    /// <param name="toleranceCategory">Category of tolerance values</param>
    /// <param name="result">Results on what affect this are placed here</param>
    public void GetCurrentToleranceSummaryByElement(ToleranceModifier toleranceCategory,
        Dictionary<IPlayerReadableName, float> result);

    /// <summary>
    ///   Get the tolerance effects from organelles (or equivalents in a later editor)
    /// </summary>
    /// <param name="modifiedTolerances">Tolerances to put the modifications in</param>
    public void CalculateBodyEffectOnTolerances(
        ref MicrobeEnvironmentalToleranceCalculations.ToleranceValues modifiedTolerances);

    /// <summary>
    ///   Calculates the total hex count of the whole organism when the currently edited cell (type) uses the given
    ///   organelles. Used to apply the organism size penalty in the cell editor.
    /// </summary>
    /// <param name="editedOrganelles">The latest organelles of the edited cell</param>
    /// <param name="totalHexCount">The total size of the organism in hexes</param>
    /// <returns>False if the organism size penalty doesn't apply to the edited cell</returns>
    public bool TryCalculateOrganismHexCountWithEditedCell(IReadOnlyList<OrganelleTemplate> editedOrganelles,
        out int totalHexCount);

    /// <summary>
    ///   When the edited cell is a cell type of a multicellular organism, adds the whole organism to
    ///   <paramref name="solver"/> (with cells of the edited type using <paramref name="editedOrganelles"/>) so that
    ///   compounds shared within the organism are taken into account in the edited cell's balances.
    /// </summary>
    /// <param name="editedOrganelles">The latest organelles of the edited cell</param>
    /// <param name="processSpeedModifier">Process speed modifier from the environmental tolerances</param>
    /// <param name="solver">The solver to add the organism to</param>
    /// <param name="specificCapacities">Receives the organism's compound specific storage capacities</param>
    /// <param name="nominalCapacity">The organism's nominal storage capacity</param>
    /// <param name="editedCellGroup">The solver group used for the edited cell type</param>
    /// <returns>
    ///   False if the edited cell is not part of a multicellular organism or the edited cell type is not in the body
    ///   plan (like spores and gametes that live on their own), in which case nothing is added
    /// </returns>
    public bool TryAddOrganismToSupplySolver(IReadOnlyList<OrganelleTemplate> editedOrganelles,
        float processSpeedModifier, SelfSupplySolver solver, Dictionary<Compound, float> specificCapacities,
        out float nominalCapacity, out int editedCellGroup);
}
