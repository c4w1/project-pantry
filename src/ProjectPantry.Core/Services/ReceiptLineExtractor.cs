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
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Single letters printed beside a price to mark tax/food-stamp status (Walmart N/F/X, Target NF/T, Costco A/E).
    private const string TaxFlag = "(?:NF|FT|TF|TX|FN|N|F|T|X|A|E|B|S)";

    private static readonly Regex TrailingPrice = new(
        $@"(?:^|\s+)(?:{TaxFlag}\s+)?(?<neg>-)?\$?(?<amount>\d{{1,5}}\.\d{{2}})(?<trailingNeg>-)?(?:\s+{TaxFlag})?\s*$",
        Options);

    // UPCs, PLUs and store item numbers: a standalone run of 5-14 digits.
    private static readonly Regex ItemCode = new(@"(?<![\w.,])\d{5,14}(?![\w.,%])", Options);

    // Costco prints a one-letter flag before the item number ("E 1234567 KS WATER").
    private static readonly Regex LeadingItemFlag = new(@"^[EA]\s+(?=\d{4,}\b)", Options);

    private static readonly Regex Continuation = new(
        @"^(?:\d+(?:\.\d+)?\s*(?:LBS?|KG|OZ)\s*@|\d+\s*(?:@|X|AT)\s*\$?\d|QTY\s*:?\s*\d|NET\s+WT\b|WT\b)",
        Options);

    private static readonly Regex Whitespace = new(@"\s+", Options);

    public static IReadOnlyList<ReceiptLineItem> Extract(ReceiptOcrResult ocrResult)
    {
        ArgumentNullException.ThrowIfNull(ocrResult);
        return Extract(SourceLines(ocrResult));
    }

    /// <summary>Plain OCR text, one printed line per text line; sequence numbers start at 1.</summary>
    public static IReadOnlyList<ReceiptLineItem> Extract(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Extract(TextLines(text));
    }

    private static IReadOnlyList<ReceiptLineItem> Extract(IEnumerable<(int SequenceNumber, string Text, decimal? Confidence)> sourceLines)
    {
        var items = new List<ReceiptLineItem>();
        foreach (var (sequenceNumber, rawText, confidence) in sourceLines)
        {
            var text = Whitespace.Replace(rawText, " ").Trim();
            if (!text.Any(char.IsLetterOrDigit))
                continue;   // separators such as "-------" or "*****"

            if (items.Count > 0 && Continuation.IsMatch(text))
            {
                var previous = items[^1];
                items[^1] = previous with
                {
                    Detail = previous.Detail is null ? text : $"{previous.Detail}\n{text}",
                    LineConfidence = MinConfidence(previous.LineConfidence, confidence)
                };
                continue;
            }

            var (description, price, identifier) = Split(text);

            if (!description.Any(char.IsLetter))
            {
                // OCR sometimes puts an item's price on its own line; anything else here is noise
                // (a bare date, a phone number, a coupon code line).
                if (price is > 0 && items.Count > 0 && items[^1].Price is null)
                    items[^1] = items[^1] with { Price = price };
                continue;
            }

            items.Add(new ReceiptLineItem(sequenceNumber, rawText.Trim(), description, price, identifier,
                LineConfidence: confidence));
        }

        return items;
    }

    private static IEnumerable<(int SequenceNumber, string Text, decimal? Confidence)> SourceLines(ReceiptOcrResult ocrResult)
    {
        if (ocrResult.Lines is { Count: > 0 } lines && lines.Any(line => !string.IsNullOrWhiteSpace(line.Text)))
            return lines.OrderBy(line => line.SequenceNumber)
                .Select(line => (line.SequenceNumber, line.Text ?? string.Empty, line.Confidence));

        // Lines are optional in INT-01; Text is the common fallback.
        return TextLines(ocrResult.Text ?? string.Empty);
    }

    private static IEnumerable<(int SequenceNumber, string Text, decimal? Confidence)> TextLines(string text)
        => text.Split('\n').Select((line, index) => (index + 1, line.TrimEnd('\r'), (decimal?)null));

    private static (string Description, decimal? Price, string? Identifier) Split(string text)
    {
        decimal? price = null;
        var priceMatch = TrailingPrice.Match(text);
        if (priceMatch.Success)
        {
            var amount = decimal.Parse(priceMatch.Groups["amount"].Value, CultureInfo.InvariantCulture);
            var negative = priceMatch.Groups["neg"].Success || priceMatch.Groups["trailingNeg"].Success;
            price = negative ? -amount : amount;
            text = text[..priceMatch.Index];
        }

        text = LeadingItemFlag.Replace(text, string.Empty);

        string? identifier = null;
        text = ItemCode.Replace(text, match =>
        {
            identifier ??= match.Value;
            return " ";
        });

        var description = Whitespace.Replace(text, " ").Trim(' ', '*', '-', ':', '#', '.', '$');
        return (description, price, identifier);
    }

    private static decimal? MinConfidence(decimal? first, decimal? second)
        => first is null ? second : second is null ? first : Math.Min(first.Value, second.Value);
}
