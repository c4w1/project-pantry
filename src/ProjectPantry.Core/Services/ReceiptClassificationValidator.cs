using System.Text.RegularExpressions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Ingestion stage 4a. Checks classifier output before anything uses it. Results are paired to the
/// requested lines by their echoed Raw text (normalized the same way as the lines), so order does not
/// matter; a result for a line that wasn't requested is ignored. Non-food results are marked NonFood
/// so the ingestor can drop them; malformed ones are Rejected with a reason. Pure, no I/O.
/// </summary>
public static class ReceiptClassificationValidator
{
    public const int MaxIngredientNameLength = 100;

    private static readonly Regex UnitNoise = new(@"[\s._-]+", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, MeasurementUnit> UnitNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["lb"] = MeasurementUnit.Pound, ["lbs"] = MeasurementUnit.Pound, ["pound"] = MeasurementUnit.Pound, ["pounds"] = MeasurementUnit.Pound,
        ["oz"] = MeasurementUnit.Ounce, ["ounce"] = MeasurementUnit.Ounce, ["ounces"] = MeasurementUnit.Ounce,
        ["floz"] = MeasurementUnit.FluidOunce, ["fluidounce"] = MeasurementUnit.FluidOunce, ["fluidounces"] = MeasurementUnit.FluidOunce,
        ["g"] = MeasurementUnit.Gram, ["gram"] = MeasurementUnit.Gram, ["grams"] = MeasurementUnit.Gram,
        ["kg"] = MeasurementUnit.Kilogram, ["kilogram"] = MeasurementUnit.Kilogram, ["kilograms"] = MeasurementUnit.Kilogram,
        ["ml"] = MeasurementUnit.Milliliter, ["milliliter"] = MeasurementUnit.Milliliter, ["milliliters"] = MeasurementUnit.Milliliter,
        ["millilitre"] = MeasurementUnit.Milliliter, ["millilitres"] = MeasurementUnit.Milliliter,
        ["l"] = MeasurementUnit.Liter, ["liter"] = MeasurementUnit.Liter, ["liters"] = MeasurementUnit.Liter,
        ["litre"] = MeasurementUnit.Liter, ["litres"] = MeasurementUnit.Liter,
        ["gal"] = MeasurementUnit.Gallon, ["gallon"] = MeasurementUnit.Gallon, ["gallons"] = MeasurementUnit.Gallon,
        ["qt"] = MeasurementUnit.Quart, ["quart"] = MeasurementUnit.Quart, ["quarts"] = MeasurementUnit.Quart,
        ["pt"] = MeasurementUnit.Pint, ["pint"] = MeasurementUnit.Pint, ["pints"] = MeasurementUnit.Pint,
        ["ct"] = MeasurementUnit.Count, ["count"] = MeasurementUnit.Count, ["pk"] = MeasurementUnit.Count,
        ["pack"] = MeasurementUnit.Count, ["pcs"] = MeasurementUnit.Count, ["piece"] = MeasurementUnit.Count,
        ["pieces"] = MeasurementUnit.Count,
        ["ea"] = MeasurementUnit.Each, ["each"] = MeasurementUnit.Each,
        ["tsp"] = MeasurementUnit.Teaspoon, ["teaspoon"] = MeasurementUnit.Teaspoon, ["teaspoons"] = MeasurementUnit.Teaspoon,
        ["tbsp"] = MeasurementUnit.Tablespoon, ["tablespoon"] = MeasurementUnit.Tablespoon, ["tablespoons"] = MeasurementUnit.Tablespoon,
        ["cup"] = MeasurementUnit.Cup, ["cups"] = MeasurementUnit.Cup
    };

    /// <summary>One outcome per distinct requested line, keyed by that line.</summary>
    public static IReadOnlyDictionary<string, ValidatedClassification> Validate(
        IReadOnlyList<string> lines,
        IReadOnlyList<ReceiptLineClassification>? results)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var byLine = new Dictionary<string, List<ReceiptLineClassification>>(StringComparer.Ordinal);
        foreach (var line in lines)
            byLine.TryAdd(line, []);

        foreach (var result in results ?? [])
        {
            if (result?.Raw is null)
                continue;
            if (byLine.TryGetValue(result.Raw, out var exact))
                exact.Add(result);
            else if (byLine.TryGetValue(ReceiptLineFilter.NormalizedKey(result.Raw), out var normalized))
                normalized.Add(result);
        }

        return byLine.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Count switch
            {
                0 => Rejected(ClassificationRejection.Missing),
                1 => Validate(pair.Value[0]),
                _ => Rejected(ClassificationRejection.Duplicate)
            },
            StringComparer.Ordinal);
    }

    public static ValidatedClassification Validate(ReceiptLineClassification result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.Confidence is < 0m or > 1m)
            return Rejected(ClassificationRejection.ConfidenceOutOfRange);

        if (!result.IsFood)
            return new ValidatedClassification(ClassificationOutcome.NonFood, Confidence: result.Confidence);

        var name = result.IngredientName?.Trim();
        if (string.IsNullOrEmpty(name))
            return Rejected(ClassificationRejection.MissingName);
        if (name.Length > MaxIngredientNameLength)
            return Rejected(ClassificationRejection.NameTooLong);

        var unitText = string.IsNullOrWhiteSpace(result.Unit) ? null : result.Unit;
        if ((result.Amount is null) != (unitText is null))
            return Rejected(ClassificationRejection.AmountUnitMismatch);

        MeasurementUnit? unit = null;
        if (result.Amount is { } amount)
        {
            if (amount <= 0m)
                return Rejected(ClassificationRejection.InvalidAmount);
            if (ParseUnit(unitText!) is not { } parsed)
                return Rejected(ClassificationRejection.UnknownUnit);
            unit = parsed;
        }

        return new ValidatedClassification(ClassificationOutcome.Accepted, name, result.Amount, unit, result.Confidence);
    }

    /// <summary>Maps a unit as a model might write it ("lbs", "fl oz", "Each", "FluidOunce").</summary>
    public static MeasurementUnit? ParseUnit(string unit)
    {
        ArgumentNullException.ThrowIfNull(unit);

        var compact = UnitNoise.Replace(unit.Trim(), string.Empty);
        if (UnitNames.TryGetValue(compact, out var known))
            return known;
        // Enum names only ("Pound", "FluidOunce"); "3" would otherwise parse as a member's number.
        return compact.Any(char.IsLetter) && Enum.TryParse<MeasurementUnit>(compact, ignoreCase: true, out var member)
               && Enum.IsDefined(member)
            ? member
            : null;
    }

    private static ValidatedClassification Rejected(ClassificationRejection reason)
        => new(ClassificationOutcome.Rejected, Rejection: reason);
}
