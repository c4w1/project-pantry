namespace ProjectPantry.Core.Services;

/// <summary>
/// Makes a chosen receipt photo ready to read: converts formats the scanner can't decode (HEIC/HEIF)
/// and shrinks oversized photos. Implemented in the App, because it uses Windows.Graphics.Imaging,
/// which Core can't reference.
/// </summary>
public interface IReceiptImagePreparer
{
    /// <summary>Whether this PC has a decoder for HEIC/HEIF. A decoder can still fail on a particular photo.</summary>
    bool CanReadHeif { get; }

    /// <summary>
    /// Returns the image to use: the source unchanged if nothing needs doing, otherwise a new temporary
    /// file that the caller deletes. Throws if the image can't be decoded.
    /// </summary>
    Task<PreparedReceiptImage> PrepareAsync(
        string sourcePath,
        string contentType,
        int maxLongEdgePixels,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the image to send to a vision model: the source unchanged if it is upright and within the
    /// limits, otherwise a new temporary JPEG that the caller deletes. A model doesn't read EXIF, so a
    /// photo that relies on its rotation flag is rewritten upright. Throws if the image can't be decoded.
    /// </summary>
    Task<PreparedReceiptImage> PrepareForVisionAsync(
        string sourcePath,
        string contentType,
        VisionImageLimits limits,
        CancellationToken cancellationToken = default);
}

/// <param name="IsTemporary">True when <paramref name="Path"/> is a file the caller must delete.</param>
public sealed record PreparedReceiptImage(string Path, string ContentType, bool IsTemporary);

/// <summary>
/// The largest image a vision model takes without shrinking or rejecting it. A model reads an image as
/// 28 x 28 pixel patches, called visual tokens, so a wide photo can pass the long-edge limit and still be
/// over the token limit.
/// </summary>
public sealed record VisionImageLimits(
    int MaxLongEdgePixels,
    int MaxVisualTokens,
    long MaxFileBytes,
    IReadOnlyCollection<string> ContentTypes)
{
    private const int PatchPixels = 28;

    public bool AcceptsFormat(string? contentType)
        => ContentTypes.Contains(contentType ?? string.Empty, StringComparer.OrdinalIgnoreCase);

    public static int VisualTokens(int width, int height)
        => (int)Math.Ceiling((double)width / PatchPixels) * (int)Math.Ceiling((double)height / PatchPixels);

    /// <summary>The largest size no bigger than the one given that fits both pixel limits, in the same shape.</summary>
    public (int Width, int Height) Fit(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var scale = Math.Min(
            Math.Min(1.0, (double)MaxLongEdgePixels / Math.Max(width, height)),
            Math.Sqrt((double)MaxVisualTokens * PatchPixels * PatchPixels / ((double)width * height)));

        // Patches round up, so the size that area alone suggests can land just over the token limit.
        while (true)
        {
            var fitted = (Width: Scaled(width, scale), Height: Scaled(height, scale));
            if (VisualTokens(fitted.Width, fitted.Height) <= MaxVisualTokens)
                return fitted;

            scale *= 0.995;
        }
    }

    private static int Scaled(int pixels, double scale) => Math.Max(1, (int)Math.Round(pixels * scale));
}
