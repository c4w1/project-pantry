using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class ReceiptLineExtractorTests
{
    [Theory]
    [InlineData("KRFT SHRD CHDR 002100061183 F 2.98 N", "KRFT SHRD CHDR", 2.98, "002100061183")]   // Walmart
    [InlineData("212030114 GG SPAGHETTI 16OZ NF 1.19", "GG SPAGHETTI 16OZ", 1.19, "212030114")]   // Target
    [InlineData("E 512345 KS WATER 40PK 3.99 A", "KS WATER 40PK", 3.99, "512345")]                 // Costco
    [InlineData("CILANTRO 0.79 F", "CILANTRO", 0.79, null)]
    [InlineData("organic bananas $1.49", "organic bananas", 1.49, null)]
    [InlineData("GRND BEEF 80/20 7.84 F", "GRND BEEF 80/20", 7.84, null)]
    public void Extract_separates_description_price_and_item_code(
        string line, string description, double price, string? identifier)
    {
        var item = Assert.Single(ReceiptLineExtractor.Extract(Ocr(line)));

        Assert.Equal(description, item.Description);
        Assert.Equal((decimal)price, item.Price);
        Assert.Equal(identifier, item.ProductIdentifier);
        Assert.Equal(line, item.RawText);
    }

    [Theory]
    [InlineData("KRO PLUS CARD SAVINGS 1.00-")]
    [InlineData("Target Circle 10% off -0.37")]
    public void Extract_reads_trailing_and_leading_minus_as_a_negative_price(string line)
    {
        var item = Assert.Single(ReceiptLineExtractor.Extract(Ocr(line)));

        Assert.True(item.Price < 0);
    }

    [Fact]
    public void Extract_keeps_lines_without_a_price()
    {
        var item = Assert.Single(ReceiptLineExtractor.Extract(Ocr("PEPPER")));

        Assert.Equal("PEPPER", item.Description);
        Assert.Null(item.Price);
    }

    [Theory]
    [InlineData("2.13 lb @ 0.59 /lb")]
    [InlineData("2 @ 19.99")]
    [InlineData("3 X 0.89")]
    [InlineData("QTY 2")]
    [InlineData("WT 1.26 F")]
    public void Extract_attaches_weight_and_multi_buy_lines_to_the_item_above(string detail)
    {
        var items = ReceiptLineExtractor.Extract(Ocr("BANANAS 1.26 N", detail, "CILANTRO 0.79 F"));

        Assert.Equal(2, items.Count);
        Assert.Equal("BANANAS", items[0].Description);
        Assert.Equal(detail, items[0].Detail);
        Assert.Null(items[1].Detail);
    }

    [Fact]
    public void Extract_skips_separators_and_lines_with_no_letters()
    {
        var items = ReceiptLineExtractor.Extract(Ocr("----------", "*****", "10/12/26 14:32:07", "( 217 ) 555 - 0147", "MILK 3.48"));

        Assert.Equal("MILK", Assert.Single(items).Description);
    }

    [Fact]
    public void Extract_moves_a_price_printed_on_its_own_line_onto_the_item_above()
    {
        var item = Assert.Single(ReceiptLineExtractor.Extract(Ocr("GREEK YOGURT", "5.49")));

        Assert.Equal(5.49m, item.Price);
    }

    [Theory]
    [InlineData("2 @ 3.49 6.98 F", 6.98)]
    [InlineData("3 @ $0.89 /EA 2.67", 2.67)]
    [InlineData("2.13 LB @ $0.59 /LB 1.26", 1.26)]
    [InlineData("2 X 1.99 3.98", 3.98)]
    public void Extract_takes_the_price_from_a_detail_line_that_prints_its_total(string detail, double total)
    {
        var item = Assert.Single(ReceiptLineExtractor.Extract(Ocr("KRO LARGE EGGS 12CT", detail)));

        Assert.Equal((decimal)total, item.Price);
        Assert.Equal(detail, item.Detail);
    }

    [Theory]
    [InlineData("2 @ 3.49")]               // a unit price, not what the item cost
    [InlineData("1.32 lb @ 2.99/lb")]
    [InlineData("2.13 lb @ 1 lb /0.59")]
    public void Extract_does_not_read_a_unit_price_as_the_items_price(string detail)
    {
        var item = Assert.Single(ReceiptLineExtractor.Extract(Ocr("BANANAS", detail)));

        Assert.Null(item.Price);
    }

    [Fact]
    public void Extract_keeps_the_price_printed_on_the_item_line_over_the_detail_line()
    {
        var item = Assert.Single(ReceiptLineExtractor.Extract(Ocr("LIMES 2.67 F", "3 @ 0.89 2.70")));

        Assert.Equal(2.67m, item.Price);
    }

    [Theory]
    [InlineData("BANANAS 000000004011 KF 1.26 N", "BANANAS", 1.26)]   // Walmart's weighed-item flag
    [InlineData("GV SHRD MOZZ 007874202211 F", "GV SHRD MOZZ", null)]   // OCR split the price onto its own line
    public void Extract_keeps_tax_flags_printed_after_the_item_code_out_of_the_description(string line, string description, double? price)
    {
        var item = Assert.Single(ReceiptLineExtractor.Extract(Ocr(line)));

        Assert.Equal(description, item.Description);
        Assert.Equal((decimal?)price, item.Price);
    }

    [Fact]
    public void Extract_drops_coupon_lines_that_only_hold_codes()
    {
        var items = ReceiptLineExtractor.Extract(Ocr("BLUEBERRIES 5.99 A", "E 0000355 /1234567 3.00-"));

        Assert.Equal(5.99m, Assert.Single(items).Price);
    }

    [Fact]
    public void Extract_keeps_ocr_sequence_numbers_and_confidence()
    {
        var ocr = new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.PartiallySucceeded, "ignored",
        [
            new ReceiptOcrLine(7, "BANANAS 1.26 N", 0.92m),
            new ReceiptOcrLine(8, "2.13 lb @ 0.59 /lb", 0.61m),
            new ReceiptOcrLine(9, "MILK 3.48", 0.88m),
        ]);

        var items = ReceiptLineExtractor.Extract(ocr);

        Assert.Equal([7, 9], items.Select(item => item.SequenceNumber));
        Assert.Equal(0.61m, items[0].LineConfidence);   // the weaker of the item and its detail line
        Assert.Equal(0.88m, items[1].LineConfidence);
    }

    [Fact]
    public void Extract_falls_back_to_text_when_lines_are_absent()
    {
        var ocr = new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, "WALMART\r\n\r\nMILK 3.48\r\n");

        var items = ReceiptLineExtractor.Extract(ocr);

        Assert.Equal(["WALMART", "MILK"], items.Select(item => item.Description));
        Assert.Equal([1, 3], items.Select(item => item.SequenceNumber));
    }

    [Fact]
    public void Extract_returns_nothing_for_failed_ocr_without_text()
    {
        var ocr = new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.Failed, string.Empty, ErrorCode: "NO_TEXT");

        Assert.Empty(ReceiptLineExtractor.Extract(ocr));
    }

    [Fact]
    public void Extract_finds_every_printed_entry_on_the_walmart_fixture()
    {
        var items = ReceiptLineExtractor.Extract(ReceiptFixtures.LoadOcr(ReceiptFixtures.WalmartGrocery));
        var descriptions = items.Select(item => item.Description).ToList();

        Assert.Equal(2, descriptions.Count(description => description == "KRFT SHRD CHDR"));   // duplicate purchase kept
        Assert.Contains("GV WHL MLK 1GAL", descriptions);
        Assert.Contains("DAWN DISH SOAP", descriptions);
        Assert.Equal("2.13 lb @ 0.59 /lb", items.Single(item => item.Description == "BANANAS").Detail);
        Assert.DoesNotContain(items, item => item.Description.StartsWith("2.13"));
    }

    private static ReceiptOcrResult Ocr(params string[] lines)
        => new RawTextPayload(lines).ToOcrResult(Guid.NewGuid());
}
