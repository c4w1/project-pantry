using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>
/// The receipt reader the app uses. With "Read receipts with AI" on in Settings, it sends the photo to the
/// AI reader using the saved Anthropic key. Otherwise, and whenever that can't produce a reading, it reads
/// the photo on this PC, and ReviewNote says why when the AI reader was wanted. Cancelling never falls back.
/// The log carries IDs, failure kinds and exception types, never the image, the key or a temp file's path.
/// </summary>
public sealed class AiReceiptOcrProcessor(
    IReceiptOcrProcessor localReader,
    IAiReceiptReader aiReader,
    IReceiptImagePreparer imagePreparer,
    IUserSettingsRepository settings,
    IAiProviderConfigLoader configLoader,
    ILogger<AiReceiptOcrProcessor> logger)
    : IReceiptOcrProcessor
{
    public const string SettingKey = "Receipts.ReadWithAi";

    private const string NoKeyNote = "Add your Anthropic API key in Settings to read receipts with AI.";
    private const string BadKeyNote = "Your saved Anthropic API key doesn't look right. Update it in Settings.";
    private const string ProblemNote = "The AI reader ran into a problem.";
    private const string ReadOnThisPc = "This receipt was read on this PC instead.";

    /// <summary>Off unless it was turned on, so a missing or damaged value never sends a photo anywhere.</summary>
    public static bool IsTurnedOn(string? savedValue) => string.Equals(savedValue, "true", StringComparison.Ordinal);

    public static string ToSavedValue(bool turnedOn) => turnedOn ? "true" : "false";

    public async Task<ReceiptOcrResult> ExtractAsync(
        ReceiptImageInput image,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);

        if (!await IsReadingWithAiAsync(cancellationToken))
            return await localReader.ExtractAsync(image, cancellationToken);

        var loaded = await configLoader.LoadAsync(AiProviderNames.Anthropic, cancellationToken);
        if (loaded.Config is not { } config)
        {
            logger.LogWarning("Receipt {ReceiptId} not sent to the AI reader: {Failure}", image.ReceiptId, loaded.Failure);
            return await ReadOnThisPcAsync(
                image,
                loaded.Failure == RecipeGenerationFailure.InvalidApiKey ? BadKeyNote : NoKeyNote,
                cancellationToken);
        }

        // The preparer needs a path, and a local read may need the photo again after this stream is spent.
        var copyPath = Path.Combine(Path.GetTempPath(), $"project-pantry-ai-{Guid.NewGuid():N}.tmp");
        try
        {
            if (!await TryCopyAsync(image.Content, copyPath, cancellationToken))
            {
                if (image.Content.CanSeek)
                    image.Content.Position = 0;

                return await ReadOnThisPcAsync(image, ProblemNote, cancellationToken);
            }

            var (reading, note) = await ReadWithAiAsync(copyPath, image.ContentType, config.ApiKey, cancellationToken);
            if (reading is not null)
            {
                logger.LogInformation("Receipt {ReceiptId} read by AI", image.ReceiptId);
                return AiReadingConverter.ToOcrResult(reading, image.ReceiptId);
            }

            logger.LogWarning("Receipt {ReceiptId} falling back to this PC's reader", image.ReceiptId);
            await using var copy = File.OpenRead(copyPath);
            return await ReadOnThisPcAsync(image with { Content = copy }, note, cancellationToken);
        }
        finally
        {
            TryDelete(copyPath);
        }
    }

    private async Task<bool> IsReadingWithAiAsync(CancellationToken cancellationToken)
    {
        try
        {
            return IsTurnedOn(await settings.GetAsync(SettingKey, cancellationToken));
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            logger.LogWarning("Could not read the AI receipt setting, so it counts as off ({ExceptionType})", ex.GetType().Name);
            return false;
        }
    }

    private async Task<bool> TryCopyAsync(Stream content, string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var copy = File.Create(path);
            await content.CopyToAsync(copy, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not copy a receipt for the AI reader ({ExceptionType})", ex.GetType().Name);
            return false;
        }
    }

    /// <summary>The reading, or null and the reason to show.</summary>
    private async Task<(AiReceiptReading? Reading, string Note)> ReadWithAiAsync(
        string path,
        string contentType,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var prepared = await PrepareAsync(path, contentType, cancellationToken);
        try
        {
            var bytes = await File.ReadAllBytesAsync(prepared.Path, cancellationToken);
            var result = await aiReader.ReadAsync(bytes, prepared.ContentType, apiKey, cancellationToken);
            return (result.Reading, Explain(result.Failure));
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            logger.LogError("The AI reader failed unexpectedly ({ExceptionType})", ex.GetType().Name);
            return (null, ProblemNote);
        }
        finally
        {
            if (prepared.IsTemporary)
                TryDelete(prepared.Path);
        }
    }

    private async Task<PreparedReceiptImage> PrepareAsync(string path, string contentType, CancellationToken cancellationToken)
    {
        try
        {
            return await imagePreparer.PrepareForVisionAsync(path, contentType, aiReader.Limits, cancellationToken);
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            // Windows only reads WebP with an optional extension, but the model takes it as it is.
            logger.LogWarning("Could not prepare a receipt for the AI reader, so sending it as stored ({ExceptionType})", ex.GetType().Name);
            return new PreparedReceiptImage(path, contentType, IsTemporary: false);
        }
    }

    private async Task<ReceiptOcrResult> ReadOnThisPcAsync(ReceiptImageInput image, string note, CancellationToken cancellationToken)
    {
        var result = await localReader.ExtractAsync(image, cancellationToken);
        return result with { ReviewNote = $"{note} {ReadOnThisPc}" };
    }

    private static string Explain(AiReceiptReadFailure? failure) => failure switch
    {
        AiReceiptReadFailure.ImageNotSendable => "This photo couldn't be sent to the AI reader.",
        AiReceiptReadFailure.InvalidApiKey => "Anthropic rejected your API key. Check it in Settings.",
        AiReceiptReadFailure.RateLimited => "Anthropic is limiting requests right now.",
        AiReceiptReadFailure.Unavailable => "Couldn't reach Anthropic.",
        AiReceiptReadFailure.RequestRejected => "Anthropic couldn't handle the request.",
        AiReceiptReadFailure.Declined => "Anthropic declined to read this image.",
        AiReceiptReadFailure.BadReply => "The AI reader sent back a reply that couldn't be read.",
        _ => ProblemNote
    };

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken)
        => exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not delete a temporary receipt image ({ExceptionType})", ex.GetType().Name);
        }
    }
}
