namespace AutoEvo;

using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using Xoshiro.PRNG64;
using static CommonMutationFunctions;

/// <summary>
///   Uses miches to create a mutation for an existing species. Also creates new species from existing ones as
///   mutations.
/// </summary>
/// <remarks>
///   <para>
///     This changes the modifiable miche tree of the patch by inserting the mutated species into it (rejected
///     mutations are replaced with the previous occupants at the end). This means that no other step that uses
///     the modifiable miche tree of the same patch may run at the same time as this, and there must only be one
///     instance of this step per patch in a run. All later steps see the tree with the mutations in it.
///     This can run concurrently with instances of this step for other patches and with
///     <see cref="MigrateSpecies"/>, as that uses the readonly miche trees.
///   </para>
///   <para>
///     This keeps state between the sub steps, so an instance of this can't be reused after it has completed.
///   </para>
/// </remarks>
public class ModifyExistingSpecies : IRunStep
{
    // TODO: Possibly make this a performance setting?
    private const int TotalMutationsToTry = 20;

    private static int autoEvoCacheCounter;

    private readonly Patch patch;
    private readonly SimulationCache cache;

    private readonly WorldGenerationSettings worldSettings;

    private readonly HashSet<Species> speciesWorkMemory = new();
    private readonly HashSet<Species> newOccupantsWorkMemory = new();

    // TODO: this class was originally written with a bunch of LINQ and temporary memory allocations. This has been
    // converted to use persistent memory to avoid allocations but maybe the algorithm should be reworked with the
    // new constraints in mind to get rid of the mess of fields

    private readonly HashSet<Species> workMemory = new();

    private readonly Miche.InsertWorkingMemory insertWorkingMemory = new();

    private readonly List<Miche> predatorCalculationMemory2 = new();

    private readonly List<Mutant> temporaryMutations1 = new();
    private readonly List<Mutant> temporaryMutations2 = new();

    private readonly List<Hex> hexTemporaryMemory1 = new();
    private readonly List<Hex> hexTemporaryMemory2 = new();
    private readonly HashSet<Hex> hexTemporaryMemory3 = new();

    private readonly List<Species> lastGeneratedMutations = new();

    private readonly Stack<SelectionPressure> pressureStack = new();

    private readonly MutationSorter mutationSorter;
    private readonly GenerateMutationsWorkingMemory generateMutationsWorkingMemory = new();
    private readonly Random random;

    private readonly List<Mutation> mutationsToTry = new();
    private readonly HashSet<Species> handledMutations = new();
    private readonly HashSet<Species> rejectedMutations = new(ReferenceEqualityComparer.Instance);

    private readonly List<(Miche Leaf, Species? Occupant)> leafOccupantsBeforeMutations = new();

    private readonly List<Miche> nonEmptyLeafNodes = new();
    private readonly List<Miche> emptyLeafNodes = new();

    private Dictionary<Species, long>.Enumerator speciesEnumerator;

    private Miche? miche;

    private Step step;

    public ModifyExistingSpecies(Patch patch, SimulationCache cache, WorldGenerationSettings worldSettings,
        long seed)
    {
        this.patch = patch;
        this.cache = cache;
        this.worldSettings = worldSettings;

        mutationSorter = new MutationSorter(patch, cache);

        random = new XoShiRo256starstar(seed);

        // Patch species count is used to know how many steps there are to perform
        TotalSteps = patch.SpeciesInPatch.Count;
        speciesEnumerator = patch.SpeciesInPatch.GetEnumerator();
    }

    private enum Step
    {
        /// <summary>
        ///   This runs once for each species (plus one base case)
        /// </summary>
        Mutations,

        MutationFilter,

        MutationTest,

        FinalApply,
    }

    /// <summary>
    ///   See <see cref="Step"/> for explanation on the step count
    /// </summary>
    public int TotalSteps => 4 + field;

    public bool CanRunConcurrently => true;

    public static int GetNextAutoEvoAttemptCacheNumber()
    {
        // This wraps around after 4 billion species tries, which should at most cause a small glitch in auto-evo
        // score caching
        return Interlocked.Increment(ref autoEvoCacheCounter);
    }

    public bool RunStep(RunResults results)
    {
        // Set up miche data if missing
        if (miche == null)
        {
            miche = results.GetModifiableMicheForPatch(patch);

            miche.GetOccupants(speciesWorkMemory);

            miche.GetLeafNodes(nonEmptyLeafNodes, emptyLeafNodes, x => x.Occupant != null);
        }

        // This auto-evo step is split into sub steps so that each run doesn't take many seconds like it would
        // otherwise
        switch (step)
        {
            case Step.Mutations:
            {
                // For each existing species, add adaptations based on the existing pressures

                // Process mutations for one species per step
                if (speciesEnumerator.MoveNext())
                {
                    var species = speciesEnumerator.Current.Key;

                    if (species is MicrobeSpecies or MulticellularSpecies)
                    {
                        GetMutationsForSpecies(species, patch.SpeciesInPatch.Count);

                        // If the species is a MicrobeSpecies, check if it can become Multicellular,
                        // and if so, generate Multicellular mutants.
                        if (species is MicrobeSpecies microbeSpecies)
                        {
                            var multicellularBase = AttemptBecomingMulticellular(microbeSpecies);

                            if (multicellularBase != null)
                                GetMutationsForSpecies(multicellularBase, patch.SpeciesInPatch.Count, species);
                        }
                    }
                }
                else
                {
                    // All mutations generated, next is the step to try them
                    step = Step.MutationFilter;

                    // Reset this for another enumeration later
                    speciesEnumerator = patch.SpeciesInPatch.GetEnumerator();

                    // Just for safety, generate any mutations still missing in case the miche data and species in
                    // the patch are not in sync
                    foreach (var species in speciesWorkMemory)
                    {
                        if (patch.SpeciesInPatch.ContainsKey(species))
                            continue;

                        // This is really only a problem as this doesn't allow the splitting into steps to work well
                        GD.PrintErr("Miche tree has a species not in the patch populations, still calculating " +
                            "mutations for it");

                        if (species is MicrobeSpecies or MulticellularSpecies)
                        {
                            GetMutationsForSpecies(species, patch.SpeciesInPatch.Count);
                        }
                    }
                }

                break;
            }

            case Step.MutationFilter:
            {
                // Disregard "mutations" that result in identical species"
                mutationsToTry.RemoveAll(m => m.ParentSpecies == m.MutatedSpecies);

                // Then shuffle and take only as many mutations as we want to try
                mutationsToTry.Shuffle(random);

                while (mutationsToTry.Count > TotalMutationsToTry)
                {
                    mutationsToTry.RemoveAt(mutationsToTry.Count - 1);
                }

                foreach (var mutation in mutationsToTry)
                {
#if DEBUG
                    if (mutation.MutatedSpecies.AutoEvoAttemptCache == 0)
                        throw new Exception("Mutation has no cache number, so missing a call to OnAttemptedInAutoEvo");
#endif
                }

                step = Step.MutationTest;
                break;
            }

            case Step.MutationTest:
            {
                if (mutationsToTry.Count > 0)
                {
                    // As new mutations may later be rejected, we need to store the previous occupants to restore.
                    // Keep leaf references in a list because Occupant participates in Miche's hash code.
                    CaptureLeafOccupants(miche, leafOccupantsBeforeMutations);
                }

                // Add these mutant species into a new miche to test them
                foreach (var mutation in mutationsToTry)
                {
                    // All candidates entering the result tree need valid initial compounds, even if their
                    // population will be too low to pass FinalApply and call OnEdited.
                    mutation.MutatedSpecies.UpdateInitialCompounds();

#if DEBUG
                    if (mutation.MutatedSpecies.InitialCompounds.Count < 1)
                        throw new InvalidOperationException("Mutated species must have at least one initial compound.");
#endif

                    // WARNING: this modifies the miche tree meaning that no other step may be running at the same time
                    // that uses the miche tree for the same patch. And no further auto-evo steps after this can use
                    // the original miche tree state.
                    miche.InsertSpecies(mutation.MutatedSpecies, patch, null, cache, false, insertWorkingMemory);
                }

                newOccupantsWorkMemory.Clear();
                miche.GetOccupants(newOccupantsWorkMemory);

                step = Step.FinalApply;
                break;
            }

            case Step.FinalApply:
            {
                foreach (var mutation in mutationsToTry)
                {
                    // Before adding the results for the species we verify the mutations were not overridden in the
                    // miche tree by a better mutation. This prevents species from instantly going extinct.
                    // TODO: make sure that the handledMutations contains check here properly detects duplicate
                    // mutations (microbe species equality comparison may not be fully setup for this use case)
                    if (!newOccupantsWorkMemory.Contains(mutation.MutatedSpecies) ||
                        !handledMutations.Add(mutation.MutatedSpecies))
                    {
                        continue;
                    }

                    var newPopulation =
                        MichePopulation.CalculatePopulationInPatch(mutation.MutatedSpecies, miche!, patch,
                            cache);

                    var multicellularMutant = mutation.MutatedSpecies as MulticellularSpecies;

                    // TODO This method of nulling and later restoring gameplay cells should be a temporary hack
                    multicellularMutant?.RestoreGameplayCellsForAutoEvo();

                    if (newPopulation > Constants.AUTO_EVO_MINIMUM_VIABLE_POPULATION)
                    {
                        // For Multicellular species, we need to calculate the gameplay shape here before OnEdited
                        // as otherwise it fails
                        if (multicellularMutant != null)
                        {
                            multicellularMutant.RepositionCellTypesToOrigin();
                            MulticellularLayoutHelpers.UpdateGameplayLayoutForAutoEvo(
                                multicellularMutant.ModifiableGameplayCells, multicellularMutant.ModifiableEditorCells,
                                hexTemporaryMemory1, hexTemporaryMemory2, hexTemporaryMemory3);
                        }

                        // OnEdited is expensive, so we only run it here on species that exit auto-evo
                        mutation.MutatedSpecies.OnEdited();

                        // OnEdited can reposition cell-type organelles. Rebuild the gameplay layout after OnEdited so
                        // the editor layout and the cell shapes are validated using the same final cell types.
                        // This duplicates the work, but for now is required to have auto-evo working.
                        if (multicellularMutant != null)
                        {
                            MulticellularLayoutHelpers.UpdateGameplayLayoutForAutoEvo(
                                multicellularMutant.ModifiableGameplayCells, multicellularMutant.ModifiableEditorCells,
                                hexTemporaryMemory1, hexTemporaryMemory2, hexTemporaryMemory3);
                        }

                        // Only apply a new name and colour to results that are actually kept
                        MutationLogicFunctions.NameNewSpecies(random, mutation.MutatedSpecies, mutation.ParentSpecies);

                        if (mutation.MutatedSpecies is MicrobeSpecies microbeSpecies &&
                            mutation.ParentSpecies is MicrobeSpecies parentMicrobeSpecies)
                        {
                            MutationLogicFunctions.ColourNewMicrobeSpecies(random, microbeSpecies,
                                parentMicrobeSpecies);
                        }

                        if (mutation.MutatedSpecies is MulticellularSpecies multicellularSpecies &&
                            mutation.ParentSpecies is MulticellularSpecies parentMulticellularSpecies)
                        {
                            MutationLogicFunctions.ColourNewMulticellularSpecies(random, multicellularSpecies,
                                parentMulticellularSpecies);
                        }

                        results.AddPossibleMutation(mutation.MutatedSpecies,
                            new KeyValuePair<Patch, long>(patch, newPopulation), mutation.AddType,
                            mutation.ParentSpecies);
                    }
                    else
                    {
                        rejectedMutations.Add(mutation.MutatedSpecies);
                    }
                }

                // For any leaf node occupied by a mutant that was rejected, restore the previous occupant.
                foreach (var (leaf, previousOccupant) in leafOccupantsBeforeMutations)
                {
                    if (leaf.Occupant != null && rejectedMutations.Contains(leaf.Occupant))
                        leaf.Occupant = previousOccupant;
                }

                return true;
            }

            default:
                throw new ArgumentOutOfRangeException();
        }

        // More steps to run
        return false;
    }

    private static void CaptureLeafOccupants(Miche node, List<(Miche Leaf, Species? Occupant)> snapshot)
    {
        if (node.IsLeafNode())
        {
            snapshot.Add((node, node.Occupant));
            return;
        }

        foreach (var child in node.Children)
        {
            CaptureLeafOccupants(child, snapshot);
        }
    }

    private static void PruneMutations(List<Mutant> addResultsTo, Species baseSpecies,
        List<Mutant> mutated, Patch patch, SimulationCache cache,
        Stack<SelectionPressure> selectionPressures)
    {
        foreach (var potentialVariant in mutated)
        {
            var combinedScores = 0.0;
            foreach (var pastPressure in selectionPressures)
            {
                // Caching a score for a species very likely to be pruned wastes memory
                var newScore = pastPressure.Score(potentialVariant.Species, patch, cache);
                var oldScore = cache.GetPressureScore(pastPressure, patch, baseSpecies);

                // Break if the mutation fails a new pressure check
                if (newScore <= 0 && oldScore > 0)
                {
                    combinedScores = -1;
                    break;
                }

                // Never prune if the mutation succeeds a new pressure check
                // Because the score cannot be compared with a parent that does not fill the same niche
                if (newScore > 0 && oldScore <= 0)
                {
                    combinedScores = 1;
                    break;
                }

                combinedScores += pastPressure.WeightedComparedScores(newScore, oldScore);
            }

            // Not pruning species that don't affect the score can inject more
            // variety into the species generated
            if (combinedScores >= 0)
            {
                addResultsTo.Add(potentialVariant);
            }
        }
    }

    private static void GetTopMutations(List<Mutant> result,
        List<Mutant> mutated, int amount, MutationSorter sorter)
    {
        result.Clear();

        try
        {
            mutated.Sort(sorter);
        }
        finally
        {
            sorter.Clear();
        }

        foreach (var tuple in mutated)
        {
            result.Add(tuple);
            if (result.Count >= amount)
                break;
        }
    }

    private void AddRandomMutations(List<Mutant> result,
        List<Mutant> mutated, int amount)
    {
        mutated.Shuffle(random);

        foreach (var tuple in mutated)
        {
            result.Add(tuple);
            if (result.Count >= amount)
                break;
        }
    }

    private void GetMutationsForSpecies(Species species, int speciesInPatch, Species? trueParent = null)
    {
        // We avoid auto-evo taking forever by skipping any (probably player) species that has far too many cells
        if (species is MulticellularSpecies { GameplayCells.Count: > Constants.AUTO_EVO_CUTOFF_CELL_COUNT })
            return;

        double totalMP = Constants.BASE_MUTATION_POINTS * worldSettings.AIMutationMultiplier;

        generateMutationsWorkingMemory.Clear();
        pressureStack.Clear();

        var inputSpecies = generateMutationsWorkingMemory.GetMutationsAtDepth(0);
        inputSpecies.Add(new Mutant(species, totalMP));

        GenerateMutations(species, miche!, 1, false, speciesInPatch, trueParent);
    }

    /// <summary>
    ///   Returns a new list of all species that have filled a predation miche to eat the provided species.
    /// </summary>
    /// <param name="result">List of species</param>
    /// <param name="micheTree">Miche tree to search</param>
    /// <param name="species">Species to search for Predation miches of</param>
    private void PredatorsOf(List<Species> result, Miche micheTree, Species species)
    {
        result.Clear();

        workMemory.Clear();
        predatorCalculationMemory2.Clear();

        micheTree.GetLeafNodes(predatorCalculationMemory2);

        foreach (var potentialMiche in predatorCalculationMemory2)
        {
            if (potentialMiche.Pressure is PredationEffectivenessPressure pressure && pressure.Prey == species)
            {
                potentialMiche.GetOccupants(workMemory);
            }
        }

        foreach (var predator in workMemory)
        {
            result.Add(predator);
        }
    }

    /// <summary>
    ///   Adds a new list of all possible species that might emerge in response to the provided pressures,
    ///   as well as a copy of the original species to <see cref="mutationsToTry"/>.
    /// </summary>
    private void GenerateMutations(Species baseSpecies, Miche currentMiche, int depth, bool lastChild,
        int speciesInPatch, Species? trueParent = null)
    {
        var baseSpeciesMutant = new Mutant(baseSpecies,
            Constants.BASE_MUTATION_POINTS * worldSettings.AIMutationMultiplier);

        var inputSpecies = generateMutationsWorkingMemory.GetMutationsAtDepth(depth - 1);

        var outputSpecies = generateMutationsWorkingMemory.GetMutationsAtDepth(depth);
        outputSpecies.Clear();
        outputSpecies.AddRange(inputSpecies);

        pressureStack.Push(currentMiche.Pressure);
        mutationSorter.Setup(baseSpecies, pressureStack);

        // TODO: avoid this temporary memory allocation somehow (this is slightly tricky as this method is called
        // recursively)
        var mutations = currentMiche.Pressure.Mutations.ToArray();
        mutations.Shuffle(random);

        bool lawk = worldSettings.LAWK;
        var maxVariants = Constants.MAX_VARIANTS_IN_MUTATIONS;

        // lower max variants for predation miches because compared to others it creates a lot of similar mutations
        if (currentMiche.Pressure is PredationEffectivenessPressure)
            maxVariants = Math.Max(maxVariants / speciesInPatch, 5);

        var halfMaxVariants = maxVariants / 2;

        foreach (var mutationStrategy in mutations)
        {
            temporaryMutations1.Clear();
            temporaryMutations1.AddRange(outputSpecies);
            temporaryMutations1.Add(baseSpeciesMutant);

            for (int i = 0; i < Constants.AUTO_EVO_MAX_MUTATION_RECURSIONS; ++i)
            {
                temporaryMutations2.Clear();

                foreach (var speciesTuple in temporaryMutations1)
                {
                    // For SelectionPressures that have a maximum score, no reason to generate mutations for species
                    // that already have the maximum score
                    var produceMutations = true;
                    if (currentMiche.Pressure.IsThresholdPressure)
                    {
                        var score = currentMiche.Pressure.Score(speciesTuple.Species, patch, cache);
                        if (score >= Constants.AUTO_EVO_THRESHOLD_MICHE_MAX_SCORE)
                            produceMutations = false;
                    }

                    List<Mutant>? mutated = null;
                    if (produceMutations)
                    {
                        // TODO: this seems like the longest part, so splitting this into multiple steps (maybe bundling
                        // up mutation strategies) would be good to have the auto-evo steps flow more smoothly
                        mutated = mutationStrategy.MutationsOf(speciesTuple.Species, speciesTuple.MP, lawk, random,
                            patch.Biome, cache);
                    }

                    if (mutated != null)
                    {
                        // Make sure the species stats are up to date as pruning will calculate scores etc.
                        foreach (var tuple in mutated)
                        {
#if DEBUG
                            if (tuple.Species.AutoEvoAttemptCache != 0)
                                throw new Exception("Mutation shouldn't have a cache number yet");
#endif

                            tuple.Species.OnAttemptedInAutoEvo(true, false);

                            // If the visual hash of a species needs to be consistent while in the cache, then this
                            // would need to be called
                            // tuple.Species.OnEdited();
                        }

                        PruneMutations(temporaryMutations2, speciesTuple.Species, mutated, patch, cache,
                            pressureStack);
                    }
                }

                temporaryMutations1.Clear();
                PruneMutations(temporaryMutations1, baseSpecies, temporaryMutations2, patch, cache, pressureStack);

                // This section is complicated to look at, but essentially:
                // If the number of temporary species going into the next round would be too many,
                // prune also the pre-mutation species, and then select the top + a random selection of all species
                // But, if the number of species falls too low after pruning,
                // fall back to selecting pre-pruning, pre-mutation species
                if (temporaryMutations1.Count + outputSpecies.Count > maxVariants)
                {
                    PruneMutations(temporaryMutations1, baseSpecies, outputSpecies, patch, cache, pressureStack);
                    GetTopMutations(temporaryMutations2, temporaryMutations1, halfMaxVariants, mutationSorter);

                    var remainingVariants = halfMaxVariants - temporaryMutations1.Count;
                    if (remainingVariants > 0)
                    {
                        temporaryMutations1.Clear();
                        GetTopMutations(temporaryMutations1, outputSpecies, remainingVariants, mutationSorter);
                        temporaryMutations2.AddRange(temporaryMutations1);
                        AddRandomMutations(temporaryMutations2, outputSpecies, halfMaxVariants);
                    }
                    else
                    {
                        AddRandomMutations(temporaryMutations2, temporaryMutations1, halfMaxVariants / 2);
                        temporaryMutations1.Clear();
                        GetTopMutations(temporaryMutations1, outputSpecies, halfMaxVariants / 2, mutationSorter);
                        temporaryMutations2.AddRange(temporaryMutations1);
                    }

                    outputSpecies.Clear();
                    outputSpecies.AddRange(temporaryMutations2);
                }
                else
                {
                    outputSpecies.AddRange(temporaryMutations1);
                }

                if (temporaryMutations1.Count == 0)
                    break;

                if (!mutationStrategy.Repeatable)
                    break;
            }
        }

        if (lastChild)
            generateMutationsWorkingMemory.ClearDepth(depth - 1);

        if (currentMiche.IsLeafNode())
        {
            lastGeneratedMutations.Clear();

            GetTopMutations(temporaryMutations1, outputSpecies, worldSettings.AutoEvoConfiguration.MutationsPerSpecies,
                mutationSorter);
            foreach (var topMutation in temporaryMutations1)
            {
                lastGeneratedMutations.Add(topMutation.Species);
            }

            var resultType = (currentMiche.Occupant == baseSpecies) ?
                RunResults.NewSpeciesType.SplitDueToMutation :
                RunResults.NewSpeciesType.FillNiche;

            foreach (var species in lastGeneratedMutations)
            {
                // If there is a designated parent species different from the base species, use that.
                if (trueParent != null)
                {
                    mutationsToTry.Add(new Mutation(trueParent, species, RunResults.NewSpeciesType.SplitDueToMutation));
                }
                else
                {
                    mutationsToTry.Add(new Mutation(baseSpecies, species, resultType));
                }
            }

            pressureStack.Pop();
        }
        else
        {
            // Prune out any results that don't improve this branch
            temporaryMutations1.Clear();
            PruneMutations(temporaryMutations1, baseSpecies, outputSpecies, patch, cache, pressureStack);
            outputSpecies.Clear();
            outputSpecies.AddRange(temporaryMutations1);

            if (outputSpecies.Count != 0)
            {
                int childCount = currentMiche.Children.Count;
                int index = 0;

                foreach (var child in currentMiche.Children)
                {
                    bool isLast = index == childCount - 1;
                    GenerateMutations(baseSpecies, child, depth + 1, isLast, speciesInPatch, trueParent);
                    ++index;
                }
            }

            pressureStack.Pop();
        }
    }

    private MulticellularSpecies? AttemptBecomingMulticellular(MicrobeSpecies baseMicrobeSpecies)
    {
        // We don't generate new Multicellular species for the player species.
        if (baseMicrobeSpecies.PlayerSpecies)
            return null;

        var organelles = baseMicrobeSpecies.Organelles;

        // Right now the only requirement for becoming multicellular is that the species has a Binding Agent.
        // (the in-gameplay requirement of having a colony of size 5 can be supposed to happen anytime)
        // If more requirements are added for the player, that should extend to auto-evo as well.
        var hasBindingFeature = false;
        var count = organelles.Count;
        for (int i = 0; i < count; ++i)
        {
            if (organelles[i].Definition.HasBindingFeature)
            {
                hasBindingFeature = true;
                break;
            }
        }

        if (!hasBindingFeature)
            return null;

        var newSpecies = baseMicrobeSpecies.GenerateMulticellularVersion(true, hexTemporaryMemory1,
            hexTemporaryMemory2, hexTemporaryMemory3, true);
        newSpecies.OnAttemptedInAutoEvo(true, false);
        return newSpecies;
    }

    private record struct Mutation(Species ParentSpecies, Species MutatedSpecies, RunResults.NewSpeciesType AddType);

    /// <summary>
    ///   Working memory used to reduce memory allocations in <see cref="GenerateMutations"/>.
    /// </summary>
    private class GenerateMutationsWorkingMemory
    {
        private readonly List<List<Mutant>> currentSpecies = new();

        public List<Mutant> GetMutationsAtDepth(int depth)
        {
            while (currentSpecies.Count <= depth)
                currentSpecies.Add(new List<Mutant>());

            var result = currentSpecies[depth];

            return result;
        }

        public void ClearDepth(int depth)
        {
            currentSpecies[depth].Clear();
        }

        public void Clear()
        {
            foreach (var speciesList in currentSpecies)
            {
                speciesList.Clear();
            }
        }
    }

    private class MutationSorter(Patch patch, SimulationCache cache) : IComparer<Mutant>
    {
        // This isn't the cleanest, but this class is just optimized for performance, so if someone forgets to set up
        // this, then bad things will happen

        // Only reused within one sort. Strength depends on the species, not the candidate's remaining MP.
        // Reference identity keeps different species instances with the same ID separate.
        private readonly Dictionary<Species, float> strengths = new(ReferenceEqualityComparer.Instance);
        private readonly List<float> baseScores = new();

        // Use the concrete Stack type to avoid allocating an enumerator in GetStrength.
        private Stack<SelectionPressure> pressures = null!;
        private Species baseSpecies = null!;

        public void Setup(Species species, Stack<SelectionPressure> selectionPressures)
        {
            pressures = selectionPressures;
            baseSpecies = species;
        }

        public void Clear()
        {
            strengths.Clear();
            baseScores.Clear();
        }

        public int Compare(Mutant x, Mutant y)
        {
            var strengthX = GetStrength(x);
            var strengthY = GetStrength(y);

            if (strengthX > strengthY)
                return -1;

            if (strengthY > strengthX)
                return 1;

            if (x.MP > y.MP)
                return -1;

            if (x.MP < y.MP)
                return 1;

            return 0;
        }

        private float GetStrength(Mutant mutant)
        {
            if (strengths.TryGetValue(mutant.Species, out var strength))
                return strength;

            strength = 0.0f;
            int index = 0;
            foreach (var pressure in pressures)
            {
                if (index == baseScores.Count)
                    baseScores.Add(cache.GetPressureScore(pressure, patch, baseSpecies));

                strength += cache.GetPressureScore(pressure, patch, mutant.Species) /
                    baseScores[index] * pressure.Weight;
                ++index;
            }

            strengths.Add(mutant.Species, strength);
            return strength;
        }
    }
}
