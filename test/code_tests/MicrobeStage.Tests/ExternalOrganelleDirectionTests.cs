namespace ThriveTest.MicrobeStage;

using Components;
using Godot;
using Xunit;

/// <summary>
///   Tests that externally positioned organelles (like flagella and pili) get a direction that matches what the
///   player sees in the editor
/// </summary>
public class ExternalOrganelleDirectionTests
{
    private const float Tolerance = 0.0001f;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ExternalOrganelle_AtOriginRotationMatchesEditor(int orientation)
    {
        var direction = CellPropertiesHelpers.CalculateExternalOrganelleDirectionToMiddle(new Hex(0, 0), orientation);

        Assert.True(direction.Length() > 0.5f);

        var gameRotation = CellPropertiesHelpers.CalculateExternalOrganelleRotation(direction);
        var editorRotation = MathUtils.CreateRotationForOrganelle(orientation);

        AssertVectorsEqual(editorRotation * Vector3.Forward, gameRotation * Vector3.Forward);
        AssertVectorsEqual(editorRotation * Vector3.Right, gameRotation * Vector3.Right);
    }

    [Fact]
    public void ExternalOrganelle_LegacyOrientationMatchesOldDefault()
    {
        // Before the rotation was considered, organelles at the origin were always treated as if they were at the
        // back of the cell (direction to middle was forward)
        var direction = CellPropertiesHelpers.CalculateExternalOrganelleDirectionToMiddle(new Hex(0, 0),
            OrganelleTemplate.ORIGIN_EXTERNAL_LEGACY_ORIENTATION);

        AssertVectorsEqual(Vector3.Forward, direction);
    }

    [Fact]
    public void ExternalOrganelle_AtOriginAxisAlignedRotationsAreExact()
    {
        // Any sideways component here makes flagella use ATP for no thrust when moving sideways
        // (so must match exactly)
        Assert.Equal(Vector3.Back,
            CellPropertiesHelpers.CalculateExternalOrganelleDirectionToMiddle(new Hex(0, 0), 0));
        Assert.Equal(Vector3.Forward,
            CellPropertiesHelpers.CalculateExternalOrganelleDirectionToMiddle(new Hex(0, 0), 3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ExternalOrganelle_AtOriginOpposingRotationsCancelExactly(int orientation)
    {
        var direction = CellPropertiesHelpers.CalculateExternalOrganelleDirectionToMiddle(new Hex(0, 0), orientation);
        var opposite =
            CellPropertiesHelpers.CalculateExternalOrganelleDirectionToMiddle(new Hex(0, 0), orientation + 3);

        Assert.Equal(Vector3.Zero, direction + opposite);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -2)]
    [InlineData(-1, 1)]
    public void ExternalOrganelle_NotAtOriginIgnoresRotation(int q, int r)
    {
        var hex = new Hex(q, r);
        var expected = -Hex.AxialToCartesian(hex);

        for (int orientation = 0; orientation < 6; ++orientation)
        {
            AssertVectorsEqual(expected,
                CellPropertiesHelpers.CalculateExternalOrganelleDirectionToMiddle(hex, orientation));
        }
    }

    private static void AssertVectorsEqual(Vector3 expected, Vector3 actual)
    {
        Assert.True(expected.IsEqualApprox(actual) || (expected - actual).Length() < Tolerance,
            $"Expected {expected} but got {actual}");
    }
}
