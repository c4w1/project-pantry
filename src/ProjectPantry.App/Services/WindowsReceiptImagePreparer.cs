using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ProjectPantry.Core.Helpers;
using ProjectPantry.Core.Services;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ProjectPantry.App.Services;

/// <summary>
/// Converts HEIC/HEIF and shrinks oversized photos with the decoders installed on this PC. HEIC needs
/// the HEIF and HEVC extensions from the Microsoft Store: a PC can have the first and not the second,
/// so <see cref="CanReadHeif"/> can be true and a particular photo can still throw here.
/// </summary>
public sealed class WindowsReceiptImagePreparer : IReceiptImagePreparer
{
    private const float JpegQuality = 0.92f;
    private const string OrientationProperty = "System.Photo.Orientation";

    public bool CanReadHeif =>
        BitmapDecoder.GetDecoderInformationEnumerator().Any(codec => codec.CodecId == BitmapDecoder.HeifDecoderId);

    public Task<PreparedReceiptImage> PrepareAsync(
        string sourcePath,
        string contentType,
        int maxLongEdgePixels,
        CancellationToken cancellationToken = default)
        => Task.Run(() => PrepareForOcrAsync(sourcePath, contentType, maxLongEdgePixels, cancellationToken), cancellationToken);

    public Task<PreparedReceiptImage> PrepareForVisionAsync(
        string sourcePath,
        string contentType,
        VisionImageLimits limits,
        CancellationToken cancellationToken = default)
        => Task.Run(() => PrepareForModelAsync(sourcePath, contentType, limits, cancellationToken), cancellationToken);

    private static async Task<PreparedReceiptImage> PrepareForOcrAsync(
        string sourcePath,
        string contentType,
        int maxLongEdgePixels,
        CancellationToken cancellationToken)
    {
        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var sourceStream = source.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(sourceStream).AsTask(cancellationToken);

        // Oriented sizes, because phones store photos sideways and record the rotation in EXIF.
        var longEdge = Math.Max(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight);
        if (!ImageSignature.IsHeif(contentType) && longEdge <= maxLongEdgePixels)
            return new PreparedReceiptImage(sourcePath, contentType, IsTemporary: false);

        var scale = Math.Min(1.0, (double)maxLongEdgePixels / longEdge);
        var width = Math.Max(1u, (uint)Math.Round(decoder.OrientedPixelWidth * scale));
        var height = Math.Max(1u, (uint)Math.Round(decoder.OrientedPixelHeight * scale));

        // JPEG photos stay JPEG: stored copies are kept, and as PNG a photo is several times the size.
        var isJpeg = IsJpeg(contentType);
        return await WriteAsync(decoder, width, height, sourceIsJpeg: isJpeg, writeJpeg: isJpeg, cancellationToken);
    }

    private static async Task<PreparedReceiptImage> PrepareForModelAsync(
        string sourcePath,
        string contentType,
        VisionImageLimits limits,
        CancellationToken cancellationToken)
    {
        await using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var sourceStream = source.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(sourceStream).AsTask(cancellationToken);

        var (width, height) = limits.Fit((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight);
        var fits = width == decoder.OrientedPixelWidth && height == decoder.OrientedPixelHeight;

        if (fits
            && limits.AcceptsFormat(contentType)
            && source.Length <= limits.MaxFileBytes
            && !await ReliesOnRotationFlagAsync(decoder, contentType))
        {
            return new PreparedReceiptImage(sourcePath, contentType, IsTemporary: false);
        }

        // JPEG, because a photo written as PNG can be over the upload limit even at this size.
        return await WriteAsync(decoder, (uint)width, (uint)height, IsJpeg(contentType), writeJpeg: true, cancellationToken);
    }

    /// <summary>
    /// The sizes can't show a 180-degree rotation, so a JPEG's flag is read as well. If it can't be read,
    /// the answer is yes, because rewriting an image that was already upright does no harm.
    /// </summary>
    private static async Task<bool> ReliesOnRotationFlagAsync(BitmapDecoder decoder, string contentType)
    {
        if (decoder.OrientedPixelWidth != decoder.PixelWidth)
            return true;
        if (!IsJpeg(contentType))
            return false;

        try
        {
            var properties = await decoder.BitmapProperties.GetPropertiesAsync([OrientationProperty]);
            return properties.TryGetValue(OrientationProperty, out var orientation)
                && orientation.Value is ushort value
                && value != 1;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static bool IsJpeg(string contentType) => contentType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase);

    /// <param name="width">The upright width to write, after any EXIF rotation.</param>
    /// <param name="height">The upright height to write, after any EXIF rotation.</param>
    private static async Task<PreparedReceiptImage> WriteAsync(
        BitmapDecoder decoder,
        uint width,
        uint height,
        bool sourceIsJpeg,
        bool writeJpeg,
        CancellationToken cancellationToken)
    {
        // The transform scales the stored pixels and EXIF rotation happens afterwards, so it takes the
        // stored size, which is the other way round when the rotation turns the picture on its side.
        var onItsSide = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var scaledWidth = onItsSide ? height : width;
        var scaledHeight = onItsSide ? width : height;

        var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                sourceIsJpeg ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Premultiplied,
                new BitmapTransform
                {
                    ScaledWidth = scaledWidth,
                    ScaledHeight = scaledHeight,
                    InterpolationMode = BitmapInterpolationMode.Fant
                },
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.ColorManageToSRgb)
            .AsTask(cancellationToken);
        var pixels = pixelData.DetachPixelData();

        // Encoding a buffer of another shape wouldn't fail, it would write a garbled picture.
        if (pixels.Length != width * height * 4)
            throw new InvalidOperationException($"Decoded {pixels.Length} bytes for a {width}x{height} image.");

        if (writeJpeg && !sourceIsJpeg)
            FlattenOntoWhite(pixels);

        var outputPath = Path.Combine(
            Path.GetTempPath(),
            $"project-pantry-prepared-{Guid.NewGuid():N}{(writeJpeg ? ".jpg" : ".png")}");

        try
        {
            await using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            using var outputStream = output.AsRandomAccessStream();

            var encoder = writeJpeg
                ? await BitmapEncoder.CreateAsync(
                        BitmapEncoder.JpegEncoderId,
                        outputStream,
                        new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(JpegQuality, PropertyType.Single) })
                    .AsTask(cancellationToken)
                : await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outputStream).AsTask(cancellationToken);

            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                writeJpeg ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Premultiplied,
                width,
                height,
                decoder.DpiX,
                decoder.DpiY,
                pixels);

            await encoder.FlushAsync().AsTask(cancellationToken);
        }
        catch
        {
            TryDelete(outputPath);
            throw;
        }

        return new PreparedReceiptImage(outputPath, writeJpeg ? "image/jpeg" : "image/png", IsTemporary: true);
    }

    /// <summary>
    /// JPEG has no transparency, and a transparent pixel is black underneath, which would hide the black
    /// text of a screenshot with a transparent background. Works on premultiplied BGRA.
    /// </summary>
    private static void FlattenOntoWhite(byte[] pixels)
    {
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var missing = (byte)(255 - pixels[i + 3]);
            pixels[i] += missing;
            pixels[i + 1] += missing;
            pixels[i + 2] += missing;
            pixels[i + 3] = 255;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
