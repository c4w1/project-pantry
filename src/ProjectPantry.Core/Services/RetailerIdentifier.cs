using System.Text;
using System.Text.RegularExpressions;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>Identifies known retailers from OCR text without depending on the OCR engine.</summary>
public sealed class RetailerIdentifier : IRetailerIdentifier
{
    private static readonly IReadOnlyDictionary<string, string> DefaultAliases = new Dictionary<string, string>(StringComparer.Ordinal)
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

    public RetailerIdentifier(IReadOnlyDictionary<string, string>? aliases = null)
    {
        var configuredAliases = aliases ?? DefaultAliases;
        _aliases = configuredAliases.ToDictionary(
            pair => Normalize(pair.Key),
            pair => string.IsNullOrWhiteSpace(pair.Value)
                ? throw new ArgumentException("Retailer names must not be empty.", nameof(aliases))
                : pair.Value.Trim(),
            StringComparer.Ordinal);

        if (_aliases.ContainsKey(string.Empty))
            throw new ArgumentException("Retailer aliases must not be empty.", nameof(aliases));
    }

    public Task<RetailerIdentificationResult> IdentifyAsync(
        ReceiptOcrResult ocrResult,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ocrResult);
        cancellationToken.ThrowIfCancellationRequested();

        if (ocrResult.Status == ReceiptOcrStatus.Failed)
        {
            var hasError = !string.IsNullOrWhiteSpace(ocrResult.ErrorCode)
                || !string.IsNullOrWhiteSpace(ocrResult.ErrorMessage);
            return Task.FromResult(new RetailerIdentificationResult(
                RetailerIdentificationStatus.Failed,
                OriginalText: ocrResult.Text,
                ErrorCode: hasError ? ocrResult.ErrorCode : "OcrFailed",
                ErrorMessage: hasError ? ocrResult.ErrorMessage : "OCR did not produce usable receipt text."));
        }

        var normalizedText = Normalize(ocrResult.Text);
        if (normalizedText.Length == 0)
            return Task.FromResult(new RetailerIdentificationResult(
                RetailerIdentificationStatus.Unrecognized,
                OriginalText: ocrResult.Text));

        var matchedRetailers = _aliases
            .Where(alias => ContainsPhrase(normalizedText, alias.Key))
            .Select(alias => alias.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (matchedRetailers.Length == 1)
            return Task.FromResult(new RetailerIdentificationResult(
                RetailerIdentificationStatus.Identified,
                NormalizedName: matchedRetailers[0],
                OriginalText: ocrResult.Text));

        return Task.FromResult(new RetailerIdentificationResult(
            RetailerIdentificationStatus.Unrecognized,
            OriginalText: ocrResult.Text));
    }

    private static bool ContainsPhrase(string text, string phrase)
        => $" {text} ".Contains($" {phrase} ", StringComparison.Ordinal);

    private static string Normalize(string value)
        => Regex.Replace(value.Normalize(NormalizationForm.FormKC), @"[^\p{L}\p{N}]+", " ")
            .Trim()
            .ToLowerInvariant();
}