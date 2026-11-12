using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.ViewModels;

/// <summary>Leaves the image alone unless a test says otherwise. Core can't reach the Windows decoders.</summary>
public sealed class FakeReceiptImagePreparer : IReceiptImagePreparer
{
    public bool CanReadHeif { get; set; } = true;

    /// <summary>Builds the result from the source path. Null returns the source unchanged.</summary>
    public Func<string, PreparedReceiptImage>? Respond { get; set; }

    public Exception? Throw { get; set; }

    public (string SourcePath, string ContentType, int MaxLongEdgePixels)? LastCall { get; private set; }

    public (string SourcePath, string ContentType, VisionImageLimits Limits)? LastVisionCall { get; private set; }

    public Task<PreparedReceiptImage> PrepareAsync(
        string sourcePath,
        string contentType,
        int maxLongEdgePixels,
        CancellationToken cancellationToken = default)
    {
        LastCall = (sourcePath, contentType, maxLongEdgePixels);
        cancellationToken.ThrowIfCancellationRequested();

        if (Throw is not null)
            throw Throw;

        return Task.FromResult(Respond?.Invoke(sourcePath)
            ?? new PreparedReceiptImage(sourcePath, contentType, IsTemporary: false));
    }

    public Task<PreparedReceiptImage> PrepareForVisionAsync(
        string sourcePath,
        string contentType,
        VisionImageLimits limits,
        CancellationToken cancellationToken = default)
    {
        LastVisionCall = (sourcePath, contentType, limits);
        cancellationToken.ThrowIfCancellationRequested();

        if (Throw is not null)
            throw Throw;

        return Task.FromResult(Respond?.Invoke(sourcePath)
            ?? new PreparedReceiptImage(sourcePath, contentType, IsTemporary: false));
    }
}
