// Core/Helpers/ImageSignature.cs
namespace ProjectPantry.Core.Helpers;

/// <summary>Identifies JPEG, PNG, WebP and HEIC/HEIF by their leading bytes. Says nothing about whether the image decodes.</summary>
public static class ImageSignature
{
    public const int HeaderLength = 12;

    private static readonly byte[] PngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Major brands of HEVC-coded HEIF files, which are what phones call HEIC.</summary>
    private static readonly string[] HeicBrands = ["heic", "heix", "hevc", "hevx", "heim", "heis", "hevm", "hevs"];

    /// <summary>Major brands of generic HEIF files. Other formats share the "ftyp" box, so brands are listed exactly.</summary>
    private static readonly string[] HeifBrands = ["mif1", "msf1"];

    /// <summary>Returns "image/jpeg", "image/png", "image/webp", "image/heic" or "image/heif", or null if unrecognized.</summary>
    public static string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return "image/jpeg";
        if (header.Length >= PngMagic.Length && header[..PngMagic.Length].SequenceEqual(PngMagic))
            return "image/png";
        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header.Slice(8, 4).SequenceEqual("WEBP"u8))
            return "image/webp";
        if (header.Length >= 12 && header.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var brand = System.Text.Encoding.ASCII.GetString(header.Slice(8, 4));
            if (HeicBrands.Contains(brand))
                return "image/heic";
            if (HeifBrands.Contains(brand))
                return "image/heif";
        }
        return null;
    }

    /// <summary>Whether a content type is one the scanner can't read and has to be converted first.</summary>
    public static bool IsHeif(string contentType) =>
        contentType.Equals("image/heic", StringComparison.OrdinalIgnoreCase)
        || contentType.Equals("image/heif", StringComparison.OrdinalIgnoreCase);
}