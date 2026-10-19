// Core/Services/StubReceiptOcrProcessor.cs
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>TEMP (REC-01): delete when the INT-01 OCR implementation is registered.</summary>
public sealed class StubReceiptOcrProcessor : IReceiptOcrProcessor
{
    public Task<ReceiptOcrResult> ExtractAsync(ReceiptImageInput image, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ReceiptOcrResult(
            image.ReceiptId, ReceiptOcrStatus.Failed, string.Empty,
            ErrorCode: "NOT_IMPLEMENTED", ErrorMessage: "OCR engine not wired up yet."));
}