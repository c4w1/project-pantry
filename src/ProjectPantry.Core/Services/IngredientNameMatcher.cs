using ProjectPantry.Core.Helpers;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Finds the existing pantry ingredient a name means, so "chicken breasts" reuses the existing
/// "Chicken Breast" instead of creating a near-duplicate. In order:
/// 1. the same name ignoring case and outer whitespace;
/// 2. the same words after <see cref="IngredientAliasDictionary.Tokenize"/> (case, plurals, punctuation),
///    or the same letters when only the spacing differs ("Chickenbreast");
/// 3. the same number of words where the differing words are misspelled: one edit in a word of
///    6+ letters, two in a word of 8+. Shorter words must match exactly, because one letter turns
///    one short ingredient into another ("Beef" / "Beet"). A tie between two ingredients is no match.
/// Step 3 still joins some different ingredients ("Mustard" / "Custard"), so <see cref="Match"/> is only for
/// names a person is about to check. Anything nobody reviews afterwards uses <see cref="MatchSameName"/>.
/// Pure, no I/O.
/// </summary>
public static class IngredientNameMatcher
{
    private const int MinFuzzyWordLength = 6;
    private const int TwoEditWordLength = 8;

    /// <summary>Steps 1 and 2: the same ingredient spelled differently, as stored; null when none matches.</summary>
    public static string? MatchSameName(string name, IReadOnlyCollection<string> knownNames)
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

        return candidates.FirstOrDefault(candidate =>
        {
            var candidateWords = IngredientAliasDictionary.Tokenize(candidate);
            return candidateWords.SequenceEqual(words) || string.Concat(candidateWords) == string.Concat(words);
        });
    }

    /// <summary>All three steps: the matching name from <paramref name="knownNames"/>, spelled as stored; null when none matches.</summary>
    public static string? Match(string name, IReadOnlyCollection<string> knownNames)
    {
        var sameName = MatchSameName(name, knownNames);
        if (sameName is not null)
            return sameName;

        var words = IngredientAliasDictionary.Tokenize(name);
        if (words.Count == 0)
            return null;

        var known = knownNames
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
            .Select(candidate => (Name: candidate, Words: IngredientAliasDictionary.Tokenize(candidate)))
            .ToList();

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
