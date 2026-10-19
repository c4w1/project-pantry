using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class IngredientConfidenceScorerTests
{
    [Theory]
    [InlineData(IngredientMatchKind.Exact, 0.95)]
    [InlineData(IngredientMatchKind.Phrase, 0.85)]
    [InlineData(IngredientMatchKind.Ambiguous, 0.60)]
    [InlineData(IngredientMatchKind.None, 0)]
    public void Score_starts_from_the_match_kind(IngredientMatchKind kind, double expected)
    {
        Assert.Equal((decimal)expected, IngredientConfidenceScorer.Score(kind));
    }

    [Theory]
    [InlineData(1, 0.75)]
    [InlineData(2, 0.65)]
    [InlineData(3, 0.55)]
    [InlineData(5, 0.55)]
    [InlineData(0, 0.75)]
    public void Score_lowers_fuzzy_matches_by_edit_distance(int edits, double expected)
    {
        Assert.Equal((decimal)expected, IngredientConfidenceScorer.Score(IngredientMatchKind.Fuzzy, editDistance: edits));
    }

    [Theory]
    [InlineData(1, 0.80)]
    [InlineData(2, 0.75)]
    [InlineData(4, 0.65)]
    [InlineData(9, 0.65)]   // penalty is capped
    public void Score_subtracts_for_unexplained_words(int unknownWords, double expected)
    {
        Assert.Equal((decimal)expected, IngredientConfidenceScorer.Score(IngredientMatchKind.Phrase, unknownWords: unknownWords));
    }

    [Fact]
    public void Score_subtracts_for_very_short_names()
    {
        Assert.Equal(0.75m, IngredientConfidenceScorer.Score(IngredientMatchKind.Exact, nameLetters: 2));
        Assert.Equal(0.95m, IngredientConfidenceScorer.Score(IngredientMatchKind.Exact, nameLetters: 3));
    }

    [Theory]
    [InlineData(0.99, 0.95)]   // at or above 0.90 OCR confidence, no change
    [InlineData(0.90, 0.95)]
    [InlineData(0.60, 0.63)]   // 0.95 * 0.60 / 0.90
    [InlineData(0.00, 0.00)]
    public void Score_scales_by_ocr_line_confidence_when_supplied(double ocr, double expected)
    {
        Assert.Equal((decimal)expected, IngredientConfidenceScorer.Score(IngredientMatchKind.Exact, ocrLineConfidence: (decimal)ocr));
    }

    [Fact]
    public void Score_ignores_out_of_range_ocr_confidence_rather_than_exceeding_one()
    {
        Assert.Equal(0.95m, IngredientConfidenceScorer.Score(IngredientMatchKind.Exact, ocrLineConfidence: 7m));
        Assert.Equal(0m, IngredientConfidenceScorer.Score(IngredientMatchKind.Exact, ocrLineConfidence: -1m));
    }

    [Fact]
    public void Score_combines_every_penalty_and_stays_in_range()
    {
        Assert.Equal(0.15m, IngredientConfidenceScorer.Score(IngredientMatchKind.Fuzzy, unknownWords: 10, editDistance: 9, nameLetters: 1));
        Assert.InRange(IngredientConfidenceScorer.Score(IngredientMatchKind.Ambiguous, 10, 0, 1, 0.1m), 0m, 1m);
    }

    [Fact]
    public void Score_is_rounded_to_two_places()
    {
        var score = IngredientConfidenceScorer.Score(IngredientMatchKind.Phrase, ocrLineConfidence: 0.77m);

        Assert.Equal(0.73m, score);   // 0.85 * 0.77 / 0.90 = 0.7272...
    }
}
