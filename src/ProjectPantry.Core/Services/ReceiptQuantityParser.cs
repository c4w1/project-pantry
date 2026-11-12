using System.Globalization;
using System.Text.RegularExpressions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-04. Reads a quantity from a receipt entry when the receipt prints one:
/// a weighed amount ("2.13 lb @ 0.59 /lb"), a package size ("20OZ", "1/2 GAL", "18CT"),
/// an inline multipack ("6X100G"), or a multi-buy count ("2 @ 3.99").
/// </summary>
public static class ReceiptQuantityParser
{
    private const RegexOptions Options =
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant |
        RegexOptions.Multiline;

    private const string UnitPattern =
        @"FL\.?\s*OZ|OZ|LBS?|KG|GAL|ML|QT|PT|CT|PK|PACK|RL|ROLLS?|DZ|EA|G|L|B";

    private static readonly Regex Weighed = new(
        @"(?<amount>\d+(?:\.\d+)?)\s*(?<unit>LBS?|KG|OZ)\s*@",
        Options);

    /*
     * Handles package forms such as:
     *
     * 6X100g
     * 6 x 100 g
     * 4X250ML
     *
     * The total quantity is count * package size.
     */
    private static readonly Regex InlinePackageCount = new(
        $@"(?<![A-Z\d])(?<count>\d+)\s*[X×]\s*(?<amount>\d+(?:\.\d+)?)\s*(?<unit>{UnitPattern})\b",
        Options);

    private static readonly Regex DetailCount = new(
        @"^\s*(?<count>\d+)\s*(?:@|X|AT)\s*\$?\d|\bQTY\s*:?\s*(?<count>\d+)",
        Options);

    private static readonly Regex LeadingCount = new(
        @"^\s*(?<count>\d+)\s*[@X]\s+(?=[A-Z])",
        Options);

    // A multi-buy printed on the item line. ING-01 has already taken the last amount as the price,
    // so a line with no total arrives as "BANANAS 2 @".
    private static readonly Regex InlineCount = new(
        @"(?<![\d.])(?<count>\d+)\s*(?:@|X|AT)\s*\$?\d+\.\d{2}\s*$|(?<![\d.])(?<count>\d+)\s*@\s*$",
        Options);

    /*
     * A simple leading count is common on receipts:
     *
     * 1 Whole Wheat Bread Loaf
     *
     * We only use this when no more specific quantity/package
     * information is present.
     */
    private static readonly Regex SimpleLeadingCount = new(
        @"^\s*(?<count>\d+)\s+(?=[A-Z])",
        Options);

    private static readonly Regex PackageSize = new(
        $@"(?<![A-Z\d.])(?<amount>\d+/\d+|\d+(?:\.\d+)?)\s*(?<unit>{UnitPattern})\b",
        Options);

    public static ParsedQuantity? Parse(
        ReceiptLineItem item)
    {
        ArgumentNullException.ThrowIfNull(
            item);

        var detail =
            item.Detail ??
            string.Empty;

        //
        // A weighed amount is the actual amount purchased.
        //
        var weighed =
            Weighed.Match(detail);

        if (!weighed.Success)
        {
            weighed =
                Weighed.Match(
                    item.Description);
        }

        if (weighed.Success &&
            ToQuantity(
                weighed.Groups["amount"].Value,
                weighed.Groups["unit"].Value)
            is { } weight)
        {
            return weight;
        }

        //
        // Handle multipacks before generic package-size parsing.
        //
        // Example:
        //     Yogurt Multi-Pack 6X100g
        // becomes:
        //     600 grams
        //
        var inlinePackage =
            InlinePackageCount.Match(
                item.Description);

        if (inlinePackage.Success &&
            ReadCount(
                inlinePackage.Groups["count"])
            is { } inlineCount &&
            ToQuantity(
                inlinePackage.Groups["amount"].Value,
                inlinePackage.Groups["unit"].Value)
            is { } individualPackage)
        {
            return individualPackage with
            {
                Quantity =
                    individualPackage.Quantity *
                    inlineCount
            };
        }

        var detailCount =
            ReadCount(
                DetailCount.Match(
                    detail));

        var leadingSpecialCount =
            ReadCount(
                LeadingCount.Match(
                    item.Description));

        var count =
            detailCount ??
            ReadCount(
                DetailCount.Match(
                    item.Description)) ??
            leadingSpecialCount ??
            ReadCount(
                InlineCount.Match(
                    item.Description));

        var size =
            PackageSize.Match(
                item.Description);

        var package =
            size.Success
                ? ToQuantity(
                    size.Groups["amount"].Value,
                    size.Groups["unit"].Value)
                : null;

        if (package is not null)
        {
            return count is { } packageCount
                ? package with
                {
                    Quantity =
                        package.Quantity *
                        packageCount
                }
                : package;
        }

        if (count is { } explicitCount)
        {
            return new ParsedQuantity(
                explicitCount,
                MeasurementUnit.Count);
        }

        //
        // Finally, use a plain leading receipt quantity if the
        // product has no weight/package quantity of its own.
        //
        // Example:
        //     1 Whole Wheat Bread Loaf
        // -> 1 Count
        //
        var simpleCount =
            ReadCount(
                SimpleLeadingCount.Match(
                    item.Description));

        if (simpleCount is { } itemCount)
        {
            return new ParsedQuantity(
                itemCount,
                MeasurementUnit.Count);
        }

        return null;
    }

    private static int? ReadCount(
        Match match)
    {
        if (!match.Success)
        {
            return null;
        }

        return ReadCount(
            match.Groups["count"]);
    }

    private static int? ReadCount(
        Group group)
    {
        return group.Success &&
               int.TryParse(
                   group.Value,
                   NumberStyles.None,
                   CultureInfo.InvariantCulture,
                   out var count) &&
               count > 0
            ? count
            : null;
    }

    private static ParsedQuantity? ToQuantity(
        string amountText,
        string unitText)
    {
        if (ParseAmount(amountText)
                is not { } amount ||
            amount <= 0)
        {
            return null;
        }

        var unit =
            Regex.Replace(
                unitText.ToUpperInvariant(),
                @"[\s.]",
                string.Empty);

        return unit switch
        {
            "OZ" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Ounce),

            "FLOZ" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.FluidOunce),

            "LB" or "LBS" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Pound),

            "KG" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Kilogram),

            "G" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Gram),

            "GAL" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Gallon),

            "L" or "B" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Liter),

            "ML" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Milliliter),

            "QT" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Quart),

            "PT" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Pint),

            "EA" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Each),

            "DZ" =>
                new ParsedQuantity(
                    amount * 12,
                    MeasurementUnit.Count),

            "CT" or
            "PK" or
            "PACK" or
            "RL" or
            "ROLL" or
            "ROLLS" =>
                new ParsedQuantity(
                    amount,
                    MeasurementUnit.Count),

            _ =>
                null
        };
    }

    private static decimal? ParseAmount(
        string text)
    {
        var slash =
            text.IndexOf('/');

        if (slash < 0)
        {
            return decimal.TryParse(
                text,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var value)
                ? value
                : null;
        }

        return decimal.TryParse(
                   text[..slash],
                   NumberStyles.None,
                   CultureInfo.InvariantCulture,
                   out var numerator)
               &&
               decimal.TryParse(
                   text[(slash + 1)..],
                   NumberStyles.None,
                   CultureInfo.InvariantCulture,
                   out var denominator)
               &&
               denominator != 0
            ? numerator / denominator
            : null;
    }
}