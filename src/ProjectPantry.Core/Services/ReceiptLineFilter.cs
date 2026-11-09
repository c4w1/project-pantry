using System.Globalization;
using System.Text.RegularExpressions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Ingestion stage 1. Turns raw OCR text into purchased product lines: extracts lines
/// (<see cref="ReceiptLineExtractor"/>), drops non-product lines (<see cref="NonProductLineFilter"/>),
/// then reads the price, the quantity as printed and a normalized key for alias lookup. Pure, no I/O.
///
/// Quantities are kept as entered: "1.32 lb @ 2.99/lb" is 1.32 Pound and "2 @ 3.49" is 2 Count.
/// Nothing is converted or multiplied (unlike <see cref="ReceiptQuantityParser"/>), and a unit with
/// no <see cref="MeasurementUnit"/> member (DZ) gives no quantity.
/// </summary>
public static class ReceiptLineFilter
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline;

    // "1.32 lb @ 2.99/lb", "2.13 LB @ $0.59 /LB 1.26", Walmart's "2.13 lb @ 1 lb /0.59"
    private static readonly Regex Weighed = new(
        $@"(?<amount>\d+(?:\.\d+)?)\s*(?<unit>LBS?|KG|OZ)\s*@\s*(?:1\s*(?:LBS?|KG|OZ)\s*/\s*)?{MoneyGroup("unitPrice")}?(?:\s*/\s*(?:LBS?|KG|OZ))?(?:\s+{MoneyGroup("total")})?",
        Options);

    // "2 @ 3.49", "3 @ $0.89 /EA 2.67", "2 X 1.99"
    private static readonly Regex MultiBuy = new(
        $@"(?<![\d.])(?<count>\d+)\s*(?:@|X|AT)\s*{MoneyGroup("unitPrice")}(?:\s*/\s*EA)?(?:\s+{MoneyGroup("total")})?",
        Options);

    private static readonly Regex QtyCount = new(@"\bQTY\s*:?\s*(?<count>\d+)", Options);

    // "4 @ LIMES": a count printed before the product name.
    private static readonly Regex LeadingCount = new(@"^\s*(?<count>\d+)\s*[@X]\s+(?=[A-Z])", Options);

    private static readonly Regex PackageSize = new(
        @"(?<![A-Z\d.])(?<amount>\d+/\d+|\d+(?:\.\d+)?)\s*(?<unit>FL\.?\s*OZ|OZ|LBS?|KG|GAL|ML|QT|PT|CT|PK|PACK|RL|ROLLS?|DZ|EA|G|L)\b",
        Options);

    // Leftovers the extractor keeps: 4-digit PLUs and other standalone number runs.
    private static readonly Regex StandaloneCode = new(@"(?<![\w.])\d{4,}(?![\w.%])", Options);

    // Common OCR swaps inside an upper-case word (BROCC0LI, M1LK, MlLK), so a rescan gives the same key.
    private static readonly Regex OcrDigitInWord = new(@"(?<=[A-Z])[015](?=[A-Z])", Options);
    private static readonly Regex LowerLInUpperWord = new(@"(?<=[A-Z])l(?=[A-Z]|\b)", RegexOptions.CultureInvariant);

    // Walmart prints food-stamp flags between the UPC and the price ("007874202211 F", "000000004011 KF").
    private static readonly Regex TrailingTaxFlags = new(@"(?:\s+(?:KF|NF|FT|TF|TX|FN|F|N|X|T))+$", Options);

    private static readonly Regex KeyNoise = new(@"[^A-Z0-9%/.&' ]+", Options);

    private static readonly Regex Whitespace = new(@"\s+", Options);

    public static IReadOnlyList<FilteredReceiptLine> Filter(string ocrText)
    {
        ArgumentNullException.ThrowIfNull(ocrText);

        // Weighed and multi-buy items often print their price on the detail line. Move it onto the item
        // first, or the header rule would treat an unpriced first product as part of the store header.
        var lines = ReceiptLineExtractor.Extract(ocrText)
            .Select(line => line.Price is null && DetailTotal(line.Detail) is { } total ? line with { Price = total } : line)
            .ToList();

        return NonProductLineFilter.Filter(lines).Products
            .Select(ToFilteredLine)
            .Where(line => line.NormalizedKey.Any(char.IsLetter))
            .ToList();
    }

    /// <summary>
    /// Upper-case, whitespace-collapsed line text with prices, item codes and printed quantities
    /// ("2 @ 3.49", "1.32 LB @ 2.99/LB", "QTY 3") removed. Package sizes ("32OZ") stay, since they
    /// help tell products apart.
    /// </summary>
    public static string NormalizedKey(string description)
    {
        ArgumentNullException.ThrowIfNull(description);

        var text = LowerLInUpperWord.Replace(description, "I").ToUpperInvariant();
        text = Weighed.Replace(text, " ");
        text = MultiBuy.Replace(text, " ");
        text = QtyCount.Replace(text, " ");
        text = LeadingCount.Replace(text, " ");
        text = StandaloneCode.Replace(text, " ");
        text = OcrDigitInWord.Replace(text, match => match.Value switch { "0" => "O", "1" => "I", _ => "S" });
        text = KeyNoise.Replace(text, " ");
        text = Whitespace.Replace(text, " ").Trim(' ', '.', '/', '&', '\'');
        return TrailingTaxFlags.Replace(text, string.Empty);
    }

    private static FilteredReceiptLine ToFilteredLine(ReceiptLineItem line)
    {
        var (amount, unit, unitPrice) = ReadQuantity(line);
        return new FilteredReceiptLine(
            line.SequenceNumber, line.RawText, line.Description, NormalizedKey(line.Description),
            line.Price, amount, unit, unitPrice);
    }

    private static (decimal? Amount, MeasurementUnit? Unit, decimal? UnitPrice) ReadQuantity(ReceiptLineItem line)
    {
        var detail = line.Detail ?? string.Empty;

        // A weighed amount is the quantity bought, whatever else the line says.
        var weighed = Weighed.Match(detail);
        if (!weighed.Success) weighed = Weighed.Match(line.Description);
        if (weighed.Success && ToQuantity(weighed.Groups["amount"].Value, weighed.Groups["unit"].Value) is { } weight)
            return (weight.Amount, weight.Unit, Money(weighed.Groups["unitPrice"]));

        var multiBuy = MultiBuy.Match(detail);
        if (!multiBuy.Success) multiBuy = MultiBuy.Match(line.Description);
        if (Count(multiBuy) is { } count)
            return (count, MeasurementUnit.Count, Money(multiBuy.Groups["unitPrice"]));

        if ((Count(QtyCount.Match(detail)) ?? Count(QtyCount.Match(line.Description)) ?? Count(LeadingCount.Match(line.Description))) is { } printedCount)
            return (printedCount, MeasurementUnit.Count, null);

        var size = PackageSize.Match(line.Description);
        if (size.Success && ToQuantity(size.Groups["amount"].Value, size.Groups["unit"].Value) is { } package)
            return (package.Amount, package.Unit, null);

        return (null, null, null);
    }

    private static decimal? DetailTotal(string? detail)
    {
        if (string.IsNullOrEmpty(detail))
            return null;

        var weighed = Weighed.Match(detail);
        if (weighed.Success && Money(weighed.Groups["total"]) is { } weighedTotal)
            return weighedTotal;

        var multiBuy = MultiBuy.Match(detail);
        return multiBuy.Success ? Money(multiBuy.Groups["total"]) : null;
    }

    private static int? Count(Match match)
        => match.Success && int.TryParse(match.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
           && count > 0
            ? count
            : null;

    private static string MoneyGroup(string name) => $@"\$?(?<{name}>\d{{1,5}}\.\d{{2}})";

    private static decimal? Money(Group group)
        => group.Success && decimal.TryParse(group.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static (decimal Amount, MeasurementUnit Unit)? ToQuantity(string amountText, string unitText)
    {
        if (ParseAmount(amountText) is not { } amount || amount <= 0)
            return null;

        MeasurementUnit? unit = Regex.Replace(unitText.ToUpperInvariant(), @"[\s.]", string.Empty) switch
        {
            "OZ" => MeasurementUnit.Ounce,
            "FLOZ" => MeasurementUnit.FluidOunce,
            "LB" or "LBS" => MeasurementUnit.Pound,
            "KG" => MeasurementUnit.Kilogram,
            "G" => MeasurementUnit.Gram,
            "GAL" => MeasurementUnit.Gallon,
            "L" => MeasurementUnit.Liter,
            "ML" => MeasurementUnit.Milliliter,
            "QT" => MeasurementUnit.Quart,
            "PT" => MeasurementUnit.Pint,
            "EA" => MeasurementUnit.Each,
            "CT" or "PK" or "PACK" or "RL" or "ROLL" or "ROLLS" => MeasurementUnit.Count,
            _ => null   // DZ: no dozen unit, and converting to 12 Count would not be "as entered"
        };
        return unit is { } u ? (amount, u) : null;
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
