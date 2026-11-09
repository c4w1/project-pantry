using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>Turns what the AI reader read into the INT-01 result the rest of the flow already takes.</summary>
public static class AiReadingConverter
{
    /// <summary>
    /// One line per printed line, each carrying the reading it belongs to. Confidence stays null because
    /// the reader doesn't supply one (INT-01: don't synthesize it). Prices that don't add up to the printed
    /// subtotal make the result PartiallySucceeded, with a note for the review page.
    /// </summary>
    public static ReceiptOcrResult ToOcrResult(AiReceiptReading reading, Guid receiptId)
    {
        ArgumentNullException.ThrowIfNull(reading);

        var lines = new List<ReceiptOcrLine>();
        foreach (var lineReading in reading.Lines)
            foreach (var text in lineReading.PrintedLines)
                lines.Add(new ReceiptOcrLine(lines.Count + 1, text, Reading: lineReading));

        var mismatch = ReceiptPriceCheck.DescribeMismatch(reading);

        return new ReceiptOcrResult(
            receiptId,
            mismatch is null ? ReceiptOcrStatus.Succeeded : ReceiptOcrStatus.PartiallySucceeded,
            string.Join('\n', lines.Select(line => line.Text)),
            lines,
            ReviewNote: mismatch);
    }
}
