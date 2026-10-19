using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class RuleBasedIngredientClassifierTests
{
    private readonly RuleBasedIngredientClassifier _classifier = new();

    [Theory]
    [InlineData("Bananas", "Bananas")]
    [InlineData("Ground Beef", "Ground Beef")]
    [InlineData("Roma Tomatoes", "Roma Tomatoes")]
    [InlineData("Greek Yogurt", "Greek Yogurt")]
    [InlineData("Cilantro", "Cilantro")]
    public void Classify_matches_a_whole_alias_exactly(string product, string ingredient)
    {
        var result = Classify(product);

        Assert.Equal(IngredientMatchKind.Exact, result.MatchKind);
        Assert.Equal(ingredient, result.IngredientName);
        Assert.Equal(0.95m, result.Confidence);
        Assert.False(result.IsNonFood);
    }

    [Theory]
    [InlineData("Shredded Cheddar", "Cheddar Cheese")]
    [InlineData("Boneless Chicken Breast", "Chicken Breast")]
    [InlineData("Boneless Skinless Chicken Thighs", "Chicken Thighs")]
    [InlineData("Organic Pineapple Chunks", "Pineapple")]
    [InlineData("Whole Milk", "Milk")]
    [InlineData("Reduced Fat Milk", "Milk")]
    [InlineData("Extra Virgin Olive Oil", "Olive Oil")]
    [InlineData("Parmesan Cheese Grated", "Parmesan Cheese")]
    [InlineData("Shredded Mozzarella", "Mozzarella Cheese")]
    [InlineData("Avocado Hass", "Avocados")]
    [InlineData("Broccoli Crowns", "Broccoli")]
    [InlineData("Large Eggs", "Eggs")]
    public void Classify_maps_store_products_to_generalized_ingredients(string product, string ingredient)
    {
        var result = Classify(product);

        Assert.Equal(IngredientMatchKind.Phrase, result.MatchKind);
        Assert.Equal(ingredient, result.IngredientName);
        Assert.Equal(0.85m, result.Confidence);   // the extra words are known descriptors
    }

    [Fact]
    public void Classify_prefers_the_longest_phrase()
    {
        Assert.Equal("Peanut Butter", Classify("Creamy Peanut Butter").IngredientName);
        Assert.Equal("Pepper Jack Cheese", Classify("Pepper Jack").IngredientName);
        Assert.Equal("Chicken Broth", Classify("Chicken Broth").IngredientName);
    }

    [Fact]
    public void Classify_lowers_confidence_for_unexplained_words()
    {
        var result = Classify("Artisan Sourdough Bread");

        Assert.Equal("Sourdough Bread", result.IngredientName);
        Assert.Equal(0.80m, result.Confidence);
    }

    [Theory]
    [InlineData("Dawn Dish Soap", IngredientMatchKind.Phrase, 0.80)]
    [InlineData("Toothpaste", IngredientMatchKind.Exact, 0.95)]
    [InlineData("Trash Bags", IngredientMatchKind.Exact, 0.95)]
    [InlineData("Shaving Cream", IngredientMatchKind.Exact, 0.95)]   // non-food beats the ambiguous "cream"
    public void Classify_marks_non_food_products(string product, IngredientMatchKind kind, double confidence)
    {
        var result = Classify(product);

        Assert.True(result.IsNonFood);
        Assert.Null(result.IngredientName);
        Assert.Equal(kind, result.MatchKind);
        Assert.Equal((decimal)confidence, result.Confidence);
    }

    [Fact]
    public void Classify_reports_an_ambiguous_term_with_its_candidates()
    {
        var result = Classify("Pepper");

        Assert.Equal(IngredientMatchKind.Ambiguous, result.MatchKind);
        Assert.Equal("Bell Peppers", result.IngredientName);
        Assert.Equal(["Bell Peppers", "Black Pepper"], result.Candidates);
        Assert.Equal(0.60m, result.Confidence);
    }

    [Fact]
    public void Classify_reports_equally_good_matches_as_ambiguous_and_guesses_the_last_noun()
    {
        var result = Classify("Strawberry Yogurt");

        Assert.Equal(IngredientMatchKind.Ambiguous, result.MatchKind);
        Assert.Equal("Yogurt", result.IngredientName);
        Assert.Equal(["Yogurt", "Strawberries"], result.Candidates);
    }

    [Theory]
    [InlineData("Brocoli", "Broccoli", 0.75)]   // one edit in a long word
    [InlineData("Cilantor", "Cilantro", 0.65)]  // two edits in a long word
    [InlineData("Mllk", "Milk", 0.65)]          // one edit in a short word counts as two
    public void Classify_recovers_misread_words_with_lower_confidence(string product, string ingredient, double confidence)
    {
        var result = Classify(product);

        Assert.Equal(IngredientMatchKind.Fuzzy, result.MatchKind);
        Assert.Equal(ingredient, result.IngredientName);
        Assert.Equal((decimal)confidence, result.Confidence);
    }

    [Fact]
    public void Classify_keeps_a_short_near_miss_below_the_confirmation_threshold()
    {
        var result = Classify("Beet");   // not in the dictionary; one letter from "beef"

        Assert.Equal("Beef", result.IngredientName);
        Assert.True(result.Confidence < 0.70m);
    }

    [Theory]
    [InlineData("Zzqx Prdct")]
    [InlineData("")]
    [InlineData("Organic")]
    public void Classify_reports_no_match(string product)
    {
        var result = Classify(product);

        Assert.Equal(IngredientMatchKind.None, result.MatchKind);
        Assert.Null(result.IngredientName);
        Assert.Equal(0m, result.Confidence);
        Assert.False(result.IsNonFood);
    }

    [Fact]
    public void Classify_scales_confidence_by_ocr_line_confidence()
    {
        var result = _classifier.Classify(new ProductClassificationRequest("BANANAS", "Bananas", 0.60m));

        Assert.Equal(0.63m, result.Confidence);
    }

    [Fact]
    public void Classify_uses_an_injected_dictionary()
    {
        var classifier = new RuleBasedIngredientClassifier(
            new IngredientAliasDictionary(new Dictionary<string, string> { ["moz pearls"] = "Fresh Mozzarella" }));

        Assert.Equal("Fresh Mozzarella", classifier.Classify(new ProductClassificationRequest("MOZ PEARLS", "Moz Pearls")).IngredientName);
    }

    [Fact]
    public async Task ClassifyAsync_returns_one_result_per_product_in_order()
    {
        var results = await _classifier.ClassifyAsync(
        [
            new("KRFT SHRD CHDR", "Shredded Cheddar"),
            new("DAWN DISH SOAP", "Dish Soap"),
            new("ZZQX", "Zzqx"),
            new("BANANAS", "Bananas"),
        ]);

        Assert.Equal(4, results.Count);
        Assert.Equal("Cheddar Cheese", results[0].IngredientName);
        Assert.True(results[1].IsNonFood);
        Assert.Equal(IngredientMatchKind.None, results[2].MatchKind);
        Assert.Equal("Bananas", results[3].IngredientName);
    }

    [Fact]
    public async Task ClassifyAsync_honors_cancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _classifier.ClassifyAsync([new("MILK", "Milk")], cancelled.Token));
    }

    private IngredientClassification Classify(string productName)
        => _classifier.Classify(new ProductClassificationRequest(productName.ToUpperInvariant(), productName));
}
