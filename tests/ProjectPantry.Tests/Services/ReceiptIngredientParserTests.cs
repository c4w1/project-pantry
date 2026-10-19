using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class ReceiptIngredientParserTests
{
    /// <summary>Name is IngredientName for Classified rows and SuggestedIngredientName for rows needing confirmation.</summary>
    public sealed record Expected(
        string Description, ReceiptIngredientStatus Status, string? Name = null, double? Quantity = null, MeasurementUnit? Unit = null);

    private const ReceiptIngredientStatus Classified = ReceiptIngredientStatus.Classified;
    private const ReceiptIngredientStatus Uncertain = ReceiptIngredientStatus.Uncertain;
    private const ReceiptIngredientStatus Unresolved = ReceiptIngredientStatus.Unresolved;
    private const ReceiptIngredientStatus NonFood = ReceiptIngredientStatus.NonFood;

    public static TheoryData<string, Expected[]> Fixtures => new()
    {
        {
            ReceiptFixtures.WalmartGrocery,
            [
                new("KRFT SHRD CHDR", Classified, "Cheddar Cheese"),
                new("GV WHL MLK 1GAL", Classified, "Milk", 1, MeasurementUnit.Gallon),
                new("BNLS CHKN BRST", Classified, "Chicken Breast"),
                new("BANANAS", Classified, "Bananas", 2.13, MeasurementUnit.Pound),
                new("ORG PINEAPPLE CHNK 20OZ", Classified, "Pineapple", 20, MeasurementUnit.Ounce),
                new("GV LG EGGS 18CT", Classified, "Eggs", 18, MeasurementUnit.Count),
                new("DAWN DISH SOAP", NonFood),
                new("KRFT SHRD CHDR", Classified, "Cheddar Cheese"),
            ]
        },
        {
            ReceiptFixtures.KrogerProduce,
            [
                new("AVOCADO HASS", Classified, "Avocados", 4, MeasurementUnit.Count),
                new("ROMA TOMATOES", Classified, "Roma Tomatoes", 1.42, MeasurementUnit.Pound),
                new("YELLOW ONIONS 3LB BAG", Classified, "Yellow Onions", 3, MeasurementUnit.Pound),
                new("KRO 2% REDUCED FAT MILK 1/2 GAL", Classified, "Milk", 0.5, MeasurementUnit.Gallon),
                new("PRIVATE SEL SOURDOUGH BREAD", Classified, "Sourdough Bread"),
                new("GRND BEEF 80/20", Classified, "Ground Beef", 1.96, MeasurementUnit.Pound),
                new("CILANTRO", Classified, "Cilantro"),
            ]
        },
        {
            ReceiptFixtures.CostcoBulk,
            [
                new("KS ORG EGGS 24CT", Classified, "Eggs", 24, MeasurementUnit.Count),
                new("KS WATER 40PK", Classified, "Water", 40, MeasurementUnit.Count),
                new("KS PAPER TOWEL 12RL", NonFood, null, 12, MeasurementUnit.Count),
                new("KS EVOO 2L", Classified, "Olive Oil", 2, MeasurementUnit.Liter),
                new("BNLS SKNLS CHKN THGH 6.5LB", Classified, "Chicken Thighs", 13, MeasurementUnit.Pound),
                new("KS SHRD MOZZ 2.5LB", Classified, "Mozzarella Cheese", 2.5, MeasurementUnit.Pound),
                new("BLUEBERRIES 18OZ", Classified, "Blueberries", 18, MeasurementUnit.Ounce),
            ]
        },
        {
            ReceiptFixtures.TargetMixed,
            [
                new("GG SPAGHETTI 16OZ", Classified, "Spaghetti", 16, MeasurementUnit.Ounce),
                new("GG MARINARA SAUCE 24OZ", Classified, "Marinara Sauce", 24, MeasurementUnit.Ounce),
                new("GOOD&GATHER BABY SPINACH 5OZ", Classified, "Spinach", 5, MeasurementUnit.Ounce),
                new("PARMESAN CHS GRATED 8OZ", Classified, "Parmesan Cheese", 8, MeasurementUnit.Ounce),
                new("GARLIC 3CT", Classified, "Garlic", 3, MeasurementUnit.Count),
                new("UP&UP TRASH BAGS 45CT", NonFood, null, 45, MeasurementUnit.Count),
                new("CLOROX WIPES 75CT", NonFood, null, 75, MeasurementUnit.Count),
                new("CREST TOOTHPASTE 4.1OZ", NonFood, null, 4.1, MeasurementUnit.Ounce),
            ]
        },
        {
            ReceiptFixtures.NoisyAldi,
            [
                new("MILK 2% GAL", Classified, "Milk"),
                new("MlLK 2% GAL", Uncertain, "Milk"),
                new("BROCC0LI CROWNS", Classified, "Broccoli"),
                new("BROCC0LI CROWNS", Classified, "Broccoli"),
                new("CHOBANI GRK YOGURT 32OZ", Classified, "Greek Yogurt", 32, MeasurementUnit.Ounce),
                new("LIMES", Classified, "Limes", 3, MeasurementUnit.Count),
                new("ZZQX PRDCT", Unresolved, "Zzqx Prdct"),
                new("PEPPER", Uncertain, "Bell Peppers"),
                new("organic bananas", Classified, "Bananas"),
            ]
        },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task ParseAsync_classifies_every_product_on_a_fixture_receipt(string fixture, Expected[] expected)
    {
        var entries = await ParseFixtureAsync(fixture);

        Assert.Equal(expected.Length, entries.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            var entry = entries[i];
            Assert.Equal(expected[i].Description, entry.ReceiptDescription);
            Assert.Equal(expected[i].Status, entry.Status);
            Assert.Equal(expected[i].Name, entry.Status == Classified ? entry.IngredientName : entry.SuggestedIngredientName);
            Assert.Equal((decimal?)expected[i].Quantity, entry.Quantity);
            Assert.Equal(expected[i].Unit, entry.Unit);
            Assert.Equal(entry.Status == Classified, entry.IncludeInInventory);
        }
    }

    [Theory]
    [MemberData(nameof(ReceiptFixtures.All), MemberType = typeof(ReceiptFixtures))]
    public async Task ParseAsync_output_satisfies_the_INT02_contract(string fixture)
    {
        var entries = await ParseFixtureAsync(fixture);

        Assert.All(entries, entry => Assert.Empty(ReceiptContractValidation.ValidateIngredient(entry)));
        Assert.Equal(entries.Count, entries.Select(entry => entry.EntryId).Distinct().Count());
        Assert.Equal(entries.OrderBy(entry => entry.OcrLineSequenceNumber), entries);
        Assert.All(entries, entry => Assert.InRange(entry.ClassificationConfidence!.Value, 0m, 1m));

        var import = new ReceiptInventoryImportRequest(Guid.NewGuid(), Guid.NewGuid(), entries);
        Assert.Empty(ReceiptContractValidation.ValidateImportRequest(import));
    }

    [Fact]
    public async Task ParseAsync_output_summarizes_to_the_ticket_json_shape()
    {
        var entries = await ParseFixtureAsync(ReceiptFixtures.WalmartGrocery);

        var result = ClassificationResult.FromEntries(entries);

        Assert.Equal(["Cheddar Cheese", "Milk", "Chicken Breast", "Bananas", "Pineapple", "Eggs"], result.Ingredients);
    }

    [Fact]
    public async Task ParseAsync_keeps_duplicate_lines_as_separate_purchases()
    {
        var entries = await ParseFixtureAsync(ReceiptFixtures.WalmartGrocery);

        var cheddar = entries.Where(entry => entry.IngredientName == "Cheddar Cheese").ToList();
        Assert.Equal(2, cheddar.Count);
        Assert.NotEqual(cheddar[0].EntryId, cheddar[1].EntryId);
    }

    [Fact]
    public async Task ParseAsync_gives_the_same_entry_ids_when_the_same_receipt_is_parsed_again()
    {
        var ocr = ReceiptFixtures.LoadOcr(ReceiptFixtures.KrogerProduce);

        var first = await CreateParser().ParseAsync(ocr);
        var second = await CreateParser().ParseAsync(ocr);
        var otherReceipt = await CreateParser().ParseAsync(ocr with { ReceiptId = Guid.NewGuid() });

        Assert.Equal(first.Select(entry => entry.EntryId), second.Select(entry => entry.EntryId));
        Assert.Empty(first.Select(entry => entry.EntryId).Intersect(otherReceipt.Select(entry => entry.EntryId)));
    }

    [Fact]
    public async Task ParseAsync_asks_for_confirmation_when_ocr_was_unsure_of_a_line()
    {
        var ocr = new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.PartiallySucceeded, "BANANAS 1.26\nMILK 3.48",
            [new ReceiptOcrLine(1, "BANANAS 1.26", 0.95m), new ReceiptOcrLine(2, "MILK 3.48", 0.55m)], 0.75m);

        var entries = await CreateParser().ParseAsync(ocr);

        Assert.Equal(Classified, entries[0].Status);
        Assert.Equal(Uncertain, entries[1].Status);
        Assert.Equal("Milk", entries[1].SuggestedIngredientName);
    }

    [Fact]
    public async Task ParseAsync_returns_nothing_for_failed_ocr()
    {
        var ocr = new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.Failed, string.Empty, ErrorCode: "ENGINE_UNAVAILABLE");

        Assert.Empty(await CreateParser().ParseAsync(ocr));
    }

    [Fact]
    public async Task ParseAsync_returns_nothing_when_the_receipt_has_no_products()
    {
        var ocr = new RawTextPayload(["SUBTOTAL 0.00", "TAX 0.00", "TOTAL 0.00", "THANK YOU"]).ToOcrResult(Guid.NewGuid());

        Assert.Empty(await CreateParser().ParseAsync(ocr));
    }

    [Fact]
    public async Task ParseAsync_rejects_ocr_that_breaks_the_INT01_contract()
    {
        var ocr = new ReceiptOcrResult(Guid.Empty, ReceiptOcrStatus.Succeeded, "MILK 3.48");

        await Assert.ThrowsAsync<ArgumentException>(() => CreateParser().ParseAsync(ocr));
    }

    [Fact]
    public async Task ParseAsync_honors_cancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateParser().ParseAsync(ReceiptFixtures.LoadOcr(ReceiptFixtures.WalmartGrocery), cancelled.Token));
    }

    [Fact]
    public async Task ParseAsync_uses_whichever_classifier_is_injected()
    {
        var classifier = new FixedClassifier(new IngredientClassification(IngredientMatchKind.Exact, 0.99m, "Mystery"));
        var parser = new ReceiptIngredientParser(classifier, NullLogger<ReceiptIngredientParser>.Instance);

        var entries = await parser.ParseAsync(ReceiptFixtures.LoadOcr(ReceiptFixtures.CostcoBulk));

        Assert.All(entries, entry => Assert.Equal("Mystery", entry.IngredientName));
        Assert.Equal("Boneless Skinless Chicken Thighs", classifier.Requests.Single(r => r.ReceiptDescription.Contains("CHKN")).ProductName);
    }

    [Fact]
    public async Task ParseAsync_rejects_a_classifier_that_drops_results()
    {
        var parser = new ReceiptIngredientParser(new FixedClassifier(null), NullLogger<ReceiptIngredientParser>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => parser.ParseAsync(ReceiptFixtures.LoadOcr(ReceiptFixtures.WalmartGrocery)));
    }

    [Fact]
    public async Task Pipeline_runs_from_a_swappable_ocr_processor()
    {
        IReceiptOcrProcessor ocr = new FixtureReceiptOcrProcessor(ReceiptFixtures.TargetMixed);
        var receiptId = Guid.NewGuid();

        var result = await ocr.ExtractAsync(new ReceiptImageInput(receiptId, Stream.Null, "image/png"));
        var entries = await CreateParser().ParseAsync(result);

        Assert.Equal(receiptId, result.ReceiptId);
        Assert.Contains(entries, entry => entry.IngredientName == "Marinara Sauce");
    }

    private static ReceiptIngredientParser CreateParser()
        => new(new RuleBasedIngredientClassifier(), NullLogger<ReceiptIngredientParser>.Instance);

    private static Task<IReadOnlyList<ReceiptIngredientEntry>> ParseFixtureAsync(string fixture)
        => CreateParser().ParseAsync(ReceiptFixtures.LoadOcr(fixture));

    /// <summary>Returns the same classification for every product, or nothing at all when given null.</summary>
    private sealed class FixedClassifier(IngredientClassification? result) : IIngredientClassifier
    {
        public List<ProductClassificationRequest> Requests { get; } = [];

        public Task<IReadOnlyList<IngredientClassification>> ClassifyAsync(
            IReadOnlyList<ProductClassificationRequest> products, CancellationToken cancellationToken = default)
        {
            Requests.AddRange(products);
            IReadOnlyList<IngredientClassification> results = result is null ? [] : products.Select(_ => result).ToList();
            return Task.FromResult(results);
        }
    }
}
