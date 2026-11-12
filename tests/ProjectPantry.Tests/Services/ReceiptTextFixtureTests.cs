using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

/// <summary>
/// The raw-text receipts recovered with the alias work, run through the live pipeline. They caught real
/// faults (items lost as store header, tax flags left in names), so they stay as regression fixtures.
/// </summary>
public sealed class ReceiptTextFixtureTests
{
    /// <summary>Name is IngredientName for Classified rows and SuggestedIngredientName for rows needing confirmation. Key defaults to Description.</summary>
    public sealed record Line(
        string Description,
        ReceiptIngredientStatus Status,
        string? Name,
        double Price,
        double? Quantity = null,
        MeasurementUnit? Unit = null,
        string? Key = null);

    private const ReceiptIngredientStatus Classified = ReceiptIngredientStatus.Classified;
    private const ReceiptIngredientStatus Uncertain = ReceiptIngredientStatus.Uncertain;
    private const ReceiptIngredientStatus Unresolved = ReceiptIngredientStatus.Unresolved;
    private const ReceiptIngredientStatus NonFood = ReceiptIngredientStatus.NonFood;
    private const MeasurementUnit Pound = MeasurementUnit.Pound;
    private const MeasurementUnit Ounce = MeasurementUnit.Ounce;
    private const MeasurementUnit Count = MeasurementUnit.Count;

    public static TheoryData<string, Line[]> Fixtures => new()
    {
        {
            ReceiptTextFixtures.AldiWeekly,
            [
                new("4011 BANANAS", Classified, "Bananas", 1.12, 2.86, Pound, "BANANAS"),
                new("BNLS CHKN BRST VALUE PK", Classified, "Chicken Breast", 8.97),
                new("FRIENDLY FARMS 2% MLK GAL", Classified, "Milk", 2.89),
                new("HAPPY FARMS SHRD CHDR 8OZ", Classified, "Cheddar Cheese", 1.95, 8, Ounce),
                new("AVOCADOS HASS", Classified, "Avocados", 1.00, 4, Count),
                new("L'OVEN FRESH WHT BREAD", Classified, "Bread", 1.39),
                new("GRADE A LG EGGS 18CT", Classified, "Eggs", 3.15, 18, Count),
                new("RADIANCE DISH SOAP", NonFood, null, 1.49),
            ]
        },
        {
            ReceiptTextFixtures.KrogerMeatProduce,
            [
                new("BNLS CHKN BRST FAM PK", Classified, "Chicken Breast", 11.47, 1.32, Pound),
                new("GRND BF 80/20", Classified, "Ground Beef", 5.99),
                new("4062 CUCUMBERS", Classified, "Cucumbers", 1.38, 2, Count, "CUCUMBERS"),
                new("ROMA TOMATOES", Classified, "Roma Tomatoes", 1.53, 1.18, Pound),
                new("KRO BABY SPINACH 5OZ", Classified, "Spinach", 2.50, 5, Ounce),
            ]
        },
        {
            ReceiptTextFixtures.KrogerMultiBuy,
            [
                new("KRO LARGE EGGS 12CT", Classified, "Eggs", 6.98, 24, Count),
                new("YOPLAIT ORIG STRWBRY 6OZ", Classified, "Strawberries", 2.76, 24, Ounce),
                new("SIMPLE TRUTH ORG BLUEBERRIES", Classified, "Blueberries", 4.99),
                new("KRO WHL MLK GAL", Classified, "Milk", 3.29),
                new("COCA COLA 12PK 12OZ", Unresolved, "Coca Cola", 7.99, 12, Count),
                new("BNLS CHKN THGH", Classified, "Chicken Thighs", 6.42),
            ]
        },
        {
            ReceiptTextFixtures.WalmartSupercenter,
            [
                new("GV WHL MLK 1GAL", Classified, "Milk", 3.27, 1, MeasurementUnit.Gallon),
                new("BANANAS", Classified, "Bananas", 1.26, 2.13, Pound),
                new("GV LG EGGS 18CT", Classified, "Eggs", 4.12, 18, Count),
                new("TYSON BNLS CHKN BRST", Classified, "Chicken Breast", 9.84),
                new("BNLS CHKN BRST", Classified, "Chicken Breast", 9.84),
                new("GV PEANUT BUTTER", Classified, "Peanut Butter", 2.18),
                new("BOUNTY PAPER TOWEL", NonFood, null, 8.97),
                new("DEL MONTE CORN 15OZ", Classified, "Corn", 2.96, 30, Ounce),
            ]
        },
        {
            ReceiptTextFixtures.WalmartNeighborhood,
            [
                new("GV SHRD MOZZ", Classified, "Mozzarella Cheese", 2.24),
                new("RED ONIONS", Classified, "Red Onions", 1.67, 1.44, Pound),
                new("ROTEL ORIG 10OZ", Unresolved, "Rotel Orig", 1.18, 10, Ounce),
                new("GV OLV OIL 17OZ", Classified, "Olive Oil", 5.97, 17, Ounce),
                new("CLOROX WIPES 75CT", NonFood, null, 4.97, 75, Count),
                new("GV HONEY 12OZ", Classified, "Honey", 3.84, 12, Ounce),
            ]
        },
        {
            ReceiptTextFixtures.AldiNoisyOcr,
            [
                new("MlLK 2% GAL", Uncertain, "Milk", 2.89, Key: "MILK 2% GAL"),
                new("MILK 2% GAL", Classified, "Milk", 2.89),
                new("BROCC0LI CROWNS", Classified, "Broccoli", 1.99, Key: "BROCCOLI CROWNS"),
                new("BROCC0LI CROWNS", Classified, "Broccoli", 1.99, Key: "BROCCOLI CROWNS"),
                new("CHOBANI GRK YOGURT 32OZ", Classified, "Greek Yogurt", 5.49, 32, Ounce),
                new("LIMES", Classified, "Limes", 2.67, 3, Count),
                new("ZZQX PRDCT", Unresolved, "Zzqx Prdct", 4.99),
                new("bnls chkn brst", Classified, "Chicken Breast", 7.21, Key: "BNLS CHKN BRST"),
            ]
        },
    };

    public static TheoryData<string> FixtureNames => ReceiptTextFixtures.All;

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task The_live_pipeline_reads_every_item_on_the_receipt(string fixture, Line[] expected)
    {
        var ocr = Ocr(ReceiptTextFixtures.Read(fixture));

        var entries = await CreateParser().ParseAsync(ocr);
        var products = NonProductLineFilter.Filter(ReceiptLineExtractor.Extract(ocr)).Products;

        var actual = entries.Zip(products, (entry, product) => new Line(
            entry.ReceiptDescription,
            entry.Status,
            entry.Status == Classified ? entry.IngredientName : entry.SuggestedIngredientName,
            (double)product.Price!.Value,
            (double?)entry.Quantity,
            entry.Unit,
            ProductNameNormalizer.AliasKey(entry.ReceiptDescription))).ToArray();

        Assert.Equal(expected.Length, entries.Count);
        Assert.Equal(expected.Select(line => line with { Key = line.Key ?? line.Description }), actual);
    }

    [Theory]
    [InlineData(ReceiptTextFixtures.AldiWeekly, "ALDI")]
    [InlineData(ReceiptTextFixtures.KrogerMeatProduce, "Kroger")]
    [InlineData(ReceiptTextFixtures.KrogerMultiBuy, "Kroger")]
    [InlineData(ReceiptTextFixtures.WalmartSupercenter, "Walmart")]
    [InlineData(ReceiptTextFixtures.WalmartNeighborhood, "Walmart")]
    [InlineData(ReceiptTextFixtures.AldiNoisyOcr, null)]   // the header reads "ALDl"
    public async Task The_store_learned_under_is_the_one_the_retailer_lane_identifies(string fixture, string? store)
    {
        var retailer = await new RetailerIdentifier().IdentifyAsync(Ocr(ReceiptTextFixtures.Read(fixture)));

        Assert.Equal(store, retailer.NormalizedName);
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Product_lines_keep_receipt_order_and_their_printed_text(string fixture)
    {
        var text = ReceiptTextFixtures.Read(fixture);
        var printed = text.Replace("\r", string.Empty).Split('\n');

        var lines = NonProductLineFilter.Filter(ReceiptLineExtractor.Extract(Ocr(text))).Products;

        Assert.NotEmpty(lines);
        Assert.Equal(lines.OrderBy(line => line.SequenceNumber), lines);
        Assert.All(lines, line => Assert.Equal(printed[line.SequenceNumber - 1].Trim(), line.RawText));
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Alias_keys_do_not_change_when_applied_twice(string fixture)
    {
        var lines = NonProductLineFilter.Filter(ReceiptLineExtractor.Extract(Ocr(ReceiptTextFixtures.Read(fixture)))).Products;

        Assert.All(lines, line =>
        {
            var key = ProductNameNormalizer.AliasKey(line.Description);
            Assert.NotEmpty(key);
            Assert.Equal(key, ProductNameNormalizer.AliasKey(key));
        });
    }

    [Fact]
    public void One_product_has_one_alias_key_across_stores_and_scans()
    {
        Assert.Contains("BNLS CHKN BRST", Keys(ReceiptTextFixtures.WalmartSupercenter));
        Assert.Contains("BNLS CHKN BRST", Keys(ReceiptTextFixtures.AldiNoisyOcr));   // printed lower-case
    }

    private static IEnumerable<string> Keys(string fixture)
        => NonProductLineFilter.Filter(ReceiptLineExtractor.Extract(Ocr(ReceiptTextFixtures.Read(fixture)))).Products
            .Select(line => ProductNameNormalizer.AliasKey(line.Description));

    private static ReceiptOcrResult Ocr(string text) => new(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, text);

    private static ReceiptIngredientParser CreateParser()
        => new(new RuleBasedIngredientClassifier(), new FakeAliasRepository(), new IngredientSuggestionServiceTests.FakeIngredientRepository(),
            NullLogger<ReceiptIngredientParser>.Instance);
}
