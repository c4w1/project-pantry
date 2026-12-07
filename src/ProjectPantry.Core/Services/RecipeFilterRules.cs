using System.Text;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Normalizes the user's explicit ingredient restrictions and compares them with recipe ingredient names.
/// This is deliberately conservative: it can reject a named match, but cannot prove a recipe is allergen-safe
/// or detect cross-contamination, hidden ingredients, or an ingredient the model failed to list.
/// </summary>
public static class RecipeFilterRules
{
    /// <summary>Splits the comma, semicolon, or line-separated text from the recipe screen into restrictions.</summary>
    public static IReadOnlyList<string> ParseExcludedIngredients(string? text) =>
        NormalizeExclusions(text?.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>Removes blank, duplicate, and overlong restrictions before they are sent to a provider.</summary>
    public static IReadOnlyList<string> NormalizeExclusions(IEnumerable<string>? exclusions)
    {
        if (exclusions is null)
            return [];

        return exclusions
            .Select(NormalizeDisplayText)
            .Where(value => value.Length is > 0 and <= RecipeContractValidation.MaxIngredientNameLength)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Returns the explicit restrictions whose terms occur in a recipe's listed ingredients.</summary>
    public static IReadOnlyList<string> FindExcludedIngredients(
        RecipeDto recipe,
        IReadOnlyList<string>? exclusions)
    {
        ArgumentNullException.ThrowIfNull(recipe);

        var normalized = NormalizeExclusions(exclusions);
        if (normalized.Count == 0)
            return [];

        return normalized
            .Where(exclusion => recipe.Ingredients.Any(ingredient => IngredientNamesMatch(ingredient.Name, exclusion)))
            .ToList();
    }

    private static string NormalizeDisplayText(string? value) =>
        string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static bool IngredientNamesMatch(string? ingredientName, string exclusion)
    {
        var ingredientTokens = Tokens(ingredientName);
        var exclusionTokens = Tokens(exclusion);
        return ingredientTokens.Count > 0 && exclusionTokens.Count > 0
            && (ContainsPhrase(ingredientTokens, exclusionTokens) || ContainsPhrase(exclusionTokens, ingredientTokens));
    }

    private static IReadOnlyList<string> Tokens(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return [];

        var text = new StringBuilder(value.Length);
        foreach (var character in value)
            text.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');

        return text.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Singularize)
            .ToList();
    }

    private static string Singularize(string token) =>
        token.Length > 3 && token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal)
            ? token[..^1]
            : token;

    private static bool ContainsPhrase(IReadOnlyList<string> source, IReadOnlyList<string> phrase)
    {
        if (phrase.Count > source.Count)
            return false;

        for (var start = 0; start <= source.Count - phrase.Count; start++)
        {
            var matches = true;
            for (var index = 0; index < phrase.Count; index++)
            {
                if (!string.Equals(source[start + index], phrase[index], StringComparison.Ordinal))
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
                return true;
        }

        return false;
    }
}
