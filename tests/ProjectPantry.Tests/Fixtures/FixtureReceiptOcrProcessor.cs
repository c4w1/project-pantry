using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Fixtures;

/// <summary>
/// An <see cref="IReceiptOcrProcessor"/> that ignores the image and returns a fixture's text,
/// so the classification pipeline can be tested end to end without Tesseract.
/// </summary>
public sealed class FixtureReceiptOcrProcessor(string fixtureName) : IReceiptOcrProcessor
{
    public Task<ReceiptOcrResult> ExtractAsync(ReceiptImageInput image, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ReceiptFixtures.LoadOcr(fixtureName, image.ReceiptId));
    }
}
