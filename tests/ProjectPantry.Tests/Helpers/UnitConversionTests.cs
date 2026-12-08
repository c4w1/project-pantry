using ProjectPantry.Core.Helpers;
using ProjectPantry.Core.Models;

namespace ProjectPantry.Tests.Helpers;

public sealed class UnitConversionTests
{
    [Theory]
    [InlineData(1, MeasurementUnit.Pound, MeasurementUnit.Ounce, 16)]
    [InlineData(1, MeasurementUnit.Kilogram, MeasurementUnit.Gram, 1000)]
    [InlineData(1, MeasurementUnit.Cup, MeasurementUnit.Tablespoon, 16)]
    [InlineData(1, MeasurementUnit.Tablespoon, MeasurementUnit.Teaspoon, 3)]
    [InlineData(1, MeasurementUnit.Gallon, MeasurementUnit.Quart, 4)]
    [InlineData(2, MeasurementUnit.Pint, MeasurementUnit.Cup, 4)]
    [InlineData(1, MeasurementUnit.Liter, MeasurementUnit.Milliliter, 1000)]
    [InlineData(6, MeasurementUnit.Each, MeasurementUnit.Count, 6)]
    public void Converts_within_a_family(double quantity, MeasurementUnit from, MeasurementUnit to, double expected)
    {
        Assert.True(UnitConversion.TryConvert((decimal)quantity, from, to, out var result));
        Assert.Equal((decimal)expected, Math.Round(result, 6));
    }

    [Fact]
    public void Converting_to_the_same_unit_returns_the_quantity_unchanged()
    {
        Assert.True(UnitConversion.TryConvert(0.333m, MeasurementUnit.Cup, MeasurementUnit.Cup, out var result));
        Assert.Equal(0.333m, result);
    }

    [Theory]
    [InlineData(MeasurementUnit.Pound, MeasurementUnit.Cup)]
    [InlineData(MeasurementUnit.Count, MeasurementUnit.Gram)]
    [InlineData(MeasurementUnit.Milliliter, MeasurementUnit.Each)]
    public void Never_converts_between_weight_volume_and_count(MeasurementUnit from, MeasurementUnit to)
    {
        Assert.False(UnitConversion.AreConvertible(from, to));
        Assert.False(UnitConversion.TryConvert(1m, from, to, out var result));
        Assert.Equal(0m, result);
    }

    [Fact]
    public void Every_unit_belongs_to_a_family()
    {
        foreach (var unit in Enum.GetValues<MeasurementUnit>())
        {
            Assert.True(UnitConversion.TryGetFamily(unit, out _), $"{unit} has no family");
        }
    }

    [Theory]
    [InlineData(UnitFamily.Mass, "weight")]
    [InlineData(UnitFamily.Volume, "volume")]
    [InlineData(UnitFamily.Count, "count")]
    public void Family_words_are_plain(UnitFamily family, string expected) =>
        Assert.Equal(expected, UnitConversion.FamilyWord(family));
}
