using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class AiReadingConverterTests
{
    private static readonly Guid ReceiptId = Guid.NewGuid();

    private static readonly ReceiptLineReading Store = new(["FRESH MART"], IsFood: false);
    private static readonly ReceiptLineReading Bananas = new(["BANANAS", "2.13 lb @ 0.59 /lb 1.26"], IsFood: true, "bananas", Price: 1.26m);

    [Fact]
    public void Each_printed_line_becomes_a_line_numbered_in_order_carrying_its_reading()
    {
        var result = AiReadingConverter.ToOcrResult(new AiReceiptReading([Store, Bananas], 1.26m), ReceiptId);

        Assert.Equal(ReceiptId, result.ReceiptId);
        Assert.Equal([1, 2, 3], result.Lines!.Select(line => line.SequenceNumber));
        Assert.Equal(["FRESH MART", "BANANAS", "2.13 lb @ 0.59 /lb 1.26"], result.Lines!.Select(line => line.Text));
        Assert.Same(Store, result.Lines![0].Reading);
        Assert.Same(Bananas, result.Lines![1].Reading);
        Assert.Same(Bananas, result.Lines![2].Reading);
    }

    [Fact]
    public void The_text_holds_every_line_because_the_retailer_is_read_from_it()
        => Assert.Equal(
            "FRESH MART\nBANANAS\n2.13 lb @ 0.59 /lb 1.26",
            AiReadingConverter.ToOcrResult(new AiReceiptReading([Store, Bananas], null), ReceiptId).Text);

    [Fact]
    public void Confidence_stays_null_because_the_reader_supplies_none()
    {
        var result = AiReadingConverter.ToOcrResult(new AiReceiptReading([Store, Bananas], null), ReceiptId);

        Assert.Null(result.Confidence);
        Assert.All(result.Lines!, line => Assert.Null(line.Confidence));
    }

    [Fact]
    public void Prices_that_add_up_are_a_success_with_no_note()
    {
        var result = AiReadingConverter.ToOcrResult(new AiReceiptReading([Store, Bananas], 1.26m), ReceiptId);

        Assert.Equal(ReceiptOcrStatus.Succeeded, result.Status);
        Assert.Null(result.ReviewNote);
        Assert.Empty(ReceiptContractValidation.ValidateOcr(result));
    }

    [Fact]
    public void Prices_that_do_not_add_up_are_flagged_for_review()
    {
        var result = AiReadingConverter.ToOcrResult(new AiReceiptReading([Store, Bananas], 9.99m), ReceiptId);

        Assert.Equal(ReceiptOcrStatus.PartiallySucceeded, result.Status);
        Assert.Contains("add up to 1.26", result.ReviewNote);
        Assert.Contains("subtotal is 9.99", result.ReviewNote);
        Assert.Empty(ReceiptContractValidation.ValidateOcr(result));
    }
}
