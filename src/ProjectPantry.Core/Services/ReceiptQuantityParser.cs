using System.Globalization;
using System.Text.RegularExpressions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-04. Reads a quantity from a receipt entry when the receipt prints one:
/// a weighed amount ("2.13 lb @ 0.59 /lb"), a package size ("20OZ", "1/2 GAL", "18CT"),
/// a multi-buy count ("2 @ 3.99"), or a count times a package size (2 @ 20OZ = 40 Ounce).
/// Returns null when nothing is printed: INT-02 forbids inventing a default quantity or unit.
/// </summary>
public static class ReceiptQuantityParser
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline;

    private static readonly Regex Weighed = new(@"(?<amount>\d+(?:\.\d+)?)\s*(?<unit>LBS?|KG|OZ)\s*@", Options);

    private static readonly Regex DetailCount = new(
        @"^\s*(?<count>\d+)\s*(?:@|X|AT)\s*\$?\d|\bQTY\s*:?\s*(?<count>\d+)", Options);

    private static readonly Regex LeadingCount = new(@"^\s*(?<count>\d+)\s*[@X]\s+(?=[A-Z])", Options);

    // A multi-buy printed on the item line. ING-01 has already taken the last amount as the price,
    // so a line with no total arrives as "BANANAS 2 @".
    private static readonly Regex InlineCount = new(
        @"(?<![\d.])(?<count>\d+)\s*(?:@|X|AT)\s*\$?\d+\.\d{2}\s*$|(?<![\d.])(?<count>\d+)\s*@\s*$", Options);

    private static readonly Regex PackageSize = new(
        @"(?<![A-Z\d.])(?<amount>\d+/\d+|\d+(?:\.\d+)?)\s*(?<unit>FL\.?\s*OZ|OZ|LBS?|KG|GAL|ML|QT|PT|CT|PK|PACK|RL|ROLLS?|DZ|EA|G|L)\b",
        Options);

    public static ParsedQuantity? Parse(ReceiptLineItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var detail = item.Detail ?? string.Empty;

        // A weighed amount is the quantity bought, whatever else the line says.
        var weighed = Weighed.Match(detail);
        if (!weighed.Success) weighed = Weighed.Match(item.Description);
        if (weighed.Success && ToQuantity(weighed.Groups["amount"].Value, weighed.Groups["unit"].Value) is { } weight)
            return weight;

        var count = ReadCount(DetailCount.Match(detail))
                    ?? ReadCount(DetailCount.Match(item.Description))
                    ?? ReadCount(LeadingCount.Match(item.Description))
                    ?? ReadCount(InlineCount.Match(item.Description));

        var size = PackageSize.Match(item.Description);
        var package = size.Success ? ToQuantity(size.Groups["amount"].Value, size.Groups["unit"].Value) : null;

        return (package, count) switch
        {
            ({ } p, { } c) => p with { Quantity = p.Quantity * c },
            ({ } p, null) => p,
            (null, { } c) => new ParsedQuantity(c, MeasurementUnit.Count),
            _ => null
        };
    }

    private static int? ReadCount(Match match)
        => match.Success && int.TryParse(match.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
           && count > 0
            ? count
            : null;

    private static ParsedQuantity? ToQuantity(string amountText, string unitText)
    {
        if (ParseAmount(amountText) is not { } amount || amount <= 0)
            return null;

        var unit = Regex.Replace(unitText.ToUpperInvariant(), @"[\s.]", string.Empty);
        return unit switch
        {
            "OZ" => new(amount, MeasurementUnit.Ounce),
            "FLOZ" => new(amount, MeasurementUnit.FluidOunce),
            "LB" or "LBS" => new(amount, MeasurementUnit.Pound),
            "KG" => new(amount, MeasurementUnit.Kilogram),
            "G" => new(amount, MeasurementUnit.Gram),
            "GAL" => new(amount, MeasurementUnit.Gallon),
            "L" => new(amount, MeasurementUnit.Liter),
            "ML" => new(amount, MeasurementUnit.Milliliter),
            "QT" => new(amount, MeasurementUnit.Quart),
            "PT" => new(amount, MeasurementUnit.Pint),
            "EA" => new(amount, MeasurementUnit.Each),
            "DZ" => new(amount * 12, MeasurementUnit.Count),
            "CT" or "PK" or "PACK" or "RL" or "ROLL" or "ROLLS" => new(amount, MeasurementUnit.Count),
            _ => null
        };
    }

    private static decimal? ParseAmount(string text)
    {
        var slash = text.IndexOf('/');
        if (slash < 0)
            return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

        return decimal.TryParse(text[..slash], NumberStyles.None, CultureInfo.InvariantCulture, out var numerator)
               && decimal.TryParse(text[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var denominator)
               && denominator != 0
            ? numerator / denominator
            : null;
    }
}
