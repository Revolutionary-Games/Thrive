namespace ThriveTest.MulticellularStage.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

public class CellBodyPlanInternalCalculationsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AdjacencySpecializationBonus_CavitiesDoubleOnlyTheBonusTheyGive(bool receiverIsCavity,
        bool neighbourIsCavity)
    {
        var type = CreateTestCellType();
        var layout = new IndividualHexLayout<CellTemplate>();
        var receiver = AddCell(layout, type, new Hex(0, 0), receiverIsCavity);
        var neighbour = AddCell(layout, type, new Hex(1, 0), neighbourIsCavity);
        AddCell(layout, type, new Hex(-1, 0));

        // Neither a different cell type nor a distant cell of the same type should contribute.
        AddCell(layout, CreateTestCellType(), new Hex(0, 1), true);
        AddCell(layout, type, new Hex(4, 0), true);

        var readonlyLayout = new ReadonlyIndividualLayoutAdapter<CellTemplate, IReadOnlyCellTemplate>(layout);
        var cells = layout.AsModifiable().ToList();
        var expectedReceiverBonus = 1 + Constants.CELL_ADJACENCY_SPECIALIZATION_BONUS *
            (1 + (neighbourIsCavity ? 2 : 1));
        var expectedNeighbourBonus = 1 + Constants.CELL_ADJACENCY_SPECIALIZATION_BONUS *
            (receiverIsCavity ? 2 : 1);

        Assert.Equal(expectedReceiverBonus,
            CellBodyPlanInternalCalculations.GetAdjacencySpecializationBonusFromBodyPlan(receiver, readonlyLayout), 6);
        Assert.Equal(expectedReceiverBonus,
            CellBodyPlanInternalCalculations.GetAdjacencySpecializationBonusFromBodyPlan(receiver, cells), 6);
        Assert.Equal(expectedNeighbourBonus,
            CellBodyPlanInternalCalculations.GetAdjacencySpecializationBonusFromBodyPlan(neighbour, readonlyLayout), 6);
        Assert.Equal(expectedNeighbourBonus,
            CellBodyPlanInternalCalculations.GetAdjacencySpecializationBonusFromBodyPlan(neighbour, cells), 6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CavitySupport_CountsOnlyOccupiedNeighbourPositions(bool neighboursAreCavities)
    {
        var type = CreateTestCellType();
        var layout = new IndividualHexLayout<CellTemplate>();
        var centre = new Hex(7, -9);
        AddCell(layout, type, centre, true);
        var offsets = Hex.HexNeighbourOffset.Values.ToList();

        Assert.InRange(Constants.CAVITY_CELL_MINIMUM_NEIGHBOURS, 1, offsets.Count);

        // Cells farther away must not provide support, even when there are enough of them.
        foreach (var offset in offsets)
            AddCell(layout, type, centre + offset + offset);

        for (int i = 0; i <= offsets.Count; ++i)
        {
            Assert.Equal(i >= Constants.CAVITY_CELL_MINIMUM_NEIGHBOURS,
                CellBodyPlanInternalCalculations.HasEnoughCavityNeighbours(centre, layout));

            if (i < offsets.Count)
                AddCell(layout, type, centre + offsets[i], neighboursAreCavities);
        }
    }

    [Fact]
    public void CavitySupport_RequiresEnoughNeighboursForEveryCavity()
    {
        var type = CreateTestCellType();
        var layout = new IndividualHexLayout<CellTemplate>();
        var offsets = Hex.HexNeighbourOffset.Values.ToList();
        Assert.InRange(Constants.CAVITY_CELL_MINIMUM_NEIGHBOURS, 1, offsets.Count);
        Assert.False(CellBodyPlanInternalCalculations.HasUnsupportedCavities(layout));

        // Ordinary cells can have fewer neighbours than the cavity support requirement.
        var first = AddCell(layout, type, new Hex(0, 0));
        Assert.False(CellBodyPlanInternalCalculations.HasUnsupportedCavities(layout));
        first.IsCavity = true;
        Assert.True(CellBodyPlanInternalCalculations.HasUnsupportedCavities(layout));

        for (int i = 0; i < Constants.CAVITY_CELL_MINIMUM_NEIGHBOURS; ++i)
            AddCell(layout, type, first.Position + offsets[i]);

        Assert.False(CellBodyPlanInternalCalculations.HasUnsupportedCavities(layout));

        // A supported cavity must not hide another cavity that is just below the requirement.
        var second = AddCell(layout, type, new Hex(10, -4), true);
        for (int i = 0; i < Constants.CAVITY_CELL_MINIMUM_NEIGHBOURS - 1; ++i)
            AddCell(layout, type, second.Position + offsets[i]);

        Assert.True(CellBodyPlanInternalCalculations.HasUnsupportedCavities(layout));
        AddCell(layout, type, second.Position + offsets[Constants.CAVITY_CELL_MINIMUM_NEIGHBOURS - 1]);
        Assert.False(CellBodyPlanInternalCalculations.HasUnsupportedCavities(layout));
    }

    [Fact]
    public void CalculateFinalColonyRotation_AppliesCellCountAsPenalty()
    {
        const float averageCellRotationSpeed = 2.0f;

        var singleCellRotationSpeed =
            CellBodyPlanInternalCalculations.CalculateFinalColonyRotation(averageCellRotationSpeed, 1);
        var colonyRotationSpeed =
            CellBodyPlanInternalCalculations.CalculateFinalColonyRotation(averageCellRotationSpeed, 2);

        // Higher values are slower, so this means that colony rotation is slower than single cell rotation.
        Assert.True(colonyRotationSpeed > singleCellRotationSpeed);
    }

    [Fact]
    public void CalculateActomyosinRotationMultiplier_AppliesActomyosinCountAsBonus()
    {
        var zeroActomyosinBonus = CellBodyPlanInternalCalculations.CalculateActomyosinRotationMultiplier(0);
        var oneActomyosinBonus = CellBodyPlanInternalCalculations.CalculateActomyosinRotationMultiplier(1);
        var twoActomyosinBonus = CellBodyPlanInternalCalculations.CalculateActomyosinRotationMultiplier(2);

        // The higher the rotation value, the slower the rotation is,
        // but this bonus is used to multiply the denominator in the rotation calculation.

        // Having one Actomyosin provides a bonus, while 0 Actomyosin does not.
        Assert.True(Math.Abs(zeroActomyosinBonus - 1.0f) < float.Epsilon);
        Assert.True(1 / zeroActomyosinBonus > 1 / oneActomyosinBonus);

        // Having two Actomyosins provides more of a bonus than having one.
        Assert.True(1 / oneActomyosinBonus > 1 / twoActomyosinBonus);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Constants.ORGANISM_SIZE_PENALTY_FREE_HEXES)]
    public void SizePenalty_NoPenaltyUpToFreeHexes(int totalHexCount)
    {
        Assert.Equal(1.0f, CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(totalHexCount, 1));
    }

    [Fact]
    public void SizePenalty_StartsAtRoughlyPerHexPenalty()
    {
        var multiplier =
            CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(Constants.ORGANISM_SIZE_PENALTY_FREE_HEXES +
                1, 1);

        Assert.Equal(1 - Constants.ORGANISM_SIZE_PENALTY_PER_HEX, multiplier, 4);
    }

    [Fact]
    public void SizePenalty_GrowsFasterThanLinearlyAndStaysPositive()
    {
        float previousMultiplier = 1;
        float previousStep = 0;

        for (int extraHexes = 50; extraHexes <= Constants.ORGANISM_SIZE_PENALTY_EXPONENTIAL_SCALE + 1500;
             extraHexes += 50)
        {
            var multiplier = CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(
                Constants.ORGANISM_SIZE_PENALTY_FREE_HEXES + extraHexes, 1);

            Assert.True(multiplier <= previousMultiplier);
            Assert.True(multiplier >= Constants.ORGANISM_SIZE_PENALTY_MIN_MULTIPLIER);
            Assert.True(multiplier > 0);

            // Until the penalty gets really big, each step of the same number of hexes should take away more
            if (multiplier > 0.5f)
            {
                var step = previousMultiplier - multiplier;
                Assert.True(step > previousStep);
                previousStep = step;
            }

            previousMultiplier = multiplier;
        }

        // At the very high end the minimum should be reached
        Assert.Equal(Constants.ORGANISM_SIZE_PENALTY_MIN_MULTIPLIER, previousMultiplier);
    }

    [Fact]
    public void SizePenalty_CountsHexesOfAllCells()
    {
        var temporary1 = new List<Hex>();
        var temporary2 = new List<Hex>();

        var smallOrganelle = new OrganelleDefinition { Name = "Small", Hexes = [new Hex(0, 0)] };
        var bigOrganelle = new OrganelleDefinition { Name = "Big", Hexes = [new Hex(0, 0), new Hex(1, 0)] };

        var organelles = new OrganelleLayout<OrganelleTemplate>();
        organelles.AddFast(new OrganelleTemplate(smallOrganelle, new Hex(0, 0), 0), temporary1, temporary2);
        organelles.AddFast(new OrganelleTemplate(bigOrganelle, new Hex(0, 1), 0), temporary1, temporary2);

        // 3 hexes per cell
        var type = new CellType(organelles, new MembraneType { Name = "Dummy" });

        var layout = new IndividualHexLayout<CellTemplate>();

        Assert.Equal(0, CellBodyPlanInternalCalculations.CalculateTotalHexCount(layout));

        AddCell(layout, type, new Hex(0, 0));
        AddCell(layout, type, new Hex(1, 0), true);
        AddCell(layout, type, new Hex(-1, 0));

        Assert.Equal(9, CellBodyPlanInternalCalculations.CalculateTotalHexCount(layout));
        Assert.Equal(CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(9, 1),
            CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(layout, 1));
    }

    [Theory]
    [InlineData(0.1f)]
    [InlineData(0.5f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    public void SizePenalty_CostMultiplierScalesPenaltyStrength(float sizeCostMultiplier)
    {
        const int totalHexCount = Constants.ORGANISM_SIZE_PENALTY_FREE_HEXES + 200;

        var basePenalty = CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(totalHexCount, 1);
        var scaledPenalty =
            CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(totalHexCount, sizeCostMultiplier);

        // The multiplier works on the strength (the exponent) of the penalty
        Assert.Equal(MathF.Pow(basePenalty, sizeCostMultiplier), scaledPenalty, 5);

        if (sizeCostMultiplier < 1)
        {
            Assert.True(scaledPenalty > basePenalty);
        }
        else
        {
            Assert.True(scaledPenalty < basePenalty);
        }

        // No penalty is still no penalty with any multiplier
        Assert.Equal(1.0f,
            CellBodyPlanInternalCalculations.CalculateSizePenaltyMultiplier(Constants.ORGANISM_SIZE_PENALTY_FREE_HEXES,
                sizeCostMultiplier));
    }

    [Fact]
    public void TotalSpecialization_CombinesAllFactorsTheSameForBothLayoutTypes()
    {
        var type = CreateTestCellType();
        var layout = new IndividualHexLayout<CellTemplate>();
        var cell = AddCell(layout, type, new Hex(0, 0));
        AddCell(layout, type, new Hex(1, 0));

        var readonlyLayout = new ReadonlyIndividualLayoutAdapter<CellTemplate, IReadOnlyCellTemplate>(layout);
        var cells = layout.AsModifiable().ToList();

        const float cellTypeSpecialization = 1.5f;
        const float sizePenalty = 0.8f;
        var expected = cellTypeSpecialization * (1 + Constants.CELL_ADJACENCY_SPECIALIZATION_BONUS) * sizePenalty;

        Assert.Equal(expected, CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell,
            cellTypeSpecialization, cells, sizePenalty), 5);
        Assert.Equal(expected, CellBodyPlanInternalCalculations.GetTotalSpecializationFromBodyPlan(cell,
            cellTypeSpecialization, readonlyLayout, sizePenalty), 5);
    }

    private static CellType CreateTestCellType()
    {
        return new CellType(new OrganelleLayout<OrganelleTemplate>(), new MembraneType { Name = "Dummy" });
    }

    private static CellTemplate AddCell(IndividualHexLayout<CellTemplate> layout, CellType type, Hex position,
        bool isCavity = false)
    {
        var cell = new CellTemplate(type, position, 0, isCavity);
        layout.AddFast(new HexWithData<CellTemplate>(cell, position, 0), new List<Hex>(), new List<Hex>());
        return cell;
    }
}
