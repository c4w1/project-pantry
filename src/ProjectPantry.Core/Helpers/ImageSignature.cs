// Core/Helpers/ImageSignature.cs
namespace ProjectPantry.Core.Helpers;

/// <summary>Identifies JPEG, PNG and WebP by their leading bytes. Says nothing about whether the image decodes.</summary>
public static class ImageSignature
{
    public const int HeaderLength = 12;

    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Returns "image/jpeg", "image/png" or "image/webp", or null if unrecognized.</summary>
    public static string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return "image/jpeg";
        if (header.Length >= PngMagic.Length && header[..PngMagic.Length].SequenceEqual(PngMagic))
            return "image/png";
        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header.Slice(8, 4).SequenceEqual("WEBP"u8))
            return "image/webp";
        return null;
    }
}