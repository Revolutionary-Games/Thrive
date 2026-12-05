namespace AutoEvo;

using System;
using System.Collections.Generic;
using System.Linq;
using static CommonMutationFunctions;

/// <summary>
///   Adds a random, valid organelle to a valid position. Doesn't place multicellular or later organelles.
/// </summary>
public class AddOrganelleAnywhere : IMutationStrategy<Species>
{
    private readonly Direction direction;
    private readonly OrganelleDefinition[] allOrganelles;

    public AddOrganelleAnywhere(Func<OrganelleDefinition, bool> criteria, Direction direction = Direction.Neutral)
    {
        allOrganelles = SimulationParameters.Instance.GetAllOrganelles().Where(criteria).Where(IsOrganelleValid)
            .ToArray();

        this.direction = direction;
    }

    public bool Repeatable => true;

    // Formatter and inspect code disagree here.
    // ReSharper disable InvokeAsExtensionMethod
    public static AddOrganelleAnywhere ThatUseCompound(CompoundDefinition compound,
        Direction direction = Direction.Neutral)
    {
        return new AddOrganelleAnywhere(
            organelle => Enumerable.Any(organelle.RunnableProcesses, proc => proc.Process.Inputs.ContainsKey(compound)),
            direction);
    }

    public static AddOrganelleAnywhere ThatUseCompound(Compound compound, Direction direction
        = Direction.Neutral)
    {
        var compoundResolved = SimulationParameters.GetCompound(compound);

        return ThatUseCompound(compoundResolved, direction);
    }

    public static AddOrganelleAnywhere ThatCreateCompound(CompoundDefinition compound,
        Direction direction = Direction.Neutral)
    {
        return new AddOrganelleAnywhere(organelle =>
                Enumerable.Any(organelle.RunnableProcesses, proc => proc.Process.Outputs.ContainsKey(compound)),
            direction);
    }

    public static AddOrganelleAnywhere ThatCreateCompound(Compound compound,
        Direction direction = Direction.Neutral)
    {
        var compoundResolved = SimulationParameters.GetCompound(compound);

        return ThatCreateCompound(compoundResolved, direction);
    }

    public static AddOrganelleAnywhere ThatConvertBetweenCompounds(CompoundDefinition fromCompound,
        CompoundDefinition toCompound,
        Direction direction = Direction.Neutral)
    {
        return new AddOrganelleAnywhere(organelle => Enumerable.Any(organelle.RunnableProcesses, proc =>
            proc.Process.Inputs.ContainsKey(fromCompound) &&
            proc.Process.Outputs.ContainsKey(toCompound)), direction);
    }

    // ReSharper restore InvokeAsExtensionMethod

    public static AddOrganelleAnywhere ThatConvertBetweenCompounds(Compound fromCompound, Compound toCompound,
        Direction direction = Direction.Neutral)
    {
        var fromCompoundResolved = SimulationParameters.GetCompound(fromCompound);
        var toCompoundResolved = SimulationParameters.GetCompound(toCompound);

        return ThatConvertBetweenCompounds(fromCompoundResolved, toCompoundResolved, direction);
    }

    public List<Mutant>? MutationsOf(Species baseSpecies, double mp, bool lawk,
        Random random, BiomeConditions biomeToConsider, SimulationCache cache)
    {
        return GenerateOrganelleAdditionMutants(baseSpecies, mp, lawk, random);
    }

    internal List<Mutant>? GenerateOrganelleAdditionMutants(Species baseSpecies, double mp, bool lawk, Random random)
    {
        if (baseSpecies is not MicrobeSpecies baseMicrobeSpecies)
            return null;

        if (mp < Constants.ORGANELLE_CHEAPEST_COST)
            return null;

        var candidateCount = Math.Min(allOrganelles.Length, Constants.AUTO_EVO_ORGANELLE_ADD_ATTEMPTS);
        Span<int> candidateIndices = stackalloc int[candidateCount];
        SelectCandidateIndices(allOrganelles.Length, candidateIndices, random);

        var mutated = new List<Mutant>();

        // TODO: reuse this memory somehow
        var workMemory1 = new List<Hex>();
        var workMemory2 = new List<Hex>();
        var workMemory3 = new HashSet<Hex>();

        // Iterate randomly selected organelles
        foreach (var i in candidateIndices)
        {
            var organelle = allOrganelles[i];

            if (organelle.MPCost > mp)
                continue;

            // Important to not accidentally add non-LAWK organelles in a LAWK game
            if (!organelle.LAWK && lawk)
                continue;

            if (organelle.RequiresNucleus && baseMicrobeSpecies.IsBacteria)
                continue;

            if (organelle.IsIncompatibleWithMembrane(baseMicrobeSpecies.MembraneType))
                continue;

            // Don't add duplicate unique organelles
            if (organelle.Unique && baseMicrobeSpecies.Organelles.Select(x => x.Definition).Contains(organelle))
                continue;

            var newSpecies = (MicrobeSpecies)baseSpecies.Clone();

            // In the rare case that adding the organelle fails, this can skip adding it to be tested as the species
            // is not any different
            if (AddOrganelle(organelle, direction, newSpecies, workMemory1, workMemory2, workMemory3, random))
            {
                mutated.Add(new Mutant(newSpecies, mp - organelle.MPCost));
            }
        }

        return mutated;
    }

    /// <summary>
    ///   Macroscopic, multicellular, and non-placeable organelles are invalid and so won't be considered.
    /// </summary>
    private static bool IsOrganelleValid(OrganelleDefinition organelle)
    {
        // TODO: allow placement of multicellular organelles in the appropriate stages.
        return organelle.AutoEvoCanPlace &&
            organelle.EditorButtonGroup != OrganelleDefinition.OrganelleGroup.Multicellular &&
            organelle.EditorButtonGroup != OrganelleDefinition.OrganelleGroup.Macroscopic;
    }
}
