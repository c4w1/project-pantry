using System.Globalization;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class ReceiptPriceCheckTests
{
    private static AiReceiptReading Reading(decimal? subtotal, params decimal?[] prices)
        => new(prices.Select((price, index) => new ReceiptLineReading([$"LINE {index}"], true, Price: price)).ToList(), subtotal);

    [Fact]
    public void Prices_that_add_up_to_the_subtotal_raise_nothing()
        => Assert.Null(ReceiptPriceCheck.DescribeMismatch(Reading(5.75m, 3.27m, 1.26m, 1.22m)));

    [Fact]
    public void Lines_with_no_price_count_as_nothing()
        => Assert.Null(ReceiptPriceCheck.DescribeMismatch(Reading(4.53m, null, 3.27m, null, 1.26m, null)));

    [Fact]
    public void A_discount_comes_off_the_sum()
        => Assert.Null(ReceiptPriceCheck.DescribeMismatch(Reading(5.99m, 6.99m, -1.00m)));

    [Theory]
    [InlineData(4.52)]
    [InlineData(4.54)]
    public void A_cent_either_way_is_rounding(double subtotal)
        => Assert.Null(ReceiptPriceCheck.DescribeMismatch(Reading((decimal)subtotal, 3.27m, 1.26m)));

    [Theory]
    [InlineData(4.51)]
    [InlineData(4.55)]
    public void More_than_a_cent_either_way_is_a_mismatch(double subtotal)
        => Assert.NotNull(ReceiptPriceCheck.DescribeMismatch(Reading((decimal)subtotal, 3.27m, 1.26m)));

    [Fact]
    public void A_receipt_with_no_printed_subtotal_cannot_be_checked()
        => Assert.Null(ReceiptPriceCheck.DescribeMismatch(Reading(null, 3.27m, 1.26m)));

    [Fact]
    public void The_message_gives_both_amounts()
    {
        var message = ReceiptPriceCheck.DescribeMismatch(Reading(21.96m, 1.12m, 8.79m, 2.89m));

        Assert.StartsWith("The prices read from this receipt add up to 12.80, but its printed subtotal is 21.96.", message);
    }

    [Fact]
    public void The_message_is_the_same_in_a_culture_that_writes_decimals_with_a_comma()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.Contains("add up to 12.80", ReceiptPriceCheck.DescribeMismatch(Reading(21.96m, 12.80m)));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
