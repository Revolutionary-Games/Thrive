namespace AutoEvo;

/// <summary>
///   Interface for all auto-evo step types
/// </summary>
/// <remarks>
///   <para>
///     Many steps use the per-patch <see cref="Miche"/> trees stored in <see cref="RunResults"/>. The tree structure
///     can't change after the tree is added to the results, but steps that use
///     <see cref="RunResults.GetModifiableMicheForPatch"/> may change the leaf node occupants. Using the modifiable
///     tree is not thread safe, so two steps that use the modifiable tree of the same patch must not run at the same
///     time if either of them changes it. Also all steps after a step that changes the tree see the changed tree and
///     not the original one. So steps that need the tree as it was generated should use
///     <see cref="RunResults.GetReadOnlyMicheForPatch"/>, which is a copy made when the tree was generated and is
///     safe to use from multiple steps at once (for dry run insertions).
///   </para>
///   <para>
///     Steps that change the miche trees are: <see cref="GenerateMiche"/>, <see cref="ModifyExistingSpecies"/>,
///     <see cref="CalculatePopulation"/> (only when it has species replacements), and
///     <see cref="RegisterNewSpecies"/>. See their documentation for details on what each step requires. In
///     general step objects should not be reused, i.e. ran again after they have completed.
///   </para>
/// </remarks>
public interface IRunStep
{
    /// <summary>
    ///   Total number of steps. As step is called this is allowed to return lower values
    ///   than initially
    /// </summary>
    /// <value>The total steps.</value>
    public int TotalSteps { get; }

    /// <summary>
    ///   If true this step can be ran concurrently with other steps. If false all previous steps need to finish
    ///   before this can be ran.
    /// </summary>
    /// <remarks>
    ///   <para>
    ///     Consecutive steps that can run concurrently may all be ran at the same time. So when queueing steps, make
    ///     sure that no two of those steps use the modifiable miche tree of the same patch if either of them
    ///     changes it (see the remarks on <see cref="IRunStep"/>).
    ///   </para>
    /// </remarks>
    public bool CanRunConcurrently { get; }

    /// <summary>
    ///   Performs a single step. This needs to be called TotalSteps times
    /// </summary>
    /// <returns>True once final step is complete</returns>
    /// <param name="results">Results are stored here</param>
    public bool RunStep(RunResults results);
}
