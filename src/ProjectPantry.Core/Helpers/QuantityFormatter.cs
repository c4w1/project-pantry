using System.Globalization;
using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Helpers;

/// <summary>Formats quantities for display: "1.5 cups", "250 g", "3". Culture-invariant and stateless.</summary>
public static class QuantityFormatter
{
    /// <summary>
    /// Number with at most two decimals. <paramref name="roundUp"/> is for shortfalls, so a user is never
    /// told they are short by less than they really are.
    /// </summary>
    public static string Number(decimal value, bool roundUp = false)
    {
        var shown = roundUp
            ? Math.Ceiling(value * 100m) / 100m
            : Math.Round(value, 2, MidpointRounding.AwayFromZero);
        return shown.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public static string Format(decimal value, MeasurementUnit unit, bool roundUp = false)
    {
        var number = Number(value, roundUp);
        var label = Label(unit, singular: number == "1");
        return label.Length == 0 ? number : $"{number} {label}";
    }

    /// <summary>Count and Each have no label: "3" reads better than "3 Count".</summary>
    public static string Label(MeasurementUnit unit, bool singular) => unit switch
    {
        MeasurementUnit.Count or MeasurementUnit.Each => string.Empty,
        MeasurementUnit.Gram => "g",
        MeasurementUnit.Kilogram => "kg",
        MeasurementUnit.Ounce => "oz",
        MeasurementUnit.Pound => "lb",
        MeasurementUnit.Milliliter => "ml",
        MeasurementUnit.Liter => "L",
        MeasurementUnit.FluidOunce => "fl oz",
        MeasurementUnit.Teaspoon => "tsp",
        MeasurementUnit.Tablespoon => "tbsp",
        MeasurementUnit.Cup => singular ? "cup" : "cups",
        MeasurementUnit.Pint => "pt",
        MeasurementUnit.Quart => "qt",
        MeasurementUnit.Gallon => "gal",
        _ => unit.ToString(),
    };
}
