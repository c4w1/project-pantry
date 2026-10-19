using System.Text.Json.Serialization;

namespace ProjectPantry.Core.Models.Receipts;

/// <summary>
/// JSON shape of the OCR handoff sketched in the ING tickets: <c>{ "rawText": [ "line", ... ] }</c>.
/// INT-01's <see cref="ReceiptOcrResult"/> remains the pipeline contract; this record converts to
/// and from it, and is the format of the receipt test fixtures.
/// </summary>
public sealed record RawTextPayload(
    [property: JsonPropertyName("rawText"), JsonRequired] IReadOnlyList<string> RawText)
{
    /// <summary>
    /// Lines keep their position in RawText as the sequence number, so blank lines leave gaps
    /// rather than renumbering. No confidence is synthesized: the JSON shape carries none.
    /// </summary>
    public ReceiptOcrResult ToOcrResult(Guid receiptId)
    {
        var lines = (RawText ?? [])
            .Select((text, index) => new ReceiptOcrLine(index + 1, text ?? string.Empty))
            .Where(line => !string.IsNullOrWhiteSpace(line.Text))
            .ToList();

        if (lines.Count == 0)
            return new ReceiptOcrResult(receiptId, ReceiptOcrStatus.Failed, string.Empty,
                ErrorCode: "NO_TEXT", ErrorMessage: "The raw text contained no lines.");

        return new ReceiptOcrResult(receiptId, ReceiptOcrStatus.Succeeded,
            string.Join('\n', lines.Select(line => line.Text)), lines);
    }

    public static RawTextPayload FromOcrResult(ReceiptOcrResult ocrResult)
    {
        ArgumentNullException.ThrowIfNull(ocrResult);

        var lines = ocrResult.Lines is { Count: > 0 }
            ? ocrResult.Lines.OrderBy(line => line.SequenceNumber).Select(line => line.Text)
            : ocrResult.Text.Split('\n').Select(line => line.TrimEnd('\r'));

        return new RawTextPayload(lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToList());
    }
}

/// <summary>
/// JSON shape of the classification output sketched in the ING tickets: <c>{ "ingredients": [ "Cheese", ... ] }</c>.
/// A summary of INT-02 entries: distinct pantry names in receipt order. The entries themselves are
/// never deduplicated, because each one is a separate purchase.
/// </summary>
public sealed record ClassificationResult(
    [property: JsonPropertyName("ingredients"), JsonRequired] IReadOnlyList<string> Ingredients)
{
    public static ClassificationResult FromEntries(IEnumerable<ReceiptIngredientEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        return new ClassificationResult(entries
            .Where(entry => entry.Status is ReceiptIngredientStatus.Classified or ReceiptIngredientStatus.UserCorrected
                && !string.IsNullOrWhiteSpace(entry.IngredientName))
            .Select(entry => entry.IngredientName!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList());
    }
}
