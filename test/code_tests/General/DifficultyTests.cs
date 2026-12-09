namespace ThriveTest.General;

using System;
using System.Linq;
using System.Reflection;
using Xunit;

public class DifficultyTests
{
    /// <summary>
    ///   Makes sure that <see cref="DifficultyHelpers.Clone"/> doesn't forget to copy any properties, as that would
    ///   silently change settings for example when old saves are upgraded
    /// </summary>
    [Fact]
    public void Difficulty_CloneCopiesAllProperties()
    {
        var original = new CustomDifficulty();

        var properties = typeof(IDifficulty).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        Assert.NotEmpty(properties);

        // Set every property to a value different from the default so that missing copies are detected
        float nextFloat = 0.37f;
        foreach (var property in properties)
        {
            var customProperty = typeof(CustomDifficulty).GetProperty(property.Name) ??
                throw new Exception($"CustomDifficulty is missing property {property.Name}");

            object newValue = MakeDifferentValue(property.PropertyType, customProperty.GetValue(original), nextFloat);
            nextFloat += 0.11f;

            customProperty.SetValue(original, newValue);
        }

        var clone = original.Clone();

        foreach (var property in properties)
        {
            Assert.True(Equals(property.GetValue(original), property.GetValue(clone)),
                $"Difficulty clone didn't copy property {property.Name}");
        }
    }

    private static object MakeDifferentValue(Type type, object? current, float floatValue)
    {
        if (type == typeof(float))
            return floatValue;

        if (type == typeof(bool))
            return !(bool)current!;

        if (type.IsEnum)
        {
            return Enum.GetValues(type).Cast<object>().First(v => !v.Equals(current));
        }

        throw new NotSupportedException($"Unhandled difficulty property type: {type}");
    }
}
