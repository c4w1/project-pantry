using System.Text;

namespace ProjectPantry.Core.Helpers;

/// <summary>
/// Name matching for the pantry check. <see cref="ExactKey"/> is the only thing that counts as a match.
/// <see cref="FuzzyRank"/> and <see cref="FindCandidates"/> only produce suggestions that the user must
/// confirm, because foods can look alike and be completely different (Mustard and Custard, Butter and
/// Peanut Butter).
/// </summary>
public static class PantryNameMatcher
{
    /// <summary>Trimmed, whitespace-collapsed, upper-cased key. Empty for a blank name.</summary>
    public static string ExactKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(name.Length);
        var pendingSpace = false;
        foreach (var ch in name.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = true;
                continue;
            }

            if (pendingSpace && sb.Length > 0)
            {
                sb.Append(' ');
            }

            pendingSpace = false;
            sb.Append(char.ToUpperInvariant(ch));
        }

        return sb.ToString();
    }

    public static bool IsExactMatch(string? a, string? b)
    {
        var keyA = ExactKey(a);
        return keyA.Length > 0 && keyA == ExactKey(b);
    }

    /// <summary>
    /// How similar two different names look, lower is closer, or null when they don't look alike.
    /// 0 = same words apart from plurals, punctuation or spacing ("Egg" and "Eggs").
    /// 1 or 2 = a one or two letter misspelling or difference ("Mustard" and "Custard").
    /// 3 = one name's words are all contained in the other's ("Butter" and "Peanut Butter").
    /// </summary>
    public static int? FuzzyRank(string recipeName, string pantryName)
    {
        var tokensA = Tokens(recipeName);
        var tokensB = Tokens(pantryName);
        if (tokensA.Count == 0 || tokensB.Count == 0)
        {
            return null;
        }

        var joinedA = string.Concat(tokensA);
        var joinedB = string.Concat(tokensB);
        if (joinedA == joinedB)
        {
            return 0;
        }

        var shorter = Math.Min(joinedA.Length, joinedB.Length);
        var allowed = shorter >= 10 ? 2 : shorter >= 5 ? 1 : 0;
        if (allowed > 0)
        {
            var distance = Distance(joinedA, joinedB);
            if (distance <= allowed)
            {
                return distance;
            }
        }

        var setA = new HashSet<string>(tokensA);
        var setB = new HashSet<string>(tokensB);
        if (setA.IsSubsetOf(setB) || setB.IsSubsetOf(setA))
        {
            return 3;
        }

        return null;
    }

    /// <summary>
    /// Pantry names that look like <paramref name="recipeName"/>, closest first, at most <paramref name="max"/>.
    /// Names for which <paramref name="exclude"/> returns true (already rejected by the user) are skipped.
    /// </summary>
    public static IReadOnlyList<string> FindCandidates(
        string recipeName,
        IEnumerable<string> pantryNames,
        Func<string, bool>? exclude = null,
        int max = 3)
    {
        var seen = new HashSet<string>();
        var ranked = new List<(int Rank, string Name)>();
        foreach (var name in pantryNames)
        {
            var key = ExactKey(name);
            if (key.Length == 0 || !seen.Add(key) || (exclude?.Invoke(name) ?? false))
            {
                continue;
            }

            if (FuzzyRank(recipeName, name) is { } rank)
            {
                ranked.Add((rank, name));
            }
        }

        return ranked
            .OrderBy(r => r.Rank)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(r => r.Name)
            .ToList();
    }

    private static List<string> Tokens(string name)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                tokens.Add(Singular(sb.ToString()));
                sb.Clear();
            }
        }

        if (sb.Length > 0)
        {
            tokens.Add(Singular(sb.ToString()));
        }

        return tokens;
    }

    // Applied to both sides, so it only has to be consistent, not linguistically perfect.
    private static string Singular(string word)
    {
        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal))
        {
            return word[..^3] + "y";
        }

        if (word.Length > 4 && (word.EndsWith("oes", StringComparison.Ordinal)
                                || word.EndsWith("ches", StringComparison.Ordinal)
                                || word.EndsWith("shes", StringComparison.Ordinal)
                                || word.EndsWith("xes", StringComparison.Ordinal)
                                || word.EndsWith("ses", StringComparison.Ordinal)))
        {
            return word[..^2];
        }

        if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal))
        {
            return word[..^1];
        }

        return word;
    }

    private static int Distance(string a, string b)
    {
        if (a.Length == 0)
        {
            return b.Length;
        }

        if (b.Length == 0)
        {
            return a.Length;
        }

        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
