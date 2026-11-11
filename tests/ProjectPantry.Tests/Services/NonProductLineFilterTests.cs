using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class NonProductLineFilterTests
{
    [Theory]
    [InlineData("SUBTOTAL 32.13", NonProductLineReason.Total)]
    [InlineData("TOTAL 32.49", NonProductLineReason.Total)]
    [InlineData("**** BALANCE 21.75", NonProductLineReason.Total)]
    [InlineData("TOTAL SAVINGS 1.50", NonProductLineReason.Total)]
    [InlineData("TAX 1 7.250 % 0.36", NonProductLineReason.Tax)]
    [InlineData("T = MN TAX 6.87500 on 17.27 1.19", NonProductLineReason.Tax)]
    [InlineData("HST 13% 2.60", NonProductLineReason.Tax)]
    [InlineData("SALES TAX 0.42", NonProductLineReason.Tax)]
    [InlineData("PST 7% 1.40", NonProductLineReason.Tax)]
    [InlineData("VISA TEND 32.49", NonProductLineReason.Payment)]
    [InlineData("CASH TEND 30.00", NonProductLineReason.Payment)]
    [InlineData("CHANGE DUE 0.00", NonProductLineReason.Payment)]
    [InlineData("DEBIT CARD PURCHASE", NonProductLineReason.Payment)]
    [InlineData("REF# 123456 AUTH# 654321", NonProductLineReason.Payment)]
    [InlineData("AID: A0000000031010", NonProductLineReason.Payment)]
    [InlineData("Tran ID#: 123456789", NonProductLineReason.Payment)]
    [InlineData("VISA **** **** **** 1234", NonProductLineReason.CardNumber)]
    [InlineData("XXXXXXXXXXXX1234 CHIP Read", NonProductLineReason.CardNumber)]
    [InlineData("*1234 MASTERCARD CHARGE 30.44", NonProductLineReason.CardNumber)]
    [InlineData("Member 111122223333", NonProductLineReason.Loyalty)]
    [InlineData("FUEL POINTS EARNED TODAY 22", NonProductLineReason.Loyalty)]
    [InlineData("Target Circle earnings 0.29", NonProductLineReason.Loyalty)]
    [InlineData("KRO PLUS CARD SAVINGS 1.00-", NonProductLineReason.Discount)]
    [InlineData("Target Circle 10% off -0.37", NonProductLineReason.Discount)]
    [InlineData("Regular Price 3.69", NonProductLineReason.Discount)]
    [InlineData("MFR COUPON 1.00", NonProductLineReason.Discount)]
    [InlineData("THANK YOU FOR SHOPPING", NonProductLineReason.Footer)]
    [InlineData("# ITEMS SOLD 8", NonProductLineReason.Footer)]
    [InlineData("Please Come Again", NonProductLineReason.Footer)]
    [InlineData("ST# 01234 OP# 000123 TE# 12 TR# 04567", NonProductLineReason.StoreInfo)]
    [InlineData("STORE 00412 (513) 555-0199", NonProductLineReason.StoreInfo)]
    [InlineData("MANAGER JANE DOE", NonProductLineReason.StoreInfo)]
    [InlineData("2900 S MAIN ST", NonProductLineReason.StoreInfo)]
    [InlineData("4521 W 95TH ST", NonProductLineReason.StoreInfo)]
    [InlineData("12 OAK DR", NonProductLineReason.StoreInfo)]
    [InlineData("1801 10th Ave NW", NonProductLineReason.StoreInfo)]
    [InlineData("Issaquah, WA 98027", NonProductLineReason.StoreInfo)]
    [InlineData("RECEIPT ID: 1234-5678-9012-3456", NonProductLineReason.StoreInfo)]
    [InlineData("10/15/2026 07:41 PM", NonProductLineReason.StoreInfo)]
    [InlineData("HEALTH AND BEAUTY", NonProductLineReason.DepartmentHeader)]
    [InlineData("HOME", NonProductLineReason.DepartmentHeader)]
    public void GetReason_recognizes_non_product_lines(string line, NonProductLineReason expected)
    {
        Assert.Equal(expected, NonProductLineFilter.GetReason(Line(line)));
    }

    [Theory]
    [InlineData("KRFT SHRD CHDR 002100061183 F 2.98 N")]
    [InlineData("GV WHL MLK 1GAL 007874213040 F 3.48 N")]
    [InlineData("KRO 2% REDUCED FAT MILK 1/2 GAL 2.29 F")]
    [InlineData("GRND BEEF 80/20 7.84 F")]
    [InlineData("DAWN DISH SOAP 003700097813 4.97 X")]   // non-food, but still a product
    [InlineData("TOTAL CEREAL 3.99")]
    [InlineData("CASHEWS 6.49")]
    [InlineData("CHOCOLATE CHIP COOKIES 3.29")]
    [InlineData("KOOL AID 0.25")]
    [InlineData("MEMBER'S MARK PAPER PLATES 8.98")]
    [InlineData("E 1234567 KS ORG EGGS 24CT 7.99 A")]
    [InlineData("organic bananas 1.49")]
    public void GetReason_keeps_product_lines(string line)
    {
        Assert.Null(NonProductLineFilter.GetReason(Line(line)));
    }

    // A leading count or item code followed by a word such as DR, PL or LN looked like a street address.
    [Theory]
    [InlineData("12 PK DR PEPPER 5.99")]
    [InlineData("078000082401 DR PEPPER 12PK 5.98")]
    [InlineData("6 CT PL TOMATOES 2.50")]
    [InlineData("3 LN CUISINE MEALS 9.00")]
    [InlineData("MANAGER SPECIAL BEEF 5.99")]
    [InlineData("BREAD BEST BY 11/12/26 2.99")]
    public void GetReason_keeps_a_priced_line_that_looks_like_store_information(string line)
    {
        Assert.Null(NonProductLineFilter.GetReason(Line(line)));
    }

    // PST is also how receipts abbreviate pasta.
    [Theory]
    [InlineData("BARILLA PST 16OZ 1.99")]
    [InlineData("PST SAUCE 2.49")]
    public void GetReason_keeps_a_product_abbreviated_to_PST(string line)
    {
        Assert.Null(NonProductLineFilter.GetReason(Line(line)));
    }

    [Fact]
    public void Filter_keeps_priced_products_and_still_drops_the_address_and_tax_lines()
    {
        var result = Filter(
            "KROGER",
            "2900 S MAIN ST",
            "MILK WHL 1GAL 2.99",
            "12 PK DR PEPPER 5.99",
            "078000082401 DR PEPPER 12PK 5.98",
            "6 CT PL TOMATOES 2.50",
            "BARILLA PST 16OZ 1.99",
            "TAX 1.25",
            "TOTAL 19.71");

        Assert.Equal(
            ["MILK WHL 1GAL 2.99", "12 PK DR PEPPER 5.99", "078000082401 DR PEPPER 12PK 5.98", "6 CT PL TOMATOES 2.50", "BARILLA PST 16OZ 1.99"],
            result.Products.Select(line => line.RawText));
        Assert.Contains(result.Removed, removed => removed.Line.RawText == "2900 S MAIN ST");
        Assert.Contains(result.Removed, removed => removed.Line.RawText == "TAX 1.25" && removed.Reason == NonProductLineReason.Tax);
    }

    [Fact]
    public void Filter_treats_unpriced_lines_before_the_first_product_as_the_store_header()
    {
        var result = Filter("WALMART", "Save money. Live better.", "MILK 3.48 N", "BREAD");

        Assert.Equal(["MILK", "BREAD"], result.Products.Select(line => line.Description));
        Assert.All(result.Removed, removed => Assert.Equal(NonProductLineReason.StoreHeader, removed.Reason));
    }

    [Fact]
    public void Filter_keeps_an_item_whose_price_is_on_its_detail_line_before_the_first_priced_item()
    {
        var result = Filter("KROGER", "KRO LARGE EGGS 12CT", "  2 @ 3.49    6.98 F", "KRO WHL MLK GAL  3.29 F");

        Assert.Equal(["KRO LARGE EGGS 12CT", "KRO WHL MLK GAL"], result.Products.Select(line => line.Description));
        Assert.Equal(NonProductLineReason.StoreHeader, Assert.Single(result.Removed).Reason);
    }

    [Fact]
    public void Filter_keeps_an_item_with_a_multi_buy_line_that_prints_no_total()
    {
        var result = Filter("KROGER", "AVOCADOS", "  4 @ 0.25", "KRO WHL MLK GAL  3.29 F");

        Assert.Equal(["AVOCADOS", "KRO WHL MLK GAL"], result.Products.Select(line => line.Description));
    }

    // Lines from the receipts recovered with the alias work.
    [Theory]
    [InlineData("SUBTOTAL 21.96")]
    [InlineData("TOTAL 22.07")]
    [InlineData("**** BALANCE 21.37")]
    [InlineData("TAX 0.11")]
    [InlineData("TAX 1  6.500 % 0.58")]
    [InlineData("CHANGE DUE 0.00")]
    [InlineData("CASH TEND 40.00")]
    [InlineData("VISA CREDIT **** **** **** 4417")]
    [InlineData("CARD # ************4821")]
    [InlineData("DEBIT 22.07")]
    [InlineData("APPROVAL # 08812Z")]
    [InlineData("DIGITAL COUPON 1.00-")]
    [InlineData("SC KROGER SAVINGS 0.50-")]
    [InlineData("COUPON YOPLAIT 0.50-")]
    [InlineData("FUEL POINTS EARNED TODAY 21")]
    [InlineData("ST# 05260 OP# 009044 TE# 44 TR# 01962")]
    [InlineData("(630) 555-0142")]
    [InlineData("1250 W ROOSEVELT RD")]
    [InlineData("WHEATON IL 60187")]
    [InlineData("10/24/26  5:42 PM")]
    [InlineData("0 78742 01234 5")]
    [InlineData("629000123456")]
    [InlineData("# ITEMS SOLD 9")]
    [InlineData("THANK YOU FOR SHOPPING AT ALDI")]
    public void Filter_drops_a_non_item_line_wherever_it_is_printed(string nonItem)
    {
        // Last, so only the line-level rules can remove it (the footer rule needs a total above it).
        var result = Filter("GV PEANUT BUTTER 2.18 N", "GV HONEY 12OZ 3.84 N", nonItem);

        Assert.Equal(["GV PEANUT BUTTER", "GV HONEY 12OZ"], result.Products.Select(line => line.Description));
    }

    [Fact]
    public void Filter_without_any_prices_keeps_every_plain_line()
    {
        var result = Filter("Cheddar cheese", "Pineapple chunks", "TOTAL");

        Assert.Equal(["Cheddar cheese", "Pineapple chunks"], result.Products.Select(line => line.Description));
    }

    [Fact]
    public void Filter_treats_everything_after_the_grand_total_as_footer()
    {
        var result = Filter("MILK 3.48 N", "TOTAL 3.48", "Please keep this receipt", "Survey code ABC123");

        Assert.Equal("MILK", Assert.Single(result.Products).Description);
        Assert.Equal(NonProductLineReason.Total, result.Removed[0].Reason);
        Assert.Equal(NonProductLineReason.Footer, result.Removed[1].Reason);
        Assert.Equal(NonProductLineReason.Footer, result.Removed[2].Reason);
    }

    [Fact]
    public void Filter_does_not_treat_subtotal_as_the_end_of_the_items()
    {
        var result = Filter("MILK 3.48 N", "SUBTOTAL 3.48", "BREAD 2.50 N", "TOTAL 5.98");

        Assert.Equal(["MILK", "BREAD"], result.Products.Select(line => line.Description));
    }

    [Fact]
    public void Filter_accounts_for_every_line_in_order()
    {
        var lines = ReceiptLineExtractor.Extract(ReceiptFixtures.LoadOcr(ReceiptFixtures.WalmartGrocery));

        var result = NonProductLineFilter.Filter(lines);

        Assert.Equal(lines.Count, result.Products.Count + result.Removed.Count);
        Assert.Equal(result.Products.OrderBy(line => line.SequenceNumber), result.Products);
    }

    public static TheoryData<string, string[]> FixtureProducts => new()
    {
        {
            ReceiptFixtures.WalmartGrocery,
            ["KRFT SHRD CHDR", "GV WHL MLK 1GAL", "BNLS CHKN BRST", "BANANAS", "ORG PINEAPPLE CHNK 20OZ",
             "GV LG EGGS 18CT", "DAWN DISH SOAP", "KRFT SHRD CHDR"]
        },
        {
            ReceiptFixtures.KrogerProduce,
            ["AVOCADO HASS", "ROMA TOMATOES", "YELLOW ONIONS 3LB BAG", "KRO 2% REDUCED FAT MILK 1/2 GAL",
             "PRIVATE SEL SOURDOUGH BREAD", "GRND BEEF 80/20", "CILANTRO"]
        },
        {
            ReceiptFixtures.CostcoBulk,
            ["KS ORG EGGS 24CT", "KS WATER 40PK", "KS PAPER TOWEL 12RL", "KS EVOO 2L",
             "BNLS SKNLS CHKN THGH 6.5LB", "KS SHRD MOZZ 2.5LB", "BLUEBERRIES 18OZ"]
        },
        {
            ReceiptFixtures.TargetMixed,
            ["GG SPAGHETTI 16OZ", "GG MARINARA SAUCE 24OZ", "GOOD&GATHER BABY SPINACH 5OZ", "PARMESAN CHS GRATED 8OZ",
             "GARLIC 3CT", "UP&UP TRASH BAGS 45CT", "CLOROX WIPES 75CT", "CREST TOOTHPASTE 4.1OZ"]
        },
        {
            ReceiptFixtures.NoisyAldi,
            ["MILK 2% GAL", "MlLK 2% GAL", "BROCC0LI CROWNS", "BROCC0LI CROWNS", "CHOBANI GRK YOGURT 32OZ",
             "LIMES", "ZZQX PRDCT", "PEPPER", "organic bananas"]
        },
    };

    [Theory]
    [MemberData(nameof(FixtureProducts))]
    public void Filter_keeps_exactly_the_purchased_products_on_each_fixture(string fixture, string[] expected)
    {
        var lines = ReceiptLineExtractor.Extract(ReceiptFixtures.LoadOcr(fixture));

        var result = NonProductLineFilter.Filter(lines);

        Assert.Equal(expected, result.Products.Select(line => line.Description));
    }

    private static ReceiptLineItem Line(string text)
        => Assert.Single(ReceiptLineExtractor.Extract(new RawTextPayload([text]).ToOcrResult(Guid.NewGuid())));

    private static ReceiptLineFilterResult Filter(params string[] lines)
        => NonProductLineFilter.Filter(ReceiptLineExtractor.Extract(new RawTextPayload(lines).ToOcrResult(Guid.NewGuid())));
}
