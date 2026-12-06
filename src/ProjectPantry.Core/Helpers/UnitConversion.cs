using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Helpers;

/// <summary>
/// Kinds of quantity that convert into each other. Weight never converts to volume, because
/// that needs a density per ingredient, and a count never converts to either.
/// </summary>
public enum UnitFamily
{
    Count,
    Mass,
    Volume
}

/// <summary>
/// The project's unit conversion table (US customary). Every unit stores how many base units it is:
/// Count/Each are 1 count, mass is in grams, volume is in millilitres. Pure and stateless.
/// </summary>
public static class UnitConversion
{
    private readonly record struct UnitInfo(UnitFamily Family, decimal PerBase);

    private static readonly Dictionary<MeasurementUnit, UnitInfo> Table = new()
    {
        [MeasurementUnit.Count] = new UnitInfo(UnitFamily.Count, 1m),
        [MeasurementUnit.Each] = new UnitInfo(UnitFamily.Count, 1m),

        [MeasurementUnit.Gram] = new UnitInfo(UnitFamily.Mass, 1m),
        [MeasurementUnit.Kilogram] = new UnitInfo(UnitFamily.Mass, 1000m),
        [MeasurementUnit.Ounce] = new UnitInfo(UnitFamily.Mass, 28.349523125m),
        [MeasurementUnit.Pound] = new UnitInfo(UnitFamily.Mass, 453.59237m),

        [MeasurementUnit.Milliliter] = new UnitInfo(UnitFamily.Volume, 1m),
        [MeasurementUnit.Liter] = new UnitInfo(UnitFamily.Volume, 1000m),
        [MeasurementUnit.FluidOunce] = new UnitInfo(UnitFamily.Volume, 29.5735295625m),
        [MeasurementUnit.Teaspoon] = new UnitInfo(UnitFamily.Volume, 4.92892159375m),
        [MeasurementUnit.Tablespoon] = new UnitInfo(UnitFamily.Volume, 14.78676478125m),
        [MeasurementUnit.Cup] = new UnitInfo(UnitFamily.Volume, 236.5882365m),
        [MeasurementUnit.Pint] = new UnitInfo(UnitFamily.Volume, 473.176473m),
        [MeasurementUnit.Quart] = new UnitInfo(UnitFamily.Volume, 946.352946m),
        [MeasurementUnit.Gallon] = new UnitInfo(UnitFamily.Volume, 3785.411784m),
    };

    public static bool TryGetFamily(MeasurementUnit unit, out UnitFamily family)
    {
        if (Table.TryGetValue(unit, out var info))
        {
            family = info.Family;
            return true;
        }

        family = default;
        return false;
    }

    /// <summary>True when a quantity in <paramref name="from"/> can be expressed in <paramref name="to"/>.</summary>
    public static bool AreConvertible(MeasurementUnit from, MeasurementUnit to) =>
        Table.TryGetValue(from, out var f) && Table.TryGetValue(to, out var t) && f.Family == t.Family;

    /// <summary>Converts without rounding. Returns false (and 0) when the units are in different families.</summary>
    public static bool TryConvert(decimal quantity, MeasurementUnit from, MeasurementUnit to, out decimal result)
    {
        result = 0m;
        if (!Table.TryGetValue(from, out var f) || !Table.TryGetValue(to, out var t) || f.Family != t.Family)
        {
            return false;
        }

        result = from == to ? quantity : quantity * f.PerBase / t.PerBase;
        return true;
    }

    /// <summary>Short word for a family, for user-facing messages.</summary>
    public static string FamilyWord(UnitFamily family) => family switch
    {
        UnitFamily.Mass => "weight",
        UnitFamily.Volume => "volume",
        _ => "count",
    };
}
