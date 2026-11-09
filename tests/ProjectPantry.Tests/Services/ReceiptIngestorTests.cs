using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;
using static ProjectPantry.Tests.Fixtures.FakeReceiptLineClassifier;

namespace ProjectPantry.Tests.Services;

/// <summary>End to end: real filter, real repositories over in-memory SQLite, fake classifier.</summary>
public sealed class ReceiptIngestorTests
{
    [Fact]
    public async Task IngestAsync_ParsesANoisyReceiptEndToEnd()
    {
        using var test = await Pipeline.CreateAsync("Greek Yogurt", "Broccoli", "Chicken Breast");

        var items = await test.Ingestor.IngestAsync(ReceiptTextFixtures.Read(ReceiptTextFixtures.AldiNoisyOcr), "Aldi");

        Item[] expected =
        [
            new(5, "Milk", ParsedItemSource.Classifier, 0.9m, 1m, MeasurementUnit.Gallon, false),
            new(6, "Milk", ParsedItemSource.Classifier, 0.9m, 1m, MeasurementUnit.Gallon, false),
            new(7, "Broccoli", ParsedItemSource.Classifier, 0.88m, null, null, true),
            new(8, "Broccoli", ParsedItemSource.Classifier, 0.88m, null, null, true),
            new(10, "Greek Yogurt", ParsedItemSource.Classifier, 0.9m, 32m, MeasurementUnit.Ounce, true),
            new(11, "Lime", ParsedItemSource.Classifier, 0.95m, 3m, MeasurementUnit.Count, false),
            new(13, null, ParsedItemSource.Unresolved, 0m, null, null, false),
            new(14, "Chicken Breast", ParsedItemSource.Classifier, 0.93m, null, null, true),
        ];
        Assert.Equal(expected, items.Select(Item.From));
        Assert.Equal(4.99m, items.Single(item => item.NormalizedKey == "ZZQX PRDCT").Price);
    }

    [Fact]
    public async Task IngestAsync_CallsTheClassifierOnceWithDistinctUnresolvedLinesAndKnownNames()
    {
        using var test = await Pipeline.CreateAsync("Greek Yogurt", "Broccoli");

        await test.Ingestor.IngestAsync(ReceiptTextFixtures.Read(ReceiptTextFixtures.AldiNoisyOcr), null);

        var call = Assert.Single(test.Classifier.Calls);
        Assert.Equal(
            ["MILK 2% GAL", "BROCCOLI CROWNS", "CHOBANI GRK YOGURT 32OZ", "LIMES", "ZZQX PRDCT", "BNLS CHKN BRST"],
            call.Lines);
        Assert.Equal(["Broccoli", "Greek Yogurt"], call.KnownIngredientNames);
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public async Task IngestAsync_ReturnsEveryFoodLineOfEachFixtureInOrder(string fixture)
    {
        using var test = await Pipeline.CreateAsync();
        var text = ReceiptTextFixtures.Read(fixture);
        var nonFood = Canned.Where(answer => !answer.IsFood).Select(answer => answer.Raw).ToHashSet();

        var items = await test.Ingestor.IngestAsync(text, null);

        Assert.Single(test.Classifier.Calls);
        Assert.Equal(
            ReceiptLineFilter.Filter(text).Where(line => !nonFood.Contains(line.NormalizedKey)).Select(line => line.SequenceNumber),
            items.Select(item => item.SequenceNumber));
        Assert.All(items, item => Assert.InRange(item.Confidence, 0m, 1m));
        Assert.All(items, item => Assert.Equal(item.Source == ParsedItemSource.Unresolved, item.IngredientName is null));
    }

    public static TheoryData<string> FixtureNames => ReceiptTextFixtures.All;

    [Fact]
    public async Task IngestAsync_DropsNonFoodLines()
    {
        using var test = await Pipeline.CreateAsync();

        var items = await test.Ingestor.IngestAsync(ReceiptTextFixtures.Read(ReceiptTextFixtures.WalmartNeighborhood), "Walmart");

        Assert.DoesNotContain(items, item => item.NormalizedKey == "CLOROX WIPES 75CT");
        Assert.Equal(5, items.Count);
    }

    [Fact]
    public async Task IngestAsync_PrefersThePrintedQuantityOverTheClassifiers()
    {
        using var test = await Pipeline.CreateAsync();
        test.Classifier.Respond = lines => lines.Select(line => Food(line, "Canned Corn", 0.85m, 15m, "oz")).ToList();

        var corn = Assert.Single(await test.Ingestor.IngestAsync("DEL MONTE CORN 15OZ 2.96 N\n2 @ 1.48", null));

        Assert.Equal(2m, corn.Amount);
        Assert.Equal(MeasurementUnit.Count, corn.Unit);
    }

    [Fact]
    public async Task ConfirmedItems_ResolveThroughTheAliasTableWithoutCallingTheClassifier()
    {
        using var test = await Pipeline.CreateAsync("Chicken Breast");
        var text = ReceiptTextFixtures.Read(ReceiptTextFixtures.AldiNoisyOcr);
        var first = await test.Ingestor.IngestAsync(text, "Aldi");

        // The user accepts every suggestion, names the unknown line and corrects the milk.
        var confirmed = first
            .Select(item => new ConfirmedReceiptItem(item.NormalizedKey, item.NormalizedKey switch
            {
                "ZZQX PRDCT" => "Trail Mix",
                "MILK 2% GAL" => "2% Milk",
                _ => item.IngredientName!
            }))
            .ToList();
        await test.Ingestor.ConfirmItemsAsync(confirmed, "Aldi");
        test.Classifier.Calls.Clear();

        var second = await test.Ingestor.IngestAsync(text, "Aldi");

        Assert.Empty(test.Classifier.Calls);
        Assert.All(second, item => Assert.Equal(ParsedItemSource.Alias, item.Source));
        Assert.All(second, item => Assert.Equal(1m, item.Confidence));
        Assert.Equal(first.Select(item => item.SequenceNumber), second.Select(item => item.SequenceNumber));
        Assert.Equal("Trail Mix", second.Single(item => item.NormalizedKey == "ZZQX PRDCT").IngredientName);
        Assert.Equal("2% Milk", second.First(item => item.NormalizedKey == "MILK 2% GAL").IngredientName);
        var chicken = second.Single(item => item.NormalizedKey == "BNLS CHKN BRST");
        Assert.Equal("Chicken Breast", chicken.IngredientName);
        Assert.True(chicken.MatchesExistingIngredient);
        Assert.Equal(3m, second.Single(item => item.NormalizedKey == "LIMES").Amount);   // printed quantity still read
    }

    [Fact]
    public async Task ConfirmedItems_OnlyTheUnconfirmedLinesGoToTheClassifier()
    {
        using var test = await Pipeline.CreateAsync();
        await test.Ingestor.ConfirmItemsAsync([new ConfirmedReceiptItem("BNLS CHKN BRST", "Chicken Breast")], "Aldi");

        var items = await test.Ingestor.IngestAsync(ReceiptTextFixtures.Read(ReceiptTextFixtures.WalmartSupercenter), "Walmart");

        Assert.DoesNotContain("BNLS CHKN BRST", Assert.Single(test.Classifier.Calls).Lines);
        var chicken = items.Single(item => item.NormalizedKey == "BNLS CHKN BRST");
        Assert.Equal(ParsedItemSource.Alias, chicken.Source);
        Assert.Equal(ParsedItemSource.Classifier, items.Single(item => item.NormalizedKey == "TYSON BNLS CHKN BRST").Source);
    }

    [Fact]
    public async Task ConfirmItemsAsync_NormalizesRawLineText()
    {
        using var test = await Pipeline.CreateAsync();

        await test.Ingestor.ConfirmItemsAsync([new ConfirmedReceiptItem("  bnls chkn brst ", "Chicken Breast")], null);

        var aliases = await test.Aliases.LookupAsync(["BNLS CHKN BRST"], null);
        Assert.Equal("Chicken Breast", aliases["BNLS CHKN BRST"].IngredientName);
    }

    [Theory]
    [InlineData("  ", "Milk")]
    [InlineData("12.99", "Milk")]
    [InlineData("MILK", "")]
    public async Task ConfirmItemsAsync_RejectsBlankLinesAndNames(string key, string name)
    {
        using var test = await Pipeline.CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            test.Ingestor.ConfirmItemsAsync([new ConfirmedReceiptItem(key, name)], null));
    }

    [Fact]
    public async Task IngestAsync_LeavesLinesUnresolvedWhenTheClassifierFails()
    {
        using var test = await Pipeline.CreateAsync();
        test.Classifier.Failure = new HttpRequestException("offline");

        var items = await test.Ingestor.IngestAsync(ReceiptTextFixtures.Read(ReceiptTextFixtures.KrogerMultiBuy), "Kroger");

        Assert.Equal(6, items.Count);
        Assert.All(items, item => Assert.Equal(ParsedItemSource.Unresolved, item.Source));
        Assert.Equal(2m, items[0].Amount);   // printed quantities survive
    }

    [Fact]
    public async Task IngestAsync_LeavesMalformedResultsUnresolved()
    {
        using var test = await Pipeline.CreateAsync();
        test.Classifier.Respond = lines =>
        [
            Food("LIMES", "Lime", 1.5m),
            Food("BROCCOLI CROWNS", "Broccoli", 0.9m, 1m, "bunch"),
            Food("BNLS CHKN BRST", "", 0.9m),
        ];

        var items = await test.Ingestor.IngestAsync("LIMES 2.67 F\nBROCCOLI CROWNS 1.99 F\nBNLS CHKN BRST 7.21 F", null);

        Assert.Equal(3, items.Count);
        Assert.All(items, item => Assert.Equal(ParsedItemSource.Unresolved, item.Source));
        Assert.All(items, item => Assert.Null(item.IngredientName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("SUBTOTAL 1.00\nTAX 0.00\nTOTAL 1.00")]
    public async Task IngestAsync_ReturnsNothingAndSkipsTheClassifierWithoutProducts(string text)
    {
        using var test = await Pipeline.CreateAsync();

        Assert.Empty(await test.Ingestor.IngestAsync(text, null));
        Assert.Empty(test.Classifier.Calls);
    }

    [Fact]
    public async Task IngestAsync_HonorsCancellation()
    {
        using var test = await Pipeline.CreateAsync();
        var text = ReceiptTextFixtures.Read(ReceiptTextFixtures.AldiWeekly);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            test.Ingestor.IngestAsync(text, null, new CancellationToken(canceled: true)));

        test.Classifier.Failure = new OperationCanceledException();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.Ingestor.IngestAsync(text, null));
    }

    private sealed record Item(
        int SequenceNumber, string? Name, ParsedItemSource Source, decimal Confidence,
        decimal? Amount, MeasurementUnit? Unit, bool MatchesExisting)
    {
        public static Item From(ParsedReceiptItem item)
            => new(item.SequenceNumber, item.IngredientName, item.Source, item.Confidence, item.Amount, item.Unit,
                item.MatchesExistingIngredient);
    }

    private sealed class Pipeline : IDisposable
    {
        private readonly InMemoryTestDatabase _db;

        private Pipeline(InMemoryTestDatabase db)
        {
            _db = db;
            Aliases = new AliasRepository(db);
            Ingestor = new ReceiptIngestor(Aliases, Classifier, new IngredientRepository(db), NullLogger<ReceiptIngestor>.Instance);
        }

        public FakeReceiptLineClassifier Classifier { get; } = new();

        public AliasRepository Aliases { get; }

        public ReceiptIngestor Ingestor { get; }

        public static async Task<Pipeline> CreateAsync(params string[] pantry)
        {
            var db = await InMemoryTestDatabase.CreateAsync();
            var ingredients = new IngredientRepository(db);
            foreach (var name in pantry)
                await ingredients.AddAsync(new IngredientEntity { Name = name });
            return new Pipeline(db);
        }

        public void Dispose() => _db.Dispose();
    }
}
