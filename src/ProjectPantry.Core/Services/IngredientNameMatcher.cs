using ProjectPantry.Core.Helpers;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Ingestion stage 4b. Finds the existing pantry ingredient a returned name means, so a classifier's
/// "tomatoes" reuses the existing "Tomato" instead of creating a near-duplicate. In order:
/// 1. the same name ignoring case and outer whitespace;
/// 2. the same words after <see cref="IngredientAliasDictionary.Tokenize"/> (case, plurals, punctuation),
///    or the same letters when only the spacing differs ("Chickenbreast");
/// 3. the same number of words where the differing words are misspelled: one edit in a word of
///    6+ letters, two in a word of 8+. Shorter words must match exactly, because one letter turns
///    one short ingredient into another ("Beef" / "Beet"). A tie between two ingredients is no match.
/// Pure, no I/O.
/// </summary>
public static class IngredientNameMatcher
{
    private const int MinFuzzyWordLength = 6;
    private const int TwoEditWordLength = 8;

    /// <summary>The matching name from <paramref name="knownNames"/>, spelled as stored; null when none matches.</summary>
    public static string? Match(string name, IReadOnlyCollection<string> knownNames)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(knownNames);

        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            return null;

        var candidates = knownNames.Where(known => !string.IsNullOrWhiteSpace(known)).ToList();

        var exact = candidates.FirstOrDefault(known => string.Equals(known.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact;

        var words = IngredientAliasDictionary.Tokenize(trimmed);
        if (words.Count == 0)
            return null;

        var known = candidates.Select(candidate => (Name: candidate, Words: IngredientAliasDictionary.Tokenize(candidate))).ToList();

        var folded = known.FirstOrDefault(candidate => candidate.Words.SequenceEqual(words)
                                                       || string.Concat(candidate.Words) == string.Concat(words));
        if (folded.Name is not null)
            return folded.Name;

        string? best = null;
        var bestDistance = int.MaxValue;
        var tied = false;
        foreach (var candidate in known)
        {
            if (Distance(words, candidate.Words) is not { } distance || distance > bestDistance)
                continue;

            if (distance < bestDistance)
            {
                best = candidate.Name;
                bestDistance = distance;
                tied = false;
            }
            else if (!IsSameIngredient(best, candidate.Name))
            {
                tied = true;
            }
        }

        return tied ? null : best;
    }

    /// <summary>Total edits when every differing word is a plausible misspelling; otherwise null.</summary>
    private static int? Distance(IReadOnlyList<string> words, IReadOnlyList<string> knownWords)
    {
        if (words.Count != knownWords.Count)
            return null;

        var total = 0;
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i] == knownWords[i])
                continue;

            var shorter = Math.Min(words[i].Length, knownWords[i].Length);
            if (shorter < MinFuzzyWordLength)
                return null;

            var allowed = shorter >= TwoEditWordLength ? 2 : 1;
            var distance = EditDistance.Between(words[i], knownWords[i]);
            if (distance > allowed)
                return null;
            total += distance;
        }
        return total;
    }

    private static bool IsSameIngredient(string? first, string second)
        => first is not null && IngredientAliasDictionary.Tokenize(first).SequenceEqual(IngredientAliasDictionary.Tokenize(second));
}
