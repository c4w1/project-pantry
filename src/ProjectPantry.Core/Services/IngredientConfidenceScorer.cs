using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-09. Scores how reliable an ingredient classification is, from 0 to 1.
///
/// | Match | Base |
/// |---|---|
/// | Exact (whole name is an alias) | 0.95 |
/// | Phrase (alias inside the name) | 0.85 |
/// | Fuzzy (misread word) | 0.75 for 1 edit, 0.10 less per extra edit, never below 0.55 |
/// | Ambiguous (several ingredients) | 0.60 |
/// | None | 0 |
///
/// Then 0.05 is subtracted per unexplained word (at most 0.20), 0.20 for a name with fewer than three
/// letters, and the result is multiplied by min(1, OCR line confidence / 0.90) when OCR supplied one.
/// The result is clamped to 0..1 and rounded to two places.
/// </summary>
public static class IngredientConfidenceScorer
{
    public const decimal Exact = 0.95m;
    public const decimal Phrase = 0.85m;
    public const decimal FuzzyBest = 0.75m;
    public const decimal FuzzyStep = 0.10m;
    public const decimal FuzzyFloor = 0.55m;
    public const decimal Ambiguous = 0.60m;
    public const decimal UnknownWordPenalty = 0.05m;
    public const decimal MaxUnknownWordPenalty = 0.20m;
    public const decimal ShortNamePenalty = 0.20m;
    public const int ShortNameLetters = 3;
    public const decimal TrustedOcrConfidence = 0.90m;

    public static decimal Score(
        IngredientMatchKind kind,
        int unknownWords = 0,
        int editDistance = 0,
        int nameLetters = int.MaxValue,
        decimal? ocrLineConfidence = null)
    {
        var score = kind switch
        {
            IngredientMatchKind.Exact => Exact,
            IngredientMatchKind.Phrase => Phrase,
            IngredientMatchKind.Fuzzy => Math.Max(FuzzyFloor, FuzzyBest - FuzzyStep * (Math.Max(1, editDistance) - 1)),
            IngredientMatchKind.Ambiguous => Ambiguous,
            _ => 0m
        };

        if (score == 0m)
            return 0m;

        score -= Math.Min(MaxUnknownWordPenalty, UnknownWordPenalty * Math.Max(0, unknownWords));

        if (nameLetters < ShortNameLetters)
            score -= ShortNamePenalty;

        // Don't synthesize OCR confidence: only scale when the engine reported one.
        if (ocrLineConfidence is { } ocr)
            score *= Math.Min(1m, Math.Clamp(ocr, 0m, 1m) / TrustedOcrConfidence);

        return Math.Round(Math.Clamp(score, 0m, 1m), 2, MidpointRounding.AwayFromZero);
    }
}
