using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class IngredientClassificationPolicyTests
{
    [Fact]
    public void CreateEntry_records_how_the_line_was_matched()
    {
        var line = new ReceiptLineItem(1, "GV WHL MLK", "GV WHL MLK");

        var learned = IngredientClassificationPolicy.CreateEntry(Guid.NewGuid(), line, "Whole Milk",
            new IngredientClassification(IngredientMatchKind.Learned, 1m, "Whole Milk"), null);
        var phrase = IngredientClassificationPolicy.CreateEntry(Guid.NewGuid(), line, "Whole Milk",
            new IngredientClassification(IngredientMatchKind.Phrase, 0.85m, "Milk"), null);

        Assert.Equal(IngredientMatchKind.Learned, learned.MatchKind);
        Assert.Equal(ReceiptIngredientStatus.Classified, learned.Status);
        Assert.True(learned.IncludeInInventory);
        Assert.Equal(IngredientMatchKind.Phrase, phrase.MatchKind);
    }

    private static readonly ReceiptLineItem Line =
        new(4, "KRFT SHRD CHDR 002100061183 F 2.98 N", "KRFT SHRD CHDR", 2.98m, "002100061183");

    [Fact]
    public void Confident_match_is_classified_and_selected_for_inventory()
    {
        var entry = Create(new IngredientClassification(IngredientMatchKind.Phrase, 0.85m, "Cheddar Cheese"),
            new ParsedQuantity(8, MeasurementUnit.Ounce));

        Assert.Equal(ReceiptIngredientStatus.Classified, entry.Status);
        Assert.Equal("Cheddar Cheese", entry.IngredientName);
        Assert.Equal("Cheddar Cheese", entry.SuggestedIngredientName);
        Assert.True(entry.IncludeInInventory);
        Assert.Equal(0.85m, entry.ClassificationConfidence);
        Assert.Equal(8m, entry.Quantity);
        Assert.Equal(MeasurementUnit.Ounce, entry.Unit);
        Assert.Equal("KRFT SHRD CHDR", entry.ReceiptDescription);
        Assert.Equal("002100061183", entry.ProductIdentifier);
        Assert.Equal(4, entry.OcrLineSequenceNumber);
        Assert.False(IngredientClassificationPolicy.RequiresConfirmation(entry.Status));
    }

    [Theory]
    [InlineData(0.70, ReceiptIngredientStatus.Classified)]
    [InlineData(0.69, ReceiptIngredientStatus.Uncertain)]
    [InlineData(0.30, ReceiptIngredientStatus.Uncertain)]
    public void Confidence_below_the_threshold_requires_confirmation(double confidence, ReceiptIngredientStatus expected)
    {
        var entry = Create(new IngredientClassification(IngredientMatchKind.Fuzzy, (decimal)confidence, "Milk"));

        Assert.Equal(expected, entry.Status);
    }

    [Fact]
    public void Low_confidence_match_is_uncertain_with_the_guess_as_a_suggestion_only()
    {
        var entry = Create(new IngredientClassification(IngredientMatchKind.Fuzzy, 0.65m, "Milk"));

        Assert.Equal(ReceiptIngredientStatus.Uncertain, entry.Status);
        Assert.Null(entry.IngredientName);
        Assert.Equal("Milk", entry.SuggestedIngredientName);
        Assert.False(entry.IncludeInInventory);
        Assert.True(IngredientClassificationPolicy.RequiresConfirmation(entry.Status));
    }

    [Fact]
    public void Ambiguous_match_is_uncertain_even_when_confident()
    {
        var entry = Create(new IngredientClassification(IngredientMatchKind.Ambiguous, 0.95m, "Bell Peppers",
            Candidates: ["Bell Peppers", "Black Pepper"]));

        Assert.Equal(ReceiptIngredientStatus.Uncertain, entry.Status);
        Assert.Equal("Bell Peppers", entry.SuggestedIngredientName);
        Assert.False(entry.IncludeInInventory);
    }

    [Fact]
    public void No_match_is_unresolved_with_the_cleaned_name_as_a_starting_point()
    {
        var entry = Create(new IngredientClassification(IngredientMatchKind.None, 0m), productName: "Zzqx Prdct");

        Assert.Equal(ReceiptIngredientStatus.Unresolved, entry.Status);
        Assert.Null(entry.IngredientName);
        Assert.Equal("Zzqx Prdct", entry.SuggestedIngredientName);
        Assert.False(entry.IncludeInInventory);
        Assert.True(IngredientClassificationPolicy.RequiresConfirmation(entry.Status));
    }

    [Fact]
    public void No_match_without_a_usable_name_has_no_suggestion()
    {
        var entry = Create(new IngredientClassification(IngredientMatchKind.None, 0m), productName: "  ");

        Assert.Equal(ReceiptIngredientStatus.Unresolved, entry.Status);
        Assert.Null(entry.SuggestedIngredientName);
    }

    [Fact]
    public void Non_food_product_is_kept_for_history_but_never_selected()
    {
        var entry = Create(new IngredientClassification(IngredientMatchKind.Phrase, 0.80m, IsNonFood: true),
            new ParsedQuantity(12, MeasurementUnit.Count));

        Assert.Equal(ReceiptIngredientStatus.NonFood, entry.Status);
        Assert.Null(entry.IngredientName);
        Assert.False(entry.IncludeInInventory);
        Assert.Equal(12m, entry.Quantity);
        Assert.False(IngredientClassificationPolicy.RequiresConfirmation(entry.Status));
    }

    [Fact]
    public void Names_are_trimmed_to_the_ingredient_table_limit()
    {
        var entry = Create(new IngredientClassification(IngredientMatchKind.Exact, 0.95m, new string('A', 150)));

        Assert.Equal(IngredientClassificationPolicy.MaxIngredientNameLength, entry.IngredientName!.Length);
    }

    public static TheoryData<IngredientClassification> EveryOutcome => new()
    {
        new IngredientClassification(IngredientMatchKind.Exact, 0.95m, "Bananas"),
        new IngredientClassification(IngredientMatchKind.Fuzzy, 0.55m, "Milk"),
        new IngredientClassification(IngredientMatchKind.Ambiguous, 0.60m, "Bell Peppers", Candidates: ["Bell Peppers", "Black Pepper"]),
        new IngredientClassification(IngredientMatchKind.None, 0m),
        new IngredientClassification(IngredientMatchKind.Exact, 0.95m, IsNonFood: true),
    };

    [Theory]
    [MemberData(nameof(EveryOutcome))]
    public void Every_entry_satisfies_the_INT02_contract(IngredientClassification classification)
    {
        Assert.Empty(ReceiptContractValidation.ValidateIngredient(Create(classification)));
        Assert.Empty(ReceiptContractValidation.ValidateIngredient(Create(classification, new ParsedQuantity(1.5m, MeasurementUnit.Pound))));
    }

    private static ReceiptIngredientEntry Create(
        IngredientClassification classification, ParsedQuantity? quantity = null, string productName = "Shredded Cheddar")
        => IngredientClassificationPolicy.CreateEntry(Guid.NewGuid(), Line, productName, classification, quantity);
}
