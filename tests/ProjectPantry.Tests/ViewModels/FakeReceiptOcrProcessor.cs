using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.ViewModels;

public sealed class FakeReceiptOcrProcessor : IReceiptOcrProcessor
{
    public ReceiptImageInput? LastInput { get; private set; }
    public bool StreamWasReadableDuringCall { get; private set; }
    public Stream? CapturedStream { get; private set; }

    /// <summary>Builds the result from the input so tests can echo the ReceiptId.</summary>
    public Func<ReceiptImageInput, ReceiptOcrResult> Respond { get; set; } =
        input => new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, "WALMART\nMilk");

    public Exception? ThrowOnExtract { get; set; }

    public Task<ReceiptOcrResult> ExtractAsync(ReceiptImageInput image, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LastInput = image;
        CapturedStream = image.Content;
        StreamWasReadableDuringCall = image.Content.CanRead;

        if (ThrowOnExtract is not null) throw ThrowOnExtract;
        return Task.FromResult(Respond(image));
    }
}