using System.Runtime.InteropServices;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

/// <summary>
/// Covers what can be checked without the native engine, which only loads on x86 and x64 Windows.
/// </summary>
public sealed class TesseractReceiptOcrProcessorTests
{
    private static readonly string MissingDataFolder =
        Path.Combine(Path.GetTempPath(), "pantry-no-tessdata-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExtractAsync_OnArm64_FailsWithTheUnsupportedArchitectureCode()
    {
        var processor = new TesseractReceiptOcrProcessor(MissingDataFolder) { ProcessArchitecture = Architecture.Arm64 };
        using var content = new MemoryStream([1, 2, 3]);
        var receiptId = Guid.NewGuid();

        var result = await processor.ExtractAsync(new ReceiptImageInput(receiptId, content, "image/jpeg"));

        Assert.Equal(ReceiptOcrStatus.Failed, result.Status);
        Assert.Equal(TesseractReceiptOcrProcessor.UnsupportedArchitectureErrorCode, result.ErrorCode);
        Assert.Equal(receiptId, result.ReceiptId);
        Assert.Empty(ReceiptContractValidation.ValidateOcr(result));
        Assert.Equal(0, content.Position);   // the image is never read
    }

    [Theory]
    [InlineData(Architecture.X64)]
    [InlineData(Architecture.X86)]
    public async Task ExtractAsync_OnASupportedArchitecture_GoesOnToTheEngineChecks(Architecture architecture)
    {
        var processor = new TesseractReceiptOcrProcessor(MissingDataFolder) { ProcessArchitecture = architecture };
        using var content = new MemoryStream([1, 2, 3]);

        var result = await processor.ExtractAsync(new ReceiptImageInput(Guid.NewGuid(), content, "image/jpeg"));

        // With no language data the engine is reported as unavailable, not as unsupported.
        Assert.Equal(ReceiptOcrStatus.Failed, result.Status);
        Assert.Equal("ENGINE_UNAVAILABLE", result.ErrorCode);
    }
}
