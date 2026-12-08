namespace AutoEvo;

using System;
using SharedBase.Archive;

public class ReproductionSuccessPressure : SelectionPressure
{
    public const ushort SERIALIZATION_VERSION = 1;

    // Needed for translation extraction
    // ReSharper disable ArrangeObjectCreationWhenTypeEvident
    private static readonly LocalizedString NameString = new LocalizedString("REPRODUCTION_SUCCESS_PRESSURE");

    // ReSharper restore ArrangeObjectCreationWhenTypeEvident

    public ReproductionSuccessPressure(float weight) : base(weight, [])
    {
    }

    public override LocalizedString Name => NameString;

    public override ushort CurrentArchiveVersion => SERIALIZATION_VERSION;

    public override ArchiveObjectType ArchiveObjectType =>
        (ArchiveObjectType)ThriveArchiveObjectType.ReproductionSuccessPressure;

    public static ReproductionSuccessPressure ReadFromArchive(ISArchiveReader reader, ushort version,
        int referenceId)
    {
        if (version is > SERIALIZATION_VERSION or <= 0)
            throw new InvalidArchiveVersionException(version, SERIALIZATION_VERSION);

        var instance = new ReproductionSuccessPressure(reader.ReadFloat());

        instance.ReadBasePropertiesFromArchive(reader, 1);
        return instance;
    }

    public override float Score(Species species, Patch patch, SimulationCache cache)
    {
        if (species is MicrobeSpecies)
        {
            return 1.0f;
        }

        if (species is not MulticellularSpecies multicellularSpecies)
        {
            throw new ArgumentException("Wrong type of Species passed to Microbe/Multicellular Species miche tree");
        }

        // For now, we just give each non-default reproduction type a bonus to score. In the longer term, we want to
        // replace this with more interesting scoring relevant to gameplay situations, but these should at least
        // encourage the player and auto-evo to use and upgrade one of the non-default systems.
        return multicellularSpecies.ReproductionMethod switch
        {
            MulticellularReproductionMethod.Budding => 1.0f,
            MulticellularReproductionMethod.MassBudding => 1.0f +
                0.3f * ((float)multicellularSpecies.MassBuddingCellCount /
                    multicellularSpecies.ModifiableEditorCells.Count),
            MulticellularReproductionMethod.Sporulation =>
                ScoreSingleCell(multicellularSpecies.ModifiableSporeCellType),
            MulticellularReproductionMethod.SexualIsogamy =>
                ScoreSingleCell(multicellularSpecies.ModifiableGameteTypeA),
            MulticellularReproductionMethod.SexualAnisogamy => ScoreGametePair(
                multicellularSpecies.ModifiableGameteTypeA, multicellularSpecies.ModifiableGameteTypeB),
            _ => 1.0f,
        };
    }

    public override float GetEnergy(Patch patch)
    {
        return 0;
    }

    private static float ScoreSingleCell(CellType? cell)
    {
        // Editor prediction can run before the player selects the reproductive cell.
        if (cell == null)
            return 0.0f;

        // Speed helps the cell reach new places. Storage lets it carry resources and survive adverse conditions.
        var speed = GetSpeed(cell);
        var storage = GetNominalStorage(cell);
        return ScoreFromSpeedAndStorage(speed, MathF.Pow(storage + 1, 0.8f) - 1);
    }

    private static float ScoreGametePair(CellType? gameteA, CellType? gameteB)
    {
        if (gameteA == null || gameteB == null)
            return 0.0f;

        // Taking the faster gamete allows one to specialise in movement.
        var speed = Math.Max(GetSpeed(gameteA), GetSpeed(gameteB));

        // Assume resources from both gametes carry over, even before gameplay fully models this.
        var storage = 0.5f * (GetNominalStorage(gameteA) + GetNominalStorage(gameteB));
        return ScoreFromSpeedAndStorage(speed, storage);
    }

    private static float GetSpeed(CellType cell)
    {
        return MicrobeInternalCalculations.CalculateSpeed(cell.ModifiableOrganelles, cell.MembraneType,
            cell.MembraneRigidity, cell.IsBacteria, cell.CellTypeSpecializationBonus, useEstimate: true);
    }

    private static float GetNominalStorage(CellType cell)
    {
        return MicrobeInternalCalculations.GetTotalNominalCapacity(cell.ModifiableOrganelles,
            cell.CellTypeSpecializationBonus);
    }

    private static float ScoreFromSpeedAndStorage(float speed, float effectiveStorage)
    {
        var score = 1.0f;
        score += Math.Min(speed, Constants.AUTO_EVO_REPRODUCTION_MODE_MAX_SPEED) * 0.1f;
        score += Math.Min(effectiveStorage, Constants.AUTO_EVO_REPRODUCTION_MODE_MAX_STORAGE) * 0.1f;
        return score;
    }
}
