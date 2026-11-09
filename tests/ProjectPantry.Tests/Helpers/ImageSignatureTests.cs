using System.Text;
using ProjectPantry.Core.Helpers;

namespace ProjectPantry.Tests.Helpers;

public sealed class ImageSignatureTests
{
    /// <summary>The start of an ISO-BMFF file: box size, "ftyp", then the major brand.</summary>
    private static byte[] FileType(string brand)
        => [0, 0, 0, 0x18, .. "ftyp"u8, .. Encoding.ASCII.GetBytes(brand)];

    [Theory]
    [InlineData("heic")]
    [InlineData("heix")]
    [InlineData("hevc")]
    [InlineData("hevx")]
    [InlineData("heim")]
    [InlineData("heis")]
    [InlineData("hevm")]
    [InlineData("hevs")]
    public void Detect_recognizes_HEVC_coded_HEIF_brands_as_HEIC(string brand)
    {
        Assert.Equal("image/heic", ImageSignature.Detect(FileType(brand)));
    }

    [Theory]
    [InlineData("mif1")]
    [InlineData("msf1")]
    public void Detect_recognizes_the_generic_HEIF_brands(string brand)
    {
        Assert.Equal("image/heif", ImageSignature.Detect(FileType(brand)));
    }

    [Theory]
    [InlineData("isom")]   // MP4 video
    [InlineData("mp42")]   // MP4 video
    [InlineData("qt  ")]   // QuickTime video
    [InlineData("avif")]
    public void Detect_rejects_other_files_with_a_file_type_box(string brand)
    {
        Assert.Null(ImageSignature.Detect(FileType(brand)));
    }

    [Fact]
    public void Detect_rejects_a_header_cut_off_before_the_brand()
    {
        Assert.Null(ImageSignature.Detect(FileType("heic")[..10]));
    }

    [Fact]
    public void Detect_still_recognizes_JPEG_PNG_and_WebP()
    {
        Assert.Equal("image/jpeg", ImageSignature.Detect([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/png", ImageSignature.Detect([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.Equal("image/webp", ImageSignature.Detect([.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8]));
    }

    [Theory]
    [InlineData("image/heic", true)]
    [InlineData("image/heif", true)]
    [InlineData("IMAGE/HEIC", true)]
    [InlineData("image/png", false)]
    [InlineData("image/jpeg", false)]
    public void IsHeif_identifies_the_formats_that_need_converting(string contentType, bool expected)
    {
        Assert.Equal(expected, ImageSignature.IsHeif(contentType));
    }
}
