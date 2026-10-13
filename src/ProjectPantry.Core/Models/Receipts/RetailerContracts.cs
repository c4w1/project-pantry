namespace ProjectPantry.Core.Models.Receipts;

public enum RetailerIdentificationStatus
{
    Identified,
    Unrecognized,
    Failed
}

/// <summary>INT-03 output. PantryPal has no retailer entity or retailer identifier yet.</summary>
public sealed record RetailerIdentificationResult(
    RetailerIdentificationStatus Status,
    string? NormalizedName = null,
    string? OriginalText = null,
    decimal? Confidence = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);