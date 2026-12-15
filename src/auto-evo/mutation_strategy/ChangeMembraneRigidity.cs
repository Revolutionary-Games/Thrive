namespace AutoEvo;

using System;
using System.Collections.Generic;
using static CommonMutationFunctions;

public class ChangeMembraneRigidity : IMutationStrategy<Species>
{
    public bool Lower;

    public ChangeMembraneRigidity(bool lower)
    {
        Lower = lower;
    }

    public bool Repeatable => true;

    public List<Mutant>? MutationsOf(Species baseSpecies, double mp, bool lawk,
        Random random, BiomeConditions biomeToConsider, SimulationCache cache)
    {
        if (baseSpecies is not MicrobeSpecies baseMicrobeSpecies)
            return null;

        const float change = Constants.AUTO_EVO_MUTATION_RIGIDITY_STEP;
        const float mpCost = change * 10 * 2;

        if (mp < mpCost)
            return null;

        if (Lower && baseMicrobeSpecies.MembraneRigidity == -1.0f)
            return null;

        if (!Lower && baseMicrobeSpecies.MembraneRigidity == 1.0f)
            return null;

        var newSpecies = (MicrobeSpecies)baseSpecies.Clone();

        if (Lower)
        {
            newSpecies.MembraneRigidity -= change;
        }
        else
        {
            newSpecies.MembraneRigidity += change;
        }

        newSpecies.MembraneRigidity = Math.Clamp(newSpecies.MembraneRigidity, -1, 1);

        return [new Mutant(newSpecies, mp - mpCost)];
    }
}
