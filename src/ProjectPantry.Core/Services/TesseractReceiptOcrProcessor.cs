using System.Runtime.InteropServices;
using Tesseract;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Extracts receipt text locally with Tesseract. The trained English data is copied next to the
/// application by ProjectPantry.App, so no receipt image is uploaded to a third-party service.
/// </summary>
public sealed class TesseractReceiptOcrProcessor : IReceiptOcrProcessor
{
    /// <summary>ErrorCode of the failed result returned on a processor the engine has no build for.</summary>
    public const string UnsupportedArchitectureErrorCode = "UNSUPPORTED_ARCHITECTURE";

    private const decimal LowConfidenceThreshold = 0.70m;
    private readonly string _dataPath;

    public TesseractReceiptOcrProcessor(string? dataPath = null)
    {
        _dataPath = dataPath ?? Path.Combine(AppContext.BaseDirectory, "tessdata");
    }

    /// <summary>The architecture this process runs as. Settable so tests can stand in for an ARM64 PC.</summary>
    public Architecture ProcessArchitecture { get; init; } = RuntimeInformation.ProcessArchitecture;

    public async Task<ReceiptOcrResult> ExtractAsync(
        ReceiptImageInput image,
        CancellationToken cancellationToken = default)
    {
        // The Tesseract package ships x86 and x64 native libraries only, so an ARM64 process can't
        // load the engine. Say so plainly rather than failing later with a load error.
        if (ProcessArchitecture == Architecture.Arm64)
        {
            return Failed(image.ReceiptId, UnsupportedArchitectureErrorCode,
                "The receipt scanner has no ARM64 build.");
        }

        var temporaryImagePath = Path.Combine(
            Path.GetTempPath(),
            $"project-pantry-{image.ReceiptId:N}{GetExtension(image.ContentType)}");

        try
        {
            if (!File.Exists(Path.Combine(_dataPath, "eng.traineddata")))
            {
                return Failed(image.ReceiptId, "ENGINE_UNAVAILABLE",
                    "The receipt scanner's English language data is unavailable.");
            }

            await using (var destination = File.Create(temporaryImagePath))
            {
                await image.Content.CopyToAsync(destination, cancellationToken);
            }

            return await Task.Run(
                () => ExtractFromFile(image.ReceiptId, temporaryImagePath, cancellationToken),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (TesseractException)
        {
            return Failed(image.ReceiptId, "ENGINE_UNAVAILABLE",
                "The receipt scanner could not start.");
        }
        catch (IOException)
        {
            return Failed(image.ReceiptId, "IMAGE_READ_FAILED",
                "The receipt image could not be read.");
        }
        catch (UnauthorizedAccessException)
        {
            return Failed(image.ReceiptId, "IMAGE_READ_FAILED",
                "The receipt image could not be read.");
        }
        finally
        {
            TryDelete(temporaryImagePath);
        }
    }

    private ReceiptOcrResult ExtractFromFile(
        Guid receiptId,
        string imagePath,
        CancellationToken cancellationToken)
    {
        using var engine = new TesseractEngine(_dataPath, "eng", EngineMode.LstmOnly);
        using var image = Pix.LoadFromFile(imagePath);
        using var page = engine.Process(image, PageSegMode.Auto);
        using var iterator = page.GetIterator();

        var lines = new List<ReceiptOcrLine>();
        iterator.Begin();
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = iterator.GetText(PageIteratorLevel.TextLine)?.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var confidence = Math.Clamp(
                (decimal)iterator.GetConfidence(PageIteratorLevel.TextLine) / 100m,
                0m,
                1m);
            lines.Add(new ReceiptOcrLine(lines.Count + 1, text, confidence));
        }
        while (iterator.Next(PageIteratorLevel.TextLine));

        if (lines.Count == 0)
        {
            return Failed(receiptId, "NO_TEXT_FOUND",
                "No readable text was found in the receipt image.");
        }

        var overallConfidence = lines.Average(line => line.Confidence ?? 0m);
        var status = lines.Any(line => line.Confidence < LowConfidenceThreshold)
            ? ReceiptOcrStatus.PartiallySucceeded
            : ReceiptOcrStatus.Succeeded;

        return new ReceiptOcrResult(
            receiptId,
            status,
            string.Join(Environment.NewLine, lines.Select(line => line.Text)),
            lines,
            overallConfidence);
    }

    private static ReceiptOcrResult Failed(Guid receiptId, string errorCode, string errorMessage) =>
        new(receiptId, ReceiptOcrStatus.Failed, string.Empty,
            ErrorCode: errorCode, ErrorMessage: errorMessage);

    private static string GetExtension(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        _ => ".jpg"
    };

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // A virus scanner can briefly lock this disposable file. It is placed in the OS temp folder.
        }
        catch (UnauthorizedAccessException)
        {
            // Same recovery as the IOException case above.
        }
    }
}
