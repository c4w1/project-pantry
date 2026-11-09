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
}

/// <param name="IsTemporary">True when <paramref name="Path"/> is a file the caller must delete.</param>
public sealed record PreparedReceiptImage(string Path, string ContentType, bool IsTemporary);
