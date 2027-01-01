using System;
using Godot;

/// <summary>
///   Utility extensions for Godot vector types
/// </summary>
public static class VectorUtils
{
    public static Vector2 AsFloats(this in Vector2I vector)
    {
        return new Vector2(vector.X, vector.Y);
    }

    public static Vector2I RoundedInt(this in Vector2 vector2)
    {
        return new Vector2I(MathUtils.RoundToInt(vector2.X), MathUtils.RoundToInt(vector2.Y));
    }

    public static float SumOfAbsoluteCoordinates(this in Vector3 vector)
    {
        return MathF.Abs(vector.X) + MathF.Abs(vector.Y) + MathF.Abs(vector.Z);
    }
}
