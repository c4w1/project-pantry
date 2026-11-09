using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class ReceiptLineFilterTests
{
    public sealed record Expected(string Key, double Price, double? Amount = null, MeasurementUnit? Unit = null, double? UnitPrice = null);

    private const MeasurementUnit Pound = MeasurementUnit.Pound;
    private const MeasurementUnit Ounce = MeasurementUnit.Ounce;
    private const MeasurementUnit Count = MeasurementUnit.Count;

    public static TheoryData<string, Expected[]> Fixtures => new()
    {
        {
            ReceiptTextFixtures.AldiWeekly,
            [
                new("BANANAS", 1.12, 2.86, Pound, 0.39),
                new("BNLS CHKN BRST VALUE PK", 8.97),
                new("FRIENDLY FARMS 2% MLK GAL", 2.89),
                new("HAPPY FARMS SHRD CHDR 8OZ", 1.95, 8, Ounce),
                new("AVOCADOS HASS", 1.00, 4, Count, 0.25),
                new("L'OVEN FRESH WHT BREAD", 1.39),
                new("GRADE A LG EGGS 18CT", 3.15, 18, Count),
                new("RADIANCE DISH SOAP", 1.49),
            ]
        },
        {
            ReceiptTextFixtures.KrogerMeatProduce,
            [
                new("BNLS CHKN BRST FAM PK", 11.47, 1.32, Pound, 2.99),
                new("GRND BF 80/20", 5.99),
                new("CUCUMBERS", 1.38, 2, Count, 0.69),
                new("ROMA TOMATOES", 1.53, 1.18, Pound, 1.29),
                new("KRO BABY SPINACH 5OZ", 2.50, 5, Ounce),
            ]
        },
        {
            ReceiptTextFixtures.KrogerMultiBuy,
            [
                new("KRO LARGE EGGS 12CT", 6.98, 2, Count, 3.49),
                new("YOPLAIT ORIG STRWBRY 6OZ", 2.76, 4, Count, 0.69),
                new("SIMPLE TRUTH ORG BLUEBERRIES", 4.99),
                new("KRO WHL MLK GAL", 3.29),
                new("COCA COLA 12PK 12OZ", 7.99, 12, Count),
                new("BNLS CHKN THGH", 6.42),
            ]
        },
        {
            ReceiptTextFixtures.WalmartSupercenter,
            [
                new("GV WHL MLK 1GAL", 3.27, 1, MeasurementUnit.Gallon),
                new("BANANAS", 1.26, 2.13, Pound, 0.59),
                new("GV LG EGGS 18CT", 4.12, 18, Count),
                new("TYSON BNLS CHKN BRST", 9.84),
                new("BNLS CHKN BRST", 9.84),
                new("GV PEANUT BUTTER", 2.18),
                new("BOUNTY PAPER TOWEL", 8.97),
                new("DEL MONTE CORN 15OZ", 2.96, 2, Count, 1.48),
            ]
        },
        {
            ReceiptTextFixtures.WalmartNeighborhood,
            [
                new("GV SHRD MOZZ", 2.24),
                new("RED ONIONS", 1.67, 1.44, Pound, 1.16),
                new("ROTEL ORIG 10OZ", 1.18, 10, Ounce),
                new("GV OLV OIL 17OZ", 5.97, 17, Ounce),
                new("CLOROX WIPES 75CT", 4.97, 75, Count),
                new("GV HONEY 12OZ", 3.84, 12, Ounce),
            ]
        },
        {
            ReceiptTextFixtures.AldiNoisyOcr,
            [
                new("MILK 2% GAL", 2.89),
                new("MILK 2% GAL", 2.89),
                new("BROCCOLI CROWNS", 1.99),
                new("BROCCOLI CROWNS", 1.99),
                new("CHOBANI GRK YOGURT 32OZ", 5.49, 32, Ounce),
                new("LIMES", 2.67, 3, Count, 0.89),
                new("ZZQX PRDCT", 4.99),
                new("BNLS CHKN BRST", 7.21),
            ]
        },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Filter_KeepsExactlyTheProductLinesOfEachFixture(string fixture, Expected[] expected)
    {
        var lines = ReceiptLineFilter.Filter(ReceiptTextFixtures.Read(fixture));

        var actual = lines
            .Select(line => new Expected(line.NormalizedKey, (double)line.Price!.Value, (double?)line.Amount, line.Unit, (double?)line.UnitPrice))
            .ToArray();
        Assert.Equal(expected, actual);
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Filter_KeepsReceiptOrderAndRawText(string fixture)
    {
        var text = ReceiptTextFixtures.Read(fixture);
        var printed = text.Replace("\r", string.Empty).Split('\n');

        var lines = ReceiptLineFilter.Filter(text);

        Assert.NotEmpty(lines);
        Assert.Equal(lines.OrderBy(line => line.SequenceNumber), lines);
        Assert.All(lines, line => Assert.Equal(printed[line.SequenceNumber - 1].Trim(), line.RawText));
    }

    public static TheoryData<string> FixtureNames => ReceiptTextFixtures.All;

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
    public void Filter_DropsNonItemLines(string nonItem)
    {
        // Last, so only the line-level rules can remove it (the footer rule needs a total above it).
        var lines = ReceiptLineFilter.Filter($"GV PEANUT BUTTER 2.18 N\nGV HONEY 12OZ 3.84 N\n{nonItem}");

        Assert.Equal(["GV PEANUT BUTTER", "GV HONEY 12OZ"], lines.Select(line => line.NormalizedKey));
    }

    [Fact]
    public void Filter_DropsTheStoreHeaderBeforeTheFirstPricedItem()
    {
        var lines = ReceiptLineFilter.Filter("KROGER\nFresh for Everyone\nBANANAS 1.12 F");

        Assert.Equal("BANANAS", Assert.Single(lines).NormalizedKey);
    }

    [Fact]
    public void Filter_ReadsAWeighedLineAsEntered()
    {
        var line = Assert.Single(ReceiptLineFilter.Filter("BNLS CHKN BRST 3.95 F\n  1.32 lb @ 2.99/lb"));

        Assert.Equal(1.32m, line.Amount);
        Assert.Equal(MeasurementUnit.Pound, line.Unit);
        Assert.Equal(2.99m, line.UnitPrice);
        Assert.Equal(3.95m, line.Price);
    }

    [Fact]
    public void Filter_ReadsAMultiBuyLineAsEnteredAndTakesItsPrice()
    {
        var line = Assert.Single(ReceiptLineFilter.Filter("KRO LARGE EGGS 12CT\n  2 @ 3.49    6.98 F"));

        Assert.Equal(2m, line.Amount);
        Assert.Equal(MeasurementUnit.Count, line.Unit);
        Assert.Equal(3.49m, line.UnitPrice);
        Assert.Equal(6.98m, line.Price);
    }

    [Fact]
    public void Filter_ReadsAMultiBuyPrintedOnTheItemLine()
    {
        var line = Assert.Single(ReceiptLineFilter.Filter("BNLS CHKN BRST 2 @ 3.49 6.98"));

        Assert.Equal("BNLS CHKN BRST", line.NormalizedKey);
        Assert.Equal(2m, line.Amount);
        Assert.Equal(3.49m, line.UnitPrice);
        Assert.Equal(6.98m, line.Price);
    }

    [Theory]
    [InlineData("LG EGGS 1 DZ 2.99")]            // no dozen unit; 12 Count would be a conversion
    [InlineData("SWEET PEPPERS 2.49")]
    public void Filter_LeavesTheQuantityEmptyWhenNothingUsableIsPrinted(string text)
    {
        var line = Assert.Single(ReceiptLineFilter.Filter(text));

        Assert.Null(line.Amount);
        Assert.Null(line.Unit);
    }

    [Fact]
    public void Filter_DoesNotMultiplyACountByThePackageSize()
    {
        var line = Assert.Single(ReceiptLineFilter.Filter("DEL MONTE CORN 15OZ 2.96 N\n2 @ 1.48"));

        Assert.Equal(2m, line.Amount);
        Assert.Equal(MeasurementUnit.Count, line.Unit);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\r\n ")]
    [InlineData("SUBTOTAL 1.00\nTOTAL 1.00")]
    public void Filter_ReturnsNothingWithoutProducts(string text)
        => Assert.Empty(ReceiptLineFilter.Filter(text));

    [Theory]
    [InlineData(" bnls  chkn   brst ", "BNLS CHKN BRST")]
    [InlineData("MlLK 2% GAL", "MILK 2% GAL")]
    [InlineData("BROCC0LI CROWNS", "BROCCOLI CROWNS")]
    [InlineData("4011 BANANAS", "BANANAS")]
    [InlineData("GV SHRD MOZZ F", "GV SHRD MOZZ")]
    [InlineData("BANANAS KF", "BANANAS")]
    [InlineData("BANANAS 2.13 LB @ 0.59/LB", "BANANAS")]
    [InlineData("BNLS CHKN BRST 2 @ 3.49", "BNLS CHKN BRST")]
    [InlineData("COKE ZERO QTY 3", "COKE ZERO")]
    [InlineData("**HONEY CRISP APPLES**", "HONEY CRISP APPLES")]
    [InlineData("L'OVEN FRESH WHT BREAD", "L'OVEN FRESH WHT BREAD")]
    [InlineData("CHOBANI GRK YOGURT 32OZ", "CHOBANI GRK YOGURT 32OZ")]
    public void NormalizedKey_UpperCasesAndStripsCodesPricesAndQuantities(string description, string expected)
        => Assert.Equal(expected, ReceiptLineFilter.NormalizedKey(description));

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void NormalizedKey_IsStableWhenAppliedTwice(string fixture)
    {
        foreach (var line in ReceiptLineFilter.Filter(ReceiptTextFixtures.Read(fixture)))
            Assert.Equal(line.NormalizedKey, ReceiptLineFilter.NormalizedKey(line.NormalizedKey));
    }

    [Fact]
    public void NormalizedKey_IsTheSameForOneProductAcrossStoresAndScans()
    {
        var walmart = ReceiptLineFilter.Filter(ReceiptTextFixtures.Read(ReceiptTextFixtures.WalmartSupercenter));
        var aldi = ReceiptLineFilter.Filter(ReceiptTextFixtures.Read(ReceiptTextFixtures.AldiNoisyOcr));

        Assert.Contains(walmart, line => line.NormalizedKey == "BNLS CHKN BRST");
        Assert.Contains(aldi, line => line.NormalizedKey == "BNLS CHKN BRST");   // printed lower-case
    }
}
