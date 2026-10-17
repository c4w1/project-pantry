using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class RetailerIdentifierTests
{
    [Fact]
    public async Task IdentifyAsync_returns_normalized_retailer_and_preserves_ocr_text()
    {
        const string receiptText = "WALMART SUPERCENTER #1234\nMilk 2%";

        var result = await new RetailerIdentifier().IdentifyAsync(CreateOcr(receiptText));

        Assert.Equal(RetailerIdentificationStatus.Identified, result.Status);
        Assert.Equal("Walmart", result.NormalizedName);
        Assert.Equal(receiptText, result.OriginalText);
    }

    [Theory]
    [InlineData("  tArGeT   STORE #42  ")]
    [InlineData("\nTarget\tStore #42\n")]
    public async Task IdentifyAsync_matches_case_and_whitespace_variations(string receiptText)
    {
        var result = await new RetailerIdentifier().IdentifyAsync(CreateOcr(receiptText));

        Assert.Equal(RetailerIdentificationStatus.Identified, result.Status);
        Assert.Equal("Target", result.NormalizedName);
    }

    [Fact]
    public async Task IdentifyAsync_matches_configured_alias()
    {
        var identifier = new RetailerIdentifier(new Dictionary<string, string>
        {
            ["fresh mart"] = "Fresh Mart"
        });

        var result = await identifier.IdentifyAsync(CreateOcr("FRESH-MART #18"));

        Assert.Equal(RetailerIdentificationStatus.Identified, result.Status);
        Assert.Equal("Fresh Mart", result.NormalizedName);
    }

    [Fact]
    public async Task IdentifyAsync_returns_unrecognized_for_unknown_retailer()
    {
        const string receiptText = "LOCAL MARKET #18";

        var result = await new RetailerIdentifier().IdentifyAsync(CreateOcr(receiptText));

        Assert.Equal(RetailerIdentificationStatus.Unrecognized, result.Status);
        Assert.Null(result.NormalizedName);
        Assert.Equal(receiptText, result.OriginalText);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\t ")]
    public async Task IdentifyAsync_returns_unrecognized_for_empty_or_unusable_text(string receiptText)
    {
        var result = await new RetailerIdentifier().IdentifyAsync(CreateOcr(receiptText));

        Assert.Equal(RetailerIdentificationStatus.Unrecognized, result.Status);
        Assert.Null(result.NormalizedName);
    }

    [Fact]
    public async Task IdentifyAsync_returns_unrecognized_for_conflicting_retailer_indicators()
    {
        var result = await new RetailerIdentifier().IdentifyAsync(CreateOcr("WALMART\nTarget"));

        Assert.Equal(RetailerIdentificationStatus.Unrecognized, result.Status);
        Assert.Null(result.NormalizedName);
    }

    [Fact]
    public async Task IdentifyAsync_reports_failed_ocr_as_failed_retailer_identification()
    {
        var result = await new RetailerIdentifier().IdentifyAsync(new ReceiptOcrResult(
            Guid.NewGuid(), ReceiptOcrStatus.Failed, string.Empty, ErrorCode: "NoText"));

        Assert.Equal(RetailerIdentificationStatus.Failed, result.Status);
        Assert.Equal("NoText", result.ErrorCode);
        Assert.Empty(ReceiptContractValidation.ValidateRetailer(result));
    }

    private static ReceiptOcrResult CreateOcr(string text)
        => new(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, text);
}