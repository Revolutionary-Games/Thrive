using System.Collections.Generic;
using Godot;

/// <summary>
///   Generic interface to allow working with microbe species and also multicellular species' individual cell types
/// </summary>
/// <remarks>
///   <para>
///     This used to be named ICellProperties but that was very closely named to
///     <see cref="Components.CellProperties"/> so this was renamed to reflect how this is used as a generic
///     information adapter on a cell type definition (similarly to <see cref="OrganelleDefinition"/>).
///   </para>
/// </remarks>
public interface ICellDefinition : IReadOnlyCellDefinition, ISimulationPhotographable
{
    public OrganelleLayout<OrganelleTemplate> ModifiableOrganelles { get; }
    public new MembraneType MembraneType { get; set; }
    public new float MembraneRigidity { get; set; }
    public new Color Colour { get; set; }
    public new bool IsBacteria { get; set; }

    public float BaseRotationSpeed { get; set; }

    /// <summary>
    ///   Returns true if this cell fills all the requirements needed to engulf.
    /// </summary>
    public bool CanEngulf { get; }

    public string FormattedName { get; }

    /// <inheritdoc cref="IReadOnlyCellTypeDefinition.CellTypeSpecializationBonus" />
    public float CellTypeSpecializationBonus { get; set; }

    /// <summary>
    ///   Repositions the cell to the origin and recalculates any properties dependent on its position.
    /// </summary>
    /// <returns>True when changes were made, false if everything was positioned well already</returns>
    public bool RepositionToOrigin();

    public void UpdateNameIfValid(string newName);
}

public interface IReadOnlyCellDefinition
{
    public IReadOnlyOrganelleLayout<IReadOnlyOrganelleTemplate> Organelles { get; }
    public MembraneType MembraneType { get; }
    public float MembraneRigidity { get; }
    public Color Colour { get; }
    public bool IsBacteria { get; }
}

public interface ICellTypeDefinition : ICellDefinition, IReadOnlyCellTypeDefinition
{
    public new int MPCost { get; set; }

    public new float CellTypeSpecializationBonus { get; }
}

public interface IReadOnlyCellTypeDefinition : IReadOnlyCellDefinition, IPlayerReadableName
{
    public int MPCost { get; }

    public string CellTypeName { get; }

    /// <summary>
    ///   If known from what cell type this cell was split from, this is the name of that type.
    /// </summary>
    public string? SplitFromTypeName { get; }

    /// <summary>
    ///   A multiplier starting from 1 and going up based on how specialized this cell type is. This is eventually
    ///   applied to <see cref="Components.BioProcesses.OverallSpeedModifier"/> and many other systems.
    ///   Does not include any adjacency bonus effects that may be applied later.
    /// </summary>
    public float CellTypeSpecializationBonus { get; }

    public float BaseHexSize
    {
        get
        {
            var size = 0.0f;

            foreach (var organelle in Organelles)
            {
                size += organelle.Definition.HexCount;
            }

            // Multicellular species should not be bacteria in the current design, but just in case:
            if (IsBacteria)
                return size * Constants.BACTERIA_CELL_SCALE;

            return size;
        }
    }
}

/// <summary>
///   General helpers for working with a general <see cref="ICellDefinition"/> type.
///   <see cref="Components.CellPropertiesHelpers"/> are related to ECS component operations.
/// </summary>
public static class GeneralCellPropertiesHelpers
{
    /// <summary>
    ///   The total compounds in the composition of all organelles
    /// </summary>
    public static Dictionary<Compound, float> CalculateTotalComposition(this ICellDefinition definition)
    {
        var result = new Dictionary<Compound, float>();

        definition.CalculateTotalComposition(result);

        return result;
    }

    /// <summary>
    ///   The total compounds in the composition of all organelles
    /// </summary>
    public static List<(Compound Compound, float Amount)> CalculateTotalCompositionList(this ICellDefinition definition)
    {
        var result = new List<(Compound Compound, float Amount)>();

        definition.CalculateTotalCompositionList(result);

        return result;
    }

    /// <summary>
    ///   The total compounds in the composition of all organelles
    /// </summary>
    public static void CalculateTotalCompositionList(this ICellDefinition definition,
        List<(Compound Compound, float Amount)> addTo)
    {
        foreach (var organelle in definition.Organelles)
        {
            foreach (var pair in organelle.Definition.InitialComposition)
            {
                var index = addTo.FindIndexByKey(pair.Key);
                if (index != -1)
                {
                    addTo[index] = (pair.Key, pair.Value + addTo[index].Amount);
                }
                else
                {
                    addTo.Add((pair.Key, pair.Value));
                }
            }
        }
    }

    public static void SetupWorldEntities(this ICellDefinition definition, IWorldSimulation worldSimulation)
    {
        // TODO: would there be a way to avoid this temporary memory allocation? This gets used each time the
        // photo studio wants to photograph a cell
        var workMemory1 = new List<Hex>();
        var workMemory2 = new List<Hex>();

        var species = new MicrobeSpecies(new MicrobeSpecies(int.MaxValue, string.Empty, string.Empty), definition,
            workMemory1, workMemory2)
        {
            // For visualization the bonus doesn't matter, but we need to set a valid value
            CellTypeSpecializationBonus = 1,
        };

        species.SetupWorldEntities(worldSimulation);
    }

    public static Vector3 CalculatePhotographDistance(IWorldSimulation worldSimulation)
    {
        return ((MicrobeVisualOnlySimulation)worldSimulation).CalculateMicrobePhotographDistance();
    }

    /// <summary>
    ///   Replaces the contents of <paramref name="result"/> with the composition of this cell's organelles.
    /// </summary>
    internal static void CalculateTotalComposition(this ICellDefinition definition, Dictionary<Compound, float> result)
    {
        result.Clear();

        foreach (var organelle in definition.Organelles)
        {
            result.Merge(organelle.Definition.InitialComposition);
        }
    }
}
