using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

/// <summary>What the parser does with lines the AI reader read, and with those lines once they are edited.</summary>
public sealed class ReceiptIngredientParserAiReadingTests
{
    private static readonly Guid ReceiptId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly ReceiptLineReading Store = new(["FRESH MART"], IsFood: false);
    private static readonly ReceiptLineReading Total = new(["TOTAL 8.53"], IsFood: false);
    private static readonly ReceiptLineReading Milk = new(
        ["GV WHL MLK 1GAL 3.27 N"], IsFood: true, "whole milk", new ParsedQuantity(1m, MeasurementUnit.Gallon), 3.27m);
    private static readonly ReceiptLineReading Bananas = new(
        ["BANANAS", "2.13 lb @ 0.59 /lb 1.26 N"], IsFood: true, "bananas", new ParsedQuantity(2.13m, MeasurementUnit.Pound), 1.26m);
    private static readonly ReceiptLineReading Soap = new(["DAWN DISH SOAP 4.00 X"], IsFood: false, "dish soap", Price: 4.00m);

    private readonly CountingClassifier _classifier = new();

    private ReceiptIngredientParser CreateParser(IAliasRepository? aliases = null, IIngredientRepository? pantry = null)
        => new(
            _classifier,
            aliases ?? new FakeAliasRepository(),
            pantry ?? new IngredientSuggestionServiceTests.FakeIngredientRepository(),
            NullLogger<ReceiptIngredientParser>.Instance);

    private static ReceiptOcrResult Read(params ReceiptLineReading[] readings)
        => AiReadingConverter.ToOcrResult(new AiReceiptReading(readings, Subtotal: null), ReceiptId);

    /// <summary>What the upload page does: drop or change lines by position, then number them again.</summary>
    private static ReceiptOcrResult Reviewed(ReceiptOcrResult result, Func<List<ReceiptOcrLine>, IEnumerable<ReceiptOcrLine>> review)
    {
        var lines = review(result.Lines!.ToList())
            .Select((line, index) => line with { SequenceNumber = index + 1 })
            .ToList();
        return result with { Lines = lines, Text = string.Join('\n', lines.Select(line => line.Text)) };
    }

    private async Task<IReadOnlyList<ReceiptIngredientEntry>> ParseAsync(ReceiptOcrResult result)
        => await CreateParser().ParseAsync(result);

    [Fact]
    public async Task A_named_line_starts_classified_and_included_with_its_name_quantity_and_unit()
    {
        var entry = Assert.Single(await ParseAsync(Read(Milk)));

        Assert.Equal(ReceiptIngredientStatus.Classified, entry.Status);
        Assert.Equal("Whole Milk", entry.IngredientName);
        Assert.Equal("Whole Milk", entry.SuggestedIngredientName);
        Assert.True(entry.IncludeInInventory);
        Assert.Equal(1m, entry.Quantity);
        Assert.Equal(MeasurementUnit.Gallon, entry.Unit);
        Assert.Equal(IngredientMatchKind.AiReader, entry.MatchKind);
        Assert.Equal("GV WHL MLK 1GAL", entry.ReceiptDescription);
        Assert.Equal(1, entry.OcrLineSequenceNumber);
    }

    [Fact]
    public async Task The_entry_passes_the_INT_02_checks()
    {
        foreach (var entry in await ParseAsync(Read(Store, Milk, Bananas, Soap, Total)))
            Assert.Empty(ReceiptContractValidation.ValidateIngredient(entry));
    }

    [Fact]
    public async Task A_named_line_never_reaches_the_classifier()
    {
        await ParseAsync(Read(Milk, Bananas));

        Assert.Empty(_classifier.Asked);
    }

    [Fact]
    public async Task A_reading_of_non_food_makes_a_non_food_entry_with_no_names()
    {
        var entry = Assert.Single(await ParseAsync(Read(Soap)));

        Assert.Equal(ReceiptIngredientStatus.NonFood, entry.Status);
        Assert.Null(entry.IngredientName);
        Assert.Null(entry.SuggestedIngredientName);
        Assert.False(entry.IncludeInInventory);
        Assert.Equal(IngredientMatchKind.AiReader, entry.MatchKind);
        Assert.Empty(_classifier.Asked);
    }

    [Fact]
    public async Task Store_total_tax_and_discount_lines_make_no_entries()
    {
        var discount = new ReceiptLineReading(["MFR COUPON -1.00"], IsFood: false, Price: -1.00m);

        var entries = await ParseAsync(Read(Store, Milk, discount, Total));

        Assert.Equal("GV WHL MLK 1GAL", Assert.Single(entries).ReceiptDescription);
    }

    [Fact]
    public async Task An_item_the_reader_could_not_identify_goes_to_the_classifier()
    {
        var unknown = new ReceiptLineReading(["ZZQX PRDCT 4.99"], IsFood: true, Price: 4.99m);

        var entry = Assert.Single(await ParseAsync(Read(unknown)));

        Assert.Equal("Zzqx Prdct", Assert.Single(_classifier.Asked));
        Assert.Equal(ReceiptIngredientStatus.Unresolved, entry.Status);
        Assert.False(entry.IncludeInInventory);
    }

    [Fact]
    public async Task A_folded_quantity_line_makes_one_entry_on_the_first_lines_number()
    {
        var entry = Assert.Single(await ParseAsync(Read(Store, Bananas)));

        Assert.Equal("BANANAS", entry.ReceiptDescription);
        Assert.Equal(2, entry.OcrLineSequenceNumber);
        Assert.Equal(2.13m, entry.Quantity);
        Assert.Equal(MeasurementUnit.Pound, entry.Unit);
    }

    [Fact]
    public async Task A_folded_line_the_rules_would_call_an_item_stays_folded()
    {
        var eggs = new ReceiptLineReading(["LARGE EGGS", "3 FOR 5.00"], IsFood: true, "large eggs", Price: 5.00m);

        var entry = Assert.Single(await ParseAsync(Read(eggs)));

        Assert.Equal("LARGE EGGS", entry.ReceiptDescription);
    }

    [Fact]
    public async Task An_item_the_filter_would_drop_is_kept()
    {
        var peas = new ReceiptLineReading(["SNAP PEAS 3.00 F"], IsFood: true, "snap peas", Price: 3.00m);
        Assert.Empty(await ParseAsync(new ReceiptOcrResult(ReceiptId, ReceiptOcrStatus.Succeeded, "SNAP PEAS 3.00 F")));

        var entry = Assert.Single(await ParseAsync(Read(peas)));

        Assert.Equal("Snap Peas", entry.IngredientName);
    }

    [Fact]
    public async Task An_item_printed_like_a_quantity_line_is_kept_as_its_own_entry()
    {
        var bananas = new ReceiptLineReading(["2 @ 3.09 BANANAS 6.18"], IsFood: true, "bananas", Price: 6.18m);

        var entries = await ParseAsync(Read(Milk, bananas));

        Assert.Equal(["Whole Milk", "Bananas"], entries.Select(entry => entry.IngredientName));
        Assert.Equal("2 @ 3.09 BANANAS 6.18", entries[1].ReceiptDescription);
        Assert.Equal(2, entries[1].OcrLineSequenceNumber);
        Assert.NotEqual(entries[0].EntryId, entries[1].EntryId);
    }

    [Fact]
    public async Task An_item_with_no_letters_is_kept_so_the_user_can_name_it()
    {
        var code = new ReceiptLineReading(["1234567 4.99"], IsFood: true, Price: 4.99m);

        var entry = Assert.Single(await ParseAsync(Read(code)));

        Assert.Equal("1234567 4.99", entry.ReceiptDescription);
        Assert.Equal(ReceiptIngredientStatus.Unresolved, entry.Status);
    }

    [Fact]
    public async Task Two_identical_lines_are_two_purchases()
    {
        var entries = await ParseAsync(Read(Milk, Milk));

        Assert.Equal(2, entries.Count);
        Assert.Equal(2, entries.Select(entry => entry.EntryId).Distinct().Count());
    }

    [Fact]
    public async Task Parsing_the_same_reading_again_gives_the_same_entry_ids()
    {
        var first = await ParseAsync(Read(Store, Milk, Bananas));
        var second = await ParseAsync(Read(Store, Milk, Bananas));

        Assert.Equal(first.Select(entry => entry.EntryId), second.Select(entry => entry.EntryId));
    }

    [Fact]
    public async Task A_learned_name_beats_the_readers_name()
    {
        var aliases = new FakeAliasRepository();
        aliases.Aliases[ProductNameNormalizer.AliasKey("GV WHL MLK 1GAL")] = "Oat Milk";

        var entry = Assert.Single(await CreateParser(aliases).ParseAsync(Read(Milk)));

        Assert.Equal("Oat Milk", entry.IngredientName);
        Assert.Equal(IngredientMatchKind.Learned, entry.MatchKind);
        Assert.Equal(1m, entry.Quantity);
    }

    [Fact]
    public async Task A_name_takes_the_pantrys_spelling()
    {
        var pantry = new IngredientSuggestionServiceTests.FakeIngredientRepository { Names = ["Chicken Breasts"] };
        var chicken = new ReceiptLineReading(["BNLS CHKN BRST 8.00"], IsFood: true, "chicken breast", Price: 8.00m);

        var entry = Assert.Single(await CreateParser(pantry: pantry).ParseAsync(Read(chicken)));

        Assert.Equal("Chicken Breasts", entry.IngredientName);
    }

    [Fact]
    public async Task A_quantity_the_reader_did_not_report_is_read_from_the_text()
    {
        var eggs = new ReceiptLineReading(["GV LG EGGS 18CT 2.96"], IsFood: true, "large eggs", Price: 2.96m);

        var entry = Assert.Single(await ParseAsync(Read(eggs)));

        Assert.Equal(18m, entry.Quantity);
        Assert.Equal(MeasurementUnit.Count, entry.Unit);
    }

    [Fact]
    public async Task An_edited_line_goes_through_the_rules_and_the_others_keep_their_reading()
    {
        _classifier.Name = "Skim Milk";

        var entries = await ParseAsync(Reviewed(Read(Milk, Bananas), lines =>
        {
            lines[0] = lines[0] with { Text = "SKIM MILK 1GAL 3.27 N" };
            return lines;
        }));

        Assert.Equal("SKIM MILK 1GAL", entries[0].ReceiptDescription);
        Assert.Equal(IngredientMatchKind.Exact, entries[0].MatchKind);
        Assert.Equal("Skim Milk", entries[0].IngredientName);
        Assert.Equal(1m, entries[0].Quantity);
        Assert.Equal(IngredientMatchKind.AiReader, entries[1].MatchKind);
        Assert.Equal("Bananas", entries[1].IngredientName);
    }

    [Fact]
    public async Task Editing_the_folded_quantity_line_takes_the_quantity_from_the_new_text()
    {
        _classifier.Name = "Bananas";

        var entry = Assert.Single(await ParseAsync(Reviewed(Read(Bananas), lines =>
        {
            lines[1] = lines[1] with { Text = "3.00 lb @ 0.59 /lb 1.77 N" };
            return lines;
        })));

        Assert.Equal(IngredientMatchKind.Exact, entry.MatchKind);
        Assert.Equal(3.00m, entry.Quantity);
        Assert.Equal(MeasurementUnit.Pound, entry.Unit);
    }

    [Fact]
    public async Task Removing_the_folded_quantity_line_sends_the_item_through_the_rules()
    {
        _classifier.Name = "Bananas";

        var entry = Assert.Single(await ParseAsync(Reviewed(Read(Bananas), lines => lines.Take(1))));

        Assert.Equal(IngredientMatchKind.Exact, entry.MatchKind);
        Assert.Null(entry.Quantity);
    }

    [Fact]
    public async Task Removing_an_item_line_leaves_its_quantity_line_to_the_rules_and_makes_no_entry_of_it()
    {
        var entries = await ParseAsync(Reviewed(Read(Milk, Bananas), lines => lines.Where(line => line.Text != "BANANAS")));

        Assert.Equal("GV WHL MLK 1GAL", Assert.Single(entries).ReceiptDescription);
    }

    [Fact]
    public async Task Readings_survive_the_renumbering_after_an_earlier_line_is_removed()
    {
        var entries = await ParseAsync(Reviewed(Read(Store, Milk, Bananas), lines => lines.Skip(1)));

        Assert.Equal(["Whole Milk", "Bananas"], entries.Select(entry => entry.IngredientName));
        Assert.All(entries, entry => Assert.Equal(IngredientMatchKind.AiReader, entry.MatchKind));
        Assert.Equal([1, 2], entries.Select(entry => entry.OcrLineSequenceNumber!.Value));
    }

    [Fact]
    public async Task An_edited_store_name_is_still_recognised_as_the_header()
    {
        var entries = await ParseAsync(Reviewed(Read(Store, Milk), lines =>
        {
            lines[0] = lines[0] with { Text = "FRESH MART GROCERY" };
            return lines;
        }));

        Assert.Equal("GV WHL MLK 1GAL", Assert.Single(entries).ReceiptDescription);
    }

    [Fact]
    public async Task A_line_the_user_added_goes_through_the_rules_in_its_place()
    {
        _classifier.Name = "Bread";

        var entries = await ParseAsync(Reviewed(Read(Store, Milk, Total), lines =>
        {
            lines.Insert(2, new ReceiptOcrLine(0, "BREAD 2.50"));
            return lines;
        }));

        Assert.Equal(["Whole Milk", "Bread"], entries.Select(entry => entry.IngredientName));
        Assert.Equal(IngredientMatchKind.Exact, entries[1].MatchKind);
    }

    [Fact]
    public async Task A_result_with_no_readings_parses_as_it_always_did()
    {
        var text = ReceiptTextFixtures.Read(ReceiptTextFixtures.WalmartSupercenter);
        var lines = text.Split('\n').Select((line, index) => new ReceiptOcrLine(index + 1, line.TrimEnd('\r'))).ToList();

        var fromLines = await ParseAsync(new ReceiptOcrResult(ReceiptId, ReceiptOcrStatus.Succeeded, text, lines));
        var fromText = await ParseAsync(new ReceiptOcrResult(ReceiptId, ReceiptOcrStatus.Succeeded, text));

        Assert.NotEmpty(fromLines);
        Assert.Equal(fromText, fromLines);
    }

    [Fact]
    public async Task A_reading_with_no_printed_lines_is_ignored()
    {
        var empty = new ReceiptLineReading([], IsFood: true, "milk");
        _classifier.Name = "Bread";
        var result = new ReceiptOcrResult(ReceiptId, ReceiptOcrStatus.Succeeded, "BREAD 2.50", [new ReceiptOcrLine(1, "BREAD 2.50", Reading: empty)]);

        var entry = Assert.Single(await ParseAsync(result));

        Assert.Equal("Bread", entry.IngredientName);
    }

    [Theory]
    [InlineData("whole milk", "Whole Milk")]
    [InlineData("2% reduced fat milk", "2% Reduced Fat Milk")]
    [InlineData("low-sodium  chicken broth", "Low-sodium Chicken Broth")]
    public void Names_take_the_pantrys_title_case(string name, string expected)
        => Assert.Equal(expected, ProductNameNormalizer.ToTitleCase(name));

    /// <summary>Answers every request with one name, or none, and records what it was asked.</summary>
    private sealed class CountingClassifier : IIngredientClassifier
    {
        public string? Name { get; set; }

        public List<string> Asked { get; } = [];

        public Task<IReadOnlyList<IngredientClassification>> ClassifyAsync(
            IReadOnlyList<ProductClassificationRequest> products,
            CancellationToken cancellationToken = default)
        {
            Asked.AddRange(products.Select(product => product.ProductName));
            IReadOnlyList<IngredientClassification> results = products
                .Select(_ => Name is null
                    ? new IngredientClassification(IngredientMatchKind.None, 0m)
                    : new IngredientClassification(IngredientMatchKind.Exact, 0.95m, Name))
                .ToList();
            return Task.FromResult(results);
        }
    }
}
