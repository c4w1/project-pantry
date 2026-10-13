using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>INT-03 producer. Identification failure/unknown status must not block other receipt processing.</summary>
public interface IRetailerIdentifier
{
    Task<RetailerIdentificationResult> IdentifyAsync(ReceiptOcrResult ocrResult, CancellationToken cancellationToken = default);
}