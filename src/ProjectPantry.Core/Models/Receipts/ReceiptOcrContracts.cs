namespace ProjectPantry.Core.Models.Receipts;

/// <summary>Image supplied by the upload boundary. The caller owns and disposes Content.</summary>
public sealed record ReceiptImageInput(Guid ReceiptId, Stream Content, string ContentType, string? FileName = null);

public enum ReceiptOcrStatus
{
    Succeeded,
    PartiallySucceeded,
    Failed
}

/// <summary>
/// A text line in engine-independent reading order; spatial data is intentionally optional/not standardized.
/// Reading is set only by a reader that understood the line as well as read it, and is shared by every
/// printed line of one item. It applies only while all of those lines are unchanged.
/// </summary>
public sealed record ReceiptOcrLine(int SequenceNumber, string Text, decimal? Confidence = null, ReceiptLineReading? Reading = null);

/// <summary>
/// INT-01 output. Confidence values, when present, are on a 0..1 scale. ReviewNote is a message for the
/// review page that doesn't stop the lines being used, such as prices that don't add up to the subtotal.
/// </summary>
public sealed record ReceiptOcrResult(
    Guid ReceiptId,
    ReceiptOcrStatus Status,
    string Text,
    IReadOnlyList<ReceiptOcrLine>? Lines = null,
    decimal? Confidence = null,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    string? ReviewNote = null);