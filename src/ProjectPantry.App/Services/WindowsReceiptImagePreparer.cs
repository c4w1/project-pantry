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

    public bool CanReadHeif =>
        BitmapDecoder.GetDecoderInformationEnumerator().Any(codec => codec.CodecId == BitmapDecoder.HeifDecoderId);

    public Task<PreparedReceiptImage> PrepareAsync(
        string sourcePath,
        string contentType,
        int maxLongEdgePixels,
        CancellationToken cancellationToken = default)
        => Task.Run(() => PrepareOffUiThreadAsync(sourcePath, contentType, maxLongEdgePixels, cancellationToken), cancellationToken);

    private static async Task<PreparedReceiptImage> PrepareOffUiThreadAsync(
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

        // The transform scales the stored pixels and EXIF rotation happens afterwards, so scale the
        // stored size, and swap the result if the rotation turns the picture on its side.
        var scale = Math.Min(1.0, (double)maxLongEdgePixels / longEdge);
        var scaledWidth = Math.Max(1u, (uint)Math.Round(decoder.PixelWidth * scale));
        var scaledHeight = Math.Max(1u, (uint)Math.Round(decoder.PixelHeight * scale));
        var onItsSide = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var width = onItsSide ? scaledHeight : scaledWidth;
        var height = onItsSide ? scaledWidth : scaledHeight;

        // JPEG photos stay JPEG: stored copies are kept, and as PNG a photo is several times the size.
        var keepJpeg = contentType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase);
        var alphaMode = keepJpeg ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Premultiplied;

        var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                alphaMode,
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

        var outputPath = Path.Combine(
            Path.GetTempPath(),
            $"project-pantry-prepared-{Guid.NewGuid():N}{(keepJpeg ? ".jpg" : ".png")}");

        try
        {
            await using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            using var outputStream = output.AsRandomAccessStream();

            var encoder = keepJpeg
                ? await BitmapEncoder.CreateAsync(
                        BitmapEncoder.JpegEncoderId,
                        outputStream,
                        new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(JpegQuality, PropertyType.Single) })
                    .AsTask(cancellationToken)
                : await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outputStream).AsTask(cancellationToken);

            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                alphaMode,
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

        return new PreparedReceiptImage(outputPath, keepJpeg ? "image/jpeg" : "image/png", IsTemporary: true);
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
