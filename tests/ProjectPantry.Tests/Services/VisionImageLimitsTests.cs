using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class VisionImageLimitsTests
{
    private static VisionImageLimits Limits => AnthropicReceiptReader.ImageLimits;

    // The high-resolution column of the table in the vision docs.
    [Theory]
    [InlineData(200, 200, 64)]
    [InlineData(1000, 1000, 1296)]
    [InlineData(1092, 1092, 1521)]
    [InlineData(1920, 1080, 2691)]
    [InlineData(2000, 1500, 3888)]
    public void An_image_within_the_limits_is_left_at_its_size_and_costs_what_the_docs_say(int width, int height, int tokens)
    {
        Assert.Equal((width, height), Limits.Fit(width, height));
        Assert.Equal(tokens, VisionImageLimits.VisualTokens(width, height));
    }

    [Fact]
    public void A_4K_image_comes_out_at_the_size_the_docs_give()
    {
        Assert.Equal((2576, 1449), Limits.Fit(3840, 2160));
        Assert.Equal(4784, VisionImageLimits.VisualTokens(2576, 1449));
    }

    [Fact]
    public void A_tall_receipt_is_limited_by_its_long_edge()
        => Assert.Equal((859, 2576), Limits.Fit(1000, 3000));

    [Theory]
    [InlineData(4032, 3024)]   // a phone photo
    [InlineData(3024, 4032)]
    [InlineData(3000, 3000)]
    [InlineData(2576, 2576)]   // passes the long-edge limit, is over the token limit
    [InlineData(8000, 8000)]
    [InlineData(8000, 1)]
    [InlineData(1, 8000)]
    public void Any_size_comes_out_within_both_limits_and_about_the_same_shape(int width, int height)
    {
        var (fittedWidth, fittedHeight) = Limits.Fit(width, height);

        Assert.True(Math.Max(fittedWidth, fittedHeight) <= Limits.MaxLongEdgePixels);
        Assert.True(VisionImageLimits.VisualTokens(fittedWidth, fittedHeight) <= Limits.MaxVisualTokens);
        Assert.True(fittedWidth >= 1 && fittedHeight >= 1);

        if (Math.Min(fittedWidth, fittedHeight) > 100)
            Assert.Equal((double)width / height, (double)fittedWidth / fittedHeight, 2);
    }

    [Theory]
    [InlineData(4032, 3024)]
    [InlineData(3000, 3000)]
    public void A_wide_photo_is_only_shrunk_as_far_as_the_token_limit_needs(int width, int height)
    {
        var (fittedWidth, fittedHeight) = Limits.Fit(width, height);

        Assert.True(VisionImageLimits.VisualTokens(fittedWidth, fittedHeight) > Limits.MaxVisualTokens * 0.95);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    [InlineData(-1, 10)]
    public void A_size_with_no_area_is_refused(int width, int height)
        => Assert.Throws<ArgumentOutOfRangeException>(() => Limits.Fit(width, height));
}
