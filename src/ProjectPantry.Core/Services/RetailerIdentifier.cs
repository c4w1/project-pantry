using System.Text;
using System.Text.RegularExpressions;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Identifies known retailers from OCR text without depending on the OCR engine.
/// Uses exact matching first, then conservative fuzzy matching to tolerate
/// common OCR mistakes in receipt headers.
/// </summary>
public sealed class RetailerIdentifier : IRetailerIdentifier
{
    private static readonly IReadOnlyDictionary<string, string> DefaultAliases =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["walmart"] = "Walmart",
            ["wal mart"] = "Walmart",
            ["walmart supercenter"] = "Walmart",

            ["target"] = "Target",

            ["costco"] = "Costco",
            ["costco wholesale"] = "Costco",

            ["kroger"] = "Kroger",

            ["aldi"] = "ALDI",

            ["trader joes"] = "Trader Joe's",
            ["trader joe's"] = "Trader Joe's",

            ["whole foods"] = "Whole Foods Market",
            ["whole foods market"] = "Whole Foods Market",

            ["safeway"] = "Safeway",

            ["publix"] = "Publix",

            ["albertsons"] = "Albertsons",

            ["meijer"] = "Meijer",

            ["h e b"] = "H-E-B",
            ["heb"] = "H-E-B",

            ["lidl"] = "Lidl",

            ["sams club"] = "Sam's Club",
            ["sam's club"] = "Sam's Club",

            ["bjs wholesale club"] = "BJ's Wholesale Club",
            ["bj's wholesale club"] = "BJ's Wholesale Club",

            ["cvs"] = "CVS",

            ["walgreens"] = "Walgreens",

            ["amazon fresh"] = "Amazon Fresh"
        };

    private readonly IReadOnlyDictionary<string, string> _aliases;

    public RetailerIdentifier(
        IReadOnlyDictionary<string, string>? aliases = null)
    {
        var configuredAliases =
            aliases ?? DefaultAliases;

        _aliases =
            configuredAliases.ToDictionary(
                pair => Normalize(pair.Key),
                pair =>
                    string.IsNullOrWhiteSpace(pair.Value)
                        ? throw new ArgumentException(
                            "Retailer names must not be empty.",
                            nameof(aliases))
                        : pair.Value.Trim(),
                StringComparer.Ordinal);

        if (_aliases.ContainsKey(string.Empty))
        {
            throw new ArgumentException(
                "Retailer aliases must not be empty.",
                nameof(aliases));
        }
    }

    public Task<RetailerIdentificationResult> IdentifyAsync(
        ReceiptOcrResult ocrResult,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ocrResult);

        cancellationToken.ThrowIfCancellationRequested();

        if (ocrResult.Status ==
            ReceiptOcrStatus.Failed)
        {
            var hasError =
                !string.IsNullOrWhiteSpace(
                    ocrResult.ErrorCode)
                ||
                !string.IsNullOrWhiteSpace(
                    ocrResult.ErrorMessage);

            return Task.FromResult(
                new RetailerIdentificationResult(
                    RetailerIdentificationStatus.Failed,
                    OriginalText:
                        ocrResult.Text,
                    ErrorCode:
                        hasError
                            ? ocrResult.ErrorCode
                            : "OcrFailed",
                    ErrorMessage:
                        hasError
                            ? ocrResult.ErrorMessage
                            : "OCR did not produce usable receipt text."));
        }

        var normalizedText =
            Normalize(ocrResult.Text);

        if (normalizedText.Length == 0)
        {
            return Task.FromResult(
                new RetailerIdentificationResult(
                    RetailerIdentificationStatus.Unrecognized,
                    OriginalText:
                        ocrResult.Text));
        }

        var exactMatches =
            FindExactMatches(
                normalizedText);

        if (exactMatches.Count == 1)
        {
            return Task.FromResult(
                Identified(
                    exactMatches[0],
                    ocrResult.Text,
                    1.0m));
        }

        if (exactMatches.Count > 1)
        {
            return Task.FromResult(
                Unrecognized(
                    ocrResult.Text));
        }

        var fuzzyMatches =
            FindFuzzyMatches(
                ocrResult);

        if (fuzzyMatches.Count == 1)
        {
            return Task.FromResult(
                Identified(
                    fuzzyMatches[0].Retailer,
                    ocrResult.Text,
                    fuzzyMatches[0].Confidence));
        }

        return Task.FromResult(
            Unrecognized(
                ocrResult.Text));
    }

    private List<string> FindExactMatches(
        string normalizedText)
    {
        return _aliases
            .Where(alias =>
                ContainsPhrase(
                    normalizedText,
                    alias.Key))
            .Select(alias =>
                alias.Value)
            .Distinct(
                StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private List<FuzzyRetailerMatch> FindFuzzyMatches(
        ReceiptOcrResult ocrResult)
    {
        var lines =
            GetCandidateLines(
                ocrResult);

        var bestMatches =
            new Dictionary<
                string,
                FuzzyRetailerMatch>(
                StringComparer.OrdinalIgnoreCase);

        foreach (var line in lines)
        {
            var normalizedLine =
                Normalize(line);

            if (normalizedLine.Length == 0)
            {
                continue;
            }

            var compactLine =
                Compact(normalizedLine);

            foreach (var alias in _aliases)
            {
                var normalizedAlias =
                    alias.Key;

                var compactAlias =
                    Compact(normalizedAlias);

                if (compactAlias.Length < 4)
                {
                    continue;
                }

                var score =
                    GetBestSimilarity(
                        normalizedLine,
                        compactLine,
                        normalizedAlias,
                        compactAlias);

                if (score <
                    GetRequiredSimilarity(
                        compactAlias.Length))
                {
                    continue;
                }

                var match =
                    new FuzzyRetailerMatch(
                        alias.Value,
                        score);

                if (!bestMatches.TryGetValue(
                        alias.Value,
                        out var existing)
                    ||
                    match.Confidence >
                    existing.Confidence)
                {
                    bestMatches[
                        alias.Value] =
                        match;
                }
            }
        }

        if (bestMatches.Count == 0)
        {
            return [];
        }

        var highestConfidence =
            bestMatches.Values
                .Max(match =>
                    match.Confidence);

        return bestMatches.Values
            .Where(match =>
                highestConfidence -
                match.Confidence <=
                0.02m)
            .ToList();
    }

    private static IReadOnlyList<string>
        GetCandidateLines(
            ReceiptOcrResult ocrResult)
    {
        if (ocrResult.Lines is
            { Count: > 0 })
        {
            return ocrResult.Lines
                .OrderBy(line =>
                    line.SequenceNumber)
                .Take(15)
                .Select(line =>
                    line.Text)
                .Where(line =>
                    !string.IsNullOrWhiteSpace(
                        line))
                .ToList();
        }

        return ocrResult.Text
            .Split(
                [
                    "\r\n",
                    "\n",
                    "\r"
                ],
                StringSplitOptions
                    .RemoveEmptyEntries
                    |
                    StringSplitOptions
                        .TrimEntries)
            .Take(15)
            .ToList();
    }

    private static decimal GetBestSimilarity(
        string normalizedLine,
        string compactLine,
        string normalizedAlias,
        string compactAlias)
    {
        decimal best =
            0m;

        if (normalizedLine.Contains(
                normalizedAlias,
                StringComparison.Ordinal))
        {
            return 1m;
        }

        if (compactLine.Contains(
                compactAlias,
                StringComparison.Ordinal))
        {
            return 0.99m;
        }

        var words =
            normalizedLine
                .Split(
                    ' ',
                    StringSplitOptions
                        .RemoveEmptyEntries);

        foreach (var word in words)
        {
            var compactWord =
                Compact(word);

            if (compactWord.Length <
                Math.Max(
                    4,
                    compactAlias.Length - 2))
            {
                continue;
            }

            var similarity =
                CalculateSimilarity(
                    compactWord,
                    compactAlias);

            if (similarity > best)
            {
                best =
                    similarity;
            }
        }

        var lineSimilarity =
            CalculateBestWindowSimilarity(
                compactLine,
                compactAlias);

        if (lineSimilarity > best)
        {
            best =
                lineSimilarity;
        }

        return best;
    }

    private static decimal
        CalculateBestWindowSimilarity(
            string text,
            string alias)
    {
        if (text.Length == 0 ||
            alias.Length == 0)
        {
            return 0m;
        }

        if (text.Length <=
            alias.Length + 2)
        {
            return CalculateSimilarity(
                text,
                alias);
        }

        decimal best =
            0m;

        var minimumWindow =
            Math.Max(
                1,
                alias.Length - 2);

        var maximumWindow =
            Math.Min(
                text.Length,
                alias.Length + 2);

        for (var length =
                 minimumWindow;
             length <= maximumWindow;
             length++)
        {
            for (var start = 0;
                 start + length <=
                 text.Length;
                 start++)
            {
                var window =
                    text.Substring(
                        start,
                        length);

                var score =
                    CalculateSimilarity(
                        window,
                        alias);

                if (score > best)
                {
                    best =
                        score;
                }
            }
        }

        return best;
    }

    private static decimal CalculateSimilarity(
        string left,
        string right)
    {
        if (left == right)
        {
            return 1m;
        }

        if (left.Length == 0 ||
            right.Length == 0)
        {
            return 0m;
        }

        var distance =
            LevenshteinDistance(
                left,
                right);

        var maximumLength =
            Math.Max(
                left.Length,
                right.Length);

        return 1m -
               ((decimal)distance /
                maximumLength);
    }

    private static int LevenshteinDistance(
        string left,
        string right)
    {
        var previous =
            new int[right.Length + 1];

        var current =
            new int[right.Length + 1];

        for (var column = 0;
             column <= right.Length;
             column++)
        {
            previous[column] =
                column;
        }

        for (var row = 1;
             row <= left.Length;
             row++)
        {
            current[0] =
                row;

            for (var column = 1;
                 column <= right.Length;
                 column++)
            {
                var substitutionCost =
                    left[row - 1] ==
                    right[column - 1]
                        ? 0
                        : 1;

                current[column] =
                    Math.Min(
                        Math.Min(
                            current[column - 1] + 1,
                            previous[column] + 1),
                        previous[column - 1] +
                        substitutionCost);
            }

            (previous, current) =
                (current, previous);
        }

        return previous[
            right.Length];
    }

    private static decimal GetRequiredSimilarity(
        int aliasLength)
    {
        if (aliasLength <= 5)
        {
            return 0.80m;
        }

        if (aliasLength <= 8)
        {
            return 0.75m;
        }

        return 0.72m;
    }

    private static bool ContainsPhrase(
        string text,
        string phrase)
    {
        return $" {text} "
            .Contains(
                $" {phrase} ",
                StringComparison.Ordinal);
    }

    private static string Compact(
        string value)
    {
        return value.Replace(
            " ",
            string.Empty,
            StringComparison.Ordinal);
    }

    private static string Normalize(
        string value)
    {
        return Regex.Replace(
                value.Normalize(
                    NormalizationForm.FormKC),
                @"[^\p{L}\p{N}]+",
                " ")
            .Trim()
            .ToLowerInvariant();
    }

    private static
        RetailerIdentificationResult
        Identified(
            string retailer,
            string originalText,
            decimal confidence)
    {
        return new RetailerIdentificationResult(
            RetailerIdentificationStatus
                .Identified,
            NormalizedName:
                retailer,
            OriginalText:
                originalText,
            Confidence:
                confidence);
    }

    private static
        RetailerIdentificationResult
        Unrecognized(
            string originalText)
    {
        return new RetailerIdentificationResult(
            RetailerIdentificationStatus
                .Unrecognized,
            OriginalText:
                originalText);
    }

    private sealed record
        FuzzyRetailerMatch(
            string Retailer,
            decimal Confidence);
}