namespace AutoEvo;

using System;
using SharedBase.Archive;

public class MaintainCompoundPressure : SelectionPressure
{
    public const ushort SERIALIZATION_VERSION = 1;

    // Needed for translation extraction
    // ReSharper disable ArrangeObjectCreationWhenTypeEvident
    private static readonly LocalizedString NameString = new LocalizedString("MICHE_MAINTAIN_COMPOUND_PRESSURE");

    // ReSharper restore ArrangeObjectCreationWhenTypeEvident

    private readonly CompoundDefinition compound;

    public MaintainCompoundPressure(Compound compound, float weight) : base(weight, [
        AddOrganelleAnywhere.ThatCreateCompound(compound),
        RemoveOrganelle.ThatUseCompound(compound),
        AddCellWithOrganelle.ThatCreateCompound(compound),
    ])
    {
        this.compound = SimulationParameters.GetCompound(compound);
    }

    public override LocalizedString Name => NameString;

    public override ushort CurrentArchiveVersion => SERIALIZATION_VERSION;

    public override bool IsThresholdPressure => true;

    public override ArchiveObjectType ArchiveObjectType =>
        (ArchiveObjectType)ThriveArchiveObjectType.MaintainCompoundPressure;

    public static MaintainCompoundPressure ReadFromArchive(ISArchiveReader reader, ushort version,
        int referenceId)
    {
        if (version is > SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION);

        var instance = new MaintainCompoundPressure((Compound)reader.ReadInt32(), reader.ReadFloat());

        instance.ReadBasePropertiesFromArchive(reader, 1);
        return instance;
    }

    public override void WriteToArchive(ISArchiveWriter writer)
    {
        writer.Write((int)compound.ID);
        base.WriteToArchive(writer);
    }

    public override float Score(Species species, Patch patch, SimulationCache cache)
    {
        var activeProcessList = cache.GetActiveProcessList(species);
        var biomeConditions = patch.Biome;
        var resolvedTolerances = cache.GetEnvironmentalTolerances(species, biomeConditions);
        var supplyLimits = cache.GetSelfSupplyLimits(species, biomeConditions);

        var compoundUsed = 0.0f;
        var compoundCreated = 0.0f;

        foreach (var process in activeProcessList)
        {
            if (process.Process.Inputs.TryGetValue(compound, out var inputAmount))
            {
                var processSpeed = cache
                    .GetProcessMaximumSpeed(process, resolvedTolerances.ProcessSpeedModifier, biomeConditions,
                        supplyLimits).CurrentSpeed;

                compoundUsed += inputAmount * processSpeed;
            }

            if (process.Process.Outputs.TryGetValue(compound, out var outputAmount))
            {
                var processSpeed = cache
                    .GetProcessMaximumSpeed(process, resolvedTolerances.ProcessSpeedModifier, biomeConditions,
                        supplyLimits).CurrentSpeed;

                compoundCreated += outputAmount * processSpeed;
            }
        }

        // When the patch doesn't have the compound, the processes using it are limited to what the species makes
        // itself, so the used amount would always match the created amount. So the full demand is used instead.
        if (supplyLimits != null && supplyLimits.TryGetCompoundSupply(compound.ID, out var selfSupply))
            compoundUsed = selfSupply.Demand;

        if (compoundCreated <= 0 || compoundUsed <= 0)
            return 0.0f;

        return MathF.Min(compoundCreated / compoundUsed, 1);
    }

    public override float GetEnergy(Patch patch)
    {
        return 0;
    }
}
