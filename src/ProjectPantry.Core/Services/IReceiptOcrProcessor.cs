using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>INT-01 producer. Returns engine-neutral output; a failed result is data, not an unhandled engine exception.</summary>
public interface IReceiptOcrProcessor
{
    Task<ReceiptOcrResult> ExtractAsync(ReceiptImageInput image, CancellationToken cancellationToken = default);
}