using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-06. Deterministic, offline classifier over the ING-07 alias dictionary:
/// 1. A non-food phrase at least as long as any food phrase marks the product non-food.
/// 2. Otherwise the longest food phrase wins: Exact when it is the whole name, Phrase when it sits
///    inside it. Equally long phrases naming different ingredients, or an ambiguous term, make the
///    match Ambiguous; the right-most candidate (usually the head noun) is the best guess.
/// 3. With no phrase, a misread single word within one edit (two for words of 7+ letters) of a
///    dictionary word is a Fuzzy match. Words under five letters are scored as one edit further
///    away, so a short misread word ("MLLK") falls below the confirmation threshold.
/// Confidence comes from <see cref="IngredientConfidenceScorer"/>; words that are neither matched nor
/// known descriptors count as unexplained.
/// </summary>
public sealed class RuleBasedIngredientClassifier : IIngredientClassifier
{
    private const int ShortWordLength = 5;
    private const int LongWordLength = 7;

    private readonly IngredientAliasDictionary _aliases;
    private readonly IReadOnlyList<(string Word, string Ingredient)> _singleWordFoods;

    public RuleBasedIngredientClassifier(IngredientAliasDictionary? aliases = null)
    {
        _aliases = aliases ?? new IngredientAliasDictionary();
        _singleWordFoods = _aliases.FoodPhrases
            .Where(pair => !pair.Key.Contains(' '))
            .Select(pair => (pair.Key, pair.Value))
            .ToList();
    }

    public Task<IReadOnlyList<IngredientClassification>> ClassifyAsync(
        IReadOnlyList<ProductClassificationRequest> products,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(products);

        var results = new List<IngredientClassification>(products.Count);
        foreach (var product in products)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(Classify(product));
        }
        return Task.FromResult<IReadOnlyList<IngredientClassification>>(results);
    }

    public IngredientClassification Classify(ProductClassificationRequest product)
    {
        ArgumentNullException.ThrowIfNull(product);

        var tokens = IngredientAliasDictionary.Tokenize(product.ProductName);
        if (tokens.Count == 0)
            return new IngredientClassification(IngredientMatchKind.None, 0m);

        var letters = product.ProductName.Count(char.IsLetter);
        var matches = _aliases.FindMatches(tokens);

        var food = matches.Where(match => !match.IsNonFood).ToList();
        var nonFood = matches.Where(match => match.IsNonFood).ToList();
        var longestFood = food.Count == 0 ? 0 : food.Max(match => match.Length);
        var longestNonFood = nonFood.Count == 0 ? 0 : nonFood.Max(match => match.Length);

        if (longestNonFood > 0 && longestNonFood >= longestFood)
        {
            var best = nonFood.Where(match => match.Length == longestNonFood).ToList();
            var kind = longestNonFood == tokens.Count ? IngredientMatchKind.Exact : IngredientMatchKind.Phrase;
            return new IngredientClassification(kind,
                Score(kind, tokens, best, product, letters), IsNonFood: true);
        }

        if (longestFood > 0)
            return ClassifyPhrase(tokens, food.Where(match => match.Length == longestFood).ToList(), product, letters);

        return ClassifyFuzzy(tokens, product, letters);
    }

    private IngredientClassification ClassifyPhrase(
        IReadOnlyList<string> tokens, IReadOnlyList<IngredientAliasMatch> best,
        ProductClassificationRequest product, int letters)
    {
        var candidates = best
            .OrderByDescending(match => match.Start)   // right-most first: receipts put the noun last
            .SelectMany(match => match.Ingredients)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (candidates.Count == 1 && !best.Any(match => match.IsAmbiguous))
        {
            var kind = best[0].Length == tokens.Count ? IngredientMatchKind.Exact : IngredientMatchKind.Phrase;
            return new IngredientClassification(kind, Score(kind, tokens, best, product, letters), candidates[0]);
        }

        return new IngredientClassification(IngredientMatchKind.Ambiguous,
            Score(IngredientMatchKind.Ambiguous, tokens, best, product, letters), candidates[0], Candidates: candidates);
    }

    private IngredientClassification ClassifyFuzzy(IReadOnlyList<string> tokens, ProductClassificationRequest product, int letters)
    {
        var bestDistance = int.MaxValue;
        var bestPosition = -1;
        var bestIngredients = new List<string>();

        for (var position = 0; position < tokens.Count; position++)
        {
            var token = tokens[position];
            if (token.Length < 4 || _aliases.IsDescriptor(token))
                continue;

            var allowed = token.Length >= LongWordLength ? 2 : 1;
            foreach (var (word, ingredient) in _singleWordFoods)
            {
                if (Math.Abs(word.Length - token.Length) > allowed)
                    continue;

                var distance = EditDistance(token, word);
                if (distance > allowed || distance > bestDistance)
                    continue;

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestPosition = position;
                    bestIngredients.Clear();
                }
                if (!bestIngredients.Contains(ingredient, StringComparer.OrdinalIgnoreCase))
                    bestIngredients.Add(ingredient);
            }
        }

        if (bestPosition < 0)
            return new IngredientClassification(IngredientMatchKind.None, 0m);

        var unknownWords = CountUnexplained(tokens, new HashSet<int> { bestPosition });
        if (bestIngredients.Count > 1)
            return new IngredientClassification(IngredientMatchKind.Ambiguous,
                IngredientConfidenceScorer.Score(IngredientMatchKind.Ambiguous, unknownWords, 0, letters, product.OcrLineConfidence),
                bestIngredients[0], Candidates: bestIngredients);

        // A one-letter slip turns one short word into another ("beet" / "beef"), so short words count one edit more.
        var edits = tokens[bestPosition].Length < ShortWordLength ? bestDistance + 1 : bestDistance;
        return new IngredientClassification(IngredientMatchKind.Fuzzy,
            IngredientConfidenceScorer.Score(IngredientMatchKind.Fuzzy, unknownWords, edits, letters, product.OcrLineConfidence),
            bestIngredients[0]);
    }

    private decimal Score(IngredientMatchKind kind, IReadOnlyList<string> tokens, IReadOnlyList<IngredientAliasMatch> matched,
        ProductClassificationRequest product, int letters)
    {
        var covered = matched.SelectMany(match => Enumerable.Range(match.Start, match.Length)).ToHashSet();
        return IngredientConfidenceScorer.Score(kind, CountUnexplained(tokens, covered), 0, letters, product.OcrLineConfidence);
    }

    private int CountUnexplained(IReadOnlyList<string> tokens, IReadOnlySet<int> covered)
        => tokens.Where((token, index) => !covered.Contains(index) && !_aliases.IsDescriptor(token)).Count();

    private static int EditDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(substitution, Math.Min(previous[j] + 1, current[j - 1] + 1));
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
