namespace ProjectPantry.Core.Models.Receipts;

/// <summary>Image supplied by the upload boundary. The caller owns and disposes Content.</summary>
public sealed record ReceiptImageInput(Guid ReceiptId, Stream Content, string ContentType, string? FileName = null);

public enum ReceiptOcrStatus
{
    Succeeded,
    PartiallySucceeded,
    Failed
}

/// <summary>A text line in engine-independent reading order; spatial data is intentionally optional/not standardized.</summary>
public sealed record ReceiptOcrLine(int SequenceNumber, string Text, decimal? Confidence = null);

/// <summary>INT-01 output. Confidence values, when present, are on a 0..1 scale.</summary>
public sealed record ReceiptOcrResult(
    Guid ReceiptId,
    ReceiptOcrStatus Status,
    string Text,
    IReadOnlyList<ReceiptOcrLine>? Lines = null,
    decimal? Confidence = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);