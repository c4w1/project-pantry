using System.Globalization;
using System.Text.RegularExpressions;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-01. Splits INT-01 OCR output into candidate receipt entries, one per printed line.
/// Each line's price, tax flags and item codes are separated from its description. Weight and
/// multi-buy lines printed under an item ("2.13 lb @ 0.59 /lb", "2 @ 3.99") are attached to that
/// item as Detail. Totals, payment and store lines are still returned; ING-02 removes them.
/// </summary>
public static class ReceiptLineExtractor
{
    private const RegexOptions Options =
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant;

    // Letters printed beside a price to mark tax/food-stamp status (Walmart N/F/X/KF, Target NF/T, Costco A/E).
    private const string TaxFlag =
        "(?:KF|NF|FT|TF|TX|FN|N|F|T|X|A|E|B|S)";

    /*
     * Receipt OCR commonly confuses a decimal point with a comma:
     *
     *   $5.49 -> $5,49
     *
     * It can also introduce spaces:
     *
     *   $8.99 -> $8 ,99
     *
     * Accept both "." and "," and optional whitespace around the
     * decimal separator.
     */
    private static readonly Regex TrailingPrice = new(
        $@"(?:^|\s+)(?:{TaxFlag}\s+)?(?<neg>-)?\$?(?<whole>\d{{1,5}})\s*[\.,]\s*(?<cents>\d{{2}})(?<trailingNeg>-)?(?:\s+{TaxFlag})?\s*$",
        Options);

    // UPCs, PLUs and store item numbers: a standalone run of 5-14 digits.
    private static readonly Regex ItemCode = new(
        @"(?<![\w.,])\d{5,14}(?![\w.,%])",
        Options);

    // A tax flag left behind an item code once OCR has moved the price to a line of its own.
    private static readonly Regex FlagAfterItemCode = new(
        $@"(?<=(?<![\w.,])\d{{5,14}})\s+{TaxFlag}\s*$",
        Options);

    // The amount printed after a unit price is what the item cost: "2 @ 3.49 6.98", "2.13 LB @ $0.59 /LB 1.26".
    private static readonly Regex DetailTotal = new(
        @"(?:@|X|AT)\s*(?:1\s*[A-Z]+\s*/\s*)?\$?\d+\.\d{2}(?:\s*/\s*[A-Z]+)?\s+\$?(?<total>\d{1,5}\.\d{2})",
        Options);

    // Costco prints a one-letter flag before the item number.
    private static readonly Regex LeadingItemFlag = new(
        @"^[EA]\s+(?=\d{4,}\b)",
        Options);

    private static readonly Regex Continuation = new(
        @"^(?:\d+(?:\.\d+)?\s*(?:LBS?|KG|OZ)\s*@|\d+\s*(?:@|X|AT)\s*\$?\d|QTY\s*:?\s*\d|NET\s+WT\b|WT\b)",
        Options);

    private static readonly Regex Whitespace = new(
        @"\s+",
        Options);

    /// <summary>A weight or multi-buy line printed under an item ("2 @ 3.99"), which belongs to that item.</summary>
    public static bool IsQuantityLine(string text) =>
        Continuation.IsMatch(Whitespace.Replace(text, " ").Trim());

    public static IReadOnlyList<ReceiptLineItem> Extract(
        ReceiptOcrResult ocrResult)
    {
        ArgumentNullException.ThrowIfNull(
            ocrResult);

        var items =
            new List<ReceiptLineItem>();

        foreach (var (
                     sequenceNumber,
                     rawText,
                     confidence)
                 in SourceLines(ocrResult))
        {
            var text =
                Whitespace
                    .Replace(rawText, " ")
                    .Trim();

            if (!text.Any(
                    char.IsLetterOrDigit))
            {
                continue;
            }

            if (items.Count > 0 &&
                Continuation.IsMatch(text))
            {
                var previous =
                    items[^1];

                items[^1] =
                    previous with
                    {
                        Detail =
                            previous.Detail is null
                                ? text
                                : $"{previous.Detail}\n{text}",

                        Price =
                            previous.Price ??
                            ReadDetailTotal(text),

                        LineConfidence =
                            MinConfidence(
                                previous.LineConfidence,
                                confidence)
                    };

                continue;
            }

            var (
                description,
                price,
                identifier) =
                Split(text);

            if (!description.Any(
                    char.IsLetter))
            {
                /*
                 * OCR sometimes places a product price on its own line.
                 * Attach that price to the previous item when possible.
                 */
                if (price is > 0 &&
                    items.Count > 0 &&
                    items[^1].Price is null)
                {
                    items[^1] =
                        items[^1] with
                        {
                            Price = price
                        };
                }

                continue;
            }

            items.Add(
                new ReceiptLineItem(
                    sequenceNumber,
                    rawText.Trim(),
                    description,
                    price,
                    identifier,
                    LineConfidence:
                        confidence));
        }

        return items;
    }

    private static IEnumerable<(
        int SequenceNumber,
        string Text,
        decimal? Confidence)>
        SourceLines(
            ReceiptOcrResult ocrResult)
    {
        if (ocrResult.Lines is
                { Count: > 0 } lines &&
            lines.Any(line =>
                !string.IsNullOrWhiteSpace(
                    line.Text)))
        {
            return lines
                .OrderBy(line =>
                    line.SequenceNumber)
                .Select(line =>
                    (
                        line.SequenceNumber,
                        line.Text ??
                        string.Empty,
                        line.Confidence
                    ));
        }

        return (ocrResult.Text ??
                string.Empty)
            .Split('\n')
            .Select(
                (line, index) =>
                    (
                        index + 1,
                        line.TrimEnd('\r'),
                        (decimal?)null
                    ));
    }

    private static (
        string Description,
        decimal? Price,
        string? Identifier)
        Split(
            string text)
    {
        decimal? price =
            null;

        var priceMatch =
            TrailingPrice.Match(text);

        if (priceMatch.Success)
        {
            var priceText =
                $"{priceMatch.Groups["whole"].Value}.{priceMatch.Groups["cents"].Value}";

            var amount =
                decimal.Parse(
                    priceText,
                    CultureInfo.InvariantCulture);

            var negative =
                priceMatch.Groups["neg"].Success ||
                priceMatch.Groups[
                    "trailingNeg"].Success;

            price =
                negative
                    ? -amount
                    : amount;

            text =
                text[..priceMatch.Index];
        }

        text =
            LeadingItemFlag.Replace(
                text,
                string.Empty);

        text =
            FlagAfterItemCode.Replace(
                text,
                string.Empty);

        string? identifier =
            null;

        text =
            ItemCode.Replace(
                text,
                match =>
                {
                    identifier ??=
                        match.Value;

                    return " ";
                });

        var description =
            Whitespace
                .Replace(text, " ")
                .Trim(
                    ' ',
                    '*',
                    '-',
                    ':',
                    '#',
                    '.',
                    '$');

        return (
            description,
            price,
            identifier);
    }

    private static decimal? ReadDetailTotal(
        string detail)
    {
        var total =
            DetailTotal.Match(detail);

        return total.Success
            ? decimal.Parse(
                total.Groups["total"].Value,
                CultureInfo.InvariantCulture)
            : null;
    }

    private static decimal? MinConfidence(
        decimal? first,
        decimal? second)
    {
        return first is null
            ? second
            : second is null
                ? first
                : Math.Min(
                    first.Value,
                    second.Value);
    }
}