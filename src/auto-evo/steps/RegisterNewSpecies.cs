namespace AutoEvo;

using System.Collections.Generic;

/// <summary>
///   Step that selects the best mutation for each species and registers all new species in results
/// </summary>
/// <remarks>
///   <para>
///     This uses the miche tree occupants to find out which species went extinct, so this must run after all
///     <see cref="ModifyExistingSpecies"/> steps have finished. This changes the modifiable miche trees by putting
///     back the parent species in place of the mutations that are applied to them. So later steps won't see those
///     mutated species as occupants. This must only be ran once per run, as running this again on the same results
///     would add the mutation populations again and would use the already changed miche trees.
///   </para>
/// </remarks>
public class RegisterNewSpecies : IRunStep
{
    private readonly GameWorld world;
    private readonly HashSet<Species> oldSpecies;

    public RegisterNewSpecies(GameWorld world, HashSet<Species> oldSpecies)
    {
        this.world = world;
        this.oldSpecies = oldSpecies;
    }

    public int TotalSteps => 1;
    public bool CanRunConcurrently => false;

    public bool RunStep(RunResults results)
    {
        var currentSpecies = new HashSet<Species>();
        foreach (var patch in world.Map.Patches)
        {
            results.GetModifiableMicheForPatch(patch.Value).GetOccupants(currentSpecies);
        }

        var extinctSpecies = new HashSet<Species>();
        var handledSpecies = new HashSet<Species>();

        foreach (var species in oldSpecies)
        {
            if (!currentSpecies.Contains(species))
                extinctSpecies.Add(species);
        }

        var modifiedSpecies = results.GetPossibleSpeciesList();
        Dictionary<Species, Species>? selectedParentMutations = null;

        // Look through the extinct species and find their best modified variant to make it into that species' mutation
        foreach (var extinct in extinctSpecies)
        {
            if (extinct.PlayerSpecies)
                continue;

            RunResults.PossibleSpecies? bestSpecies = null;
            var bestPopulation = 0L;

            foreach (var species in modifiedSpecies)
            {
                if (species.ParentSpecies == extinct)
                {
                    var speciesPopulation = species.InitialPopulationInPatches.Value;
                    if (speciesPopulation > bestPopulation)
                    {
                        bestSpecies = species;
                        bestPopulation = speciesPopulation;
                    }
                }
            }

            if (bestSpecies != null)
            {
                // If the mutant species is in the same Stage as the parent, it can be applied as a mutation
                if (bestSpecies.Value.Species.GetType() == extinct.GetType())
                {
                    results.AddMutationResultForSpecies(extinct, bestSpecies.Value.Species,
                        bestSpecies.Value.InitialPopulationInPatches);

                    handledSpecies.Add(bestSpecies.Value.Species);
                    selectedParentMutations ??= new Dictionary<Species, Species>(ReferenceEqualityComparer.Instance);
                    selectedParentMutations.Add(bestSpecies.Value.Species, extinct);

                    continue;
                }

                // If the mutant transitions to a new Stage, it cannot be applied to the parent species as a mutation.
                // If it is the best mutant, it will still inherit the parent's population, but the parent species
                // will simply go extinct.
                if (handledSpecies.Add(bestSpecies.Value.Species))
                {
                    results.AddNewSpecies(bestSpecies.Value.Species,
                        bestSpecies.Value.InitialPopulationInPatches, bestSpecies.Value.AddType,
                        extinct, true);
                }
            }
        }

        // Add other mutations as full new species (that split off)
        foreach (var species in modifiedSpecies)
        {
            if (handledSpecies.Add(species.Species))
            {
                results.AddNewSpecies(species.Species, species.InitialPopulationInPatches, species.AddType,
                    species.ParentSpecies, false);
            }
        }

        // For any occupant species that ends up being applied as a mutation to its parent species,
        // transfer its "occupant slot" to that parent species.
        if (selectedParentMutations != null)
        {
            foreach (var patch in world.Map.Patches)
            {
                ApplySelectedParentMutations(results.GetModifiableMicheForPatch(patch.Value), selectedParentMutations);
            }
        }

        return true;
    }

    private static void ApplySelectedParentMutations(Miche miche, Dictionary<Species, Species> selectedParentMutations)
    {
        if (miche.IsLeafNode())
        {
            if (miche.Occupant != null && selectedParentMutations.TryGetValue(miche.Occupant, out var parent))
                miche.Occupant = parent;

            return;
        }

        foreach (var child in miche.Children)
        {
            ApplySelectedParentMutations(child, selectedParentMutations);
        }
    }
}
