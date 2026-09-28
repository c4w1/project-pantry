namespace ProjectPantry.Core.Models;

/// <summary>
/// Unit a quantity was entered in. Stored in SQLite as its name (e.g. "Gram"),
/// so adding new members is safe; renaming or removing one breaks existing rows.
/// PAN-03 owns the final list of units and any conversions.
/// </summary>
public enum MeasurementUnit
{
    Count,
    Each,
    Gram,
    Kilogram,
    Ounce,
    Pound,
    Milliliter,
    Liter,
    FluidOunce,
    Teaspoon,
    Tablespoon,
    Cup,
    Pint,
    Quart,
    Gallon
}
