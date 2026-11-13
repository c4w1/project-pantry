using System.Globalization;
using System.Text.RegularExpressions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Helpers;

/// <summary>What the Add recipe form collected. Ingredients and instructions are one item per line.</summary>
public sealed record ManualRecipeInput(
    string? Title,
    string? Description,
    int Servings,
    int PrepTimeMinutes,
    int CookTimeMinutes,
    MealType MealType,
    string? IngredientsText,
    string? InstructionsText);

/// <summary>On success Recipe is set and Errors is empty; otherwise Recipe is null and Errors is safe to show the user.</summary>
public sealed record ManualRecipeBuildResult(RecipeDto? Recipe, IReadOnlyList<string> Errors)
{
    public bool Success => Recipe is not null && Errors.Count == 0;
}

/// <summary>
/// Turns the Add recipe form into a <see cref="RecipeDto"/> so a hand-entered recipe is exactly the same
/// shape as a generated one: the recipe list, detail page and cooking mode need no special case.
/// Final checking is <see cref="RecipeContractValidation.ValidateRecipe"/>, not a second rule set.
///
/// Ingredient lines are "amount unit name[, notes]" ("2 Cup Flour", "60 Gram Spinach, roughly chopped") or
/// just "name[, notes]" ("Salt, to taste"). Units are MeasurementUnit names, so the amount compares directly
/// with pantry rows (see the unit rule in the recipe generation contract). A number with no unit is an error
/// rather than a guess, because "200 g flour" must not quietly become an ingredient called "G Flour".
/// </summary>
public static partial class ManualRecipeBuilder
{
    // "1." / "2)" / "Step 3:" at the start of a step. The page numbers steps itself. Mirrors what the
    // AI response parser strips; not followed by a digit so "2.5 cups" is left alone.
    [GeneratedRegex(@"^\s*(?:step\s*\d+\s*[.):]?|\d+[.)](?!\d))\s*", RegexOptions.IgnoreCase)]
    private static partial Regex StepNumberPrefix();

    /// <param name="pantryNames">
    /// Optional lookup (must be case-insensitive) from any spelling to the pantry's spelling. A match uses the
    /// pantry's spelling and sets IsFromPantry, the same repair the AI response parser applies.
    /// </param>
    public static ManualRecipeBuildResult Build(
        ManualRecipeInput input, IReadOnlyDictionary<string, string>? pantryNames = null)
    {
        var errors = new List<string>();
        var ingredients = ParseIngredients(input.IngredientsText, pantryNames, errors);
        var hadLineErrors = errors.Count > 0;

        var instructions = Lines(input.InstructionsText)
            .Select(line => StepNumberPrefix().Replace(line.Text, string.Empty).Trim())
            .Where(step => step.Length > 0)
            .ToList();

        var recipe = new RecipeDto(
            (input.Title ?? string.Empty).Trim(),
            (input.Description ?? string.Empty).Trim(),
            input.Servings,
            input.PrepTimeMinutes,
            input.CookTimeMinutes,
            input.MealType,
            ingredients,
            instructions);

        foreach (var problem in RecipeContractValidation.ValidateRecipe(recipe))
        {
            // A bad ingredient line already explains itself; "at least one ingredient" on top is noise.
            if (hadLineErrors && problem.StartsWith("At least one ingredient", StringComparison.Ordinal)) continue;
            errors.Add(problem);
        }

        return errors.Count == 0 ? new(recipe, []) : new(null, errors);
    }

    private static List<RecipeIngredientDto> ParseIngredients(
        string? text, IReadOnlyDictionary<string, string>? pantryNames, List<string> errors)
    {
        var ingredients = new List<RecipeIngredientDto>();
        foreach (var (lineNumber, line) in Lines(text))
        {
            var ingredient = ParseIngredient(line, lineNumber, pantryNames, errors);
            if (ingredient is not null) ingredients.Add(ingredient);
        }

        return ingredients;
    }

    private static RecipeIngredientDto? ParseIngredient(
        string line, int lineNumber, IReadOnlyDictionary<string, string>? pantryNames, List<string> errors)
    {
        var body = line;
        string? notes = null;
        var comma = body.IndexOf(',');
        if (comma >= 0)
        {
            notes = body[(comma + 1)..].Trim();
            body = body[..comma];
            if (notes.Length == 0) notes = null;
        }

        var tokens = body.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            errors.Add($"Line {lineNumber}: add an ingredient name before the comma.");
            return null;
        }

        decimal? amount = null;
        string? unit = null;
        string name;

        if (char.IsDigit(tokens[0][0]))
        {
            if (tokens.Length >= 3
                && decimal.TryParse(tokens[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
                && parsed > 0
                && ToUnitName(tokens[1]) is { } unitName)
            {
                amount = parsed;
                unit = unitName;
                name = string.Join(' ', tokens[2..]);
            }
            else
            {
                errors.Add($"Line {lineNumber}: write \"amount unit name\", like \"2 Cup Flour\" or \"4 Count Eggs\" " +
                           $"(units: {string.Join(", ", Enum.GetNames<MeasurementUnit>())}). " +
                           "Use decimals such as 0.5 for fractions.");
                return null;
            }
        }
        else
        {
            name = string.Join(' ', tokens);
        }

        var isFromPantry = false;
        if (pantryNames is not null && pantryNames.TryGetValue(name, out var pantrySpelling))
        {
            name = pantrySpelling;
            isFromPantry = true;
        }

        return new RecipeIngredientDto(name, amount, unit, isFromPantry, notes);
    }

    /// <summary>"cup", "Cups" and "CUP" all give "Cup". Numbers and unknown words give null.</summary>
    private static string? ToUnitName(string token)
    {
        if (!char.IsLetter(token[0])) return null;
        return Match(token) ?? (token.EndsWith('s') || token.EndsWith('S') ? Match(token[..^1]) : null);

        static string? Match(string candidate) =>
            Enum.TryParse<MeasurementUnit>(candidate, ignoreCase: true, out var unit) && Enum.IsDefined(unit)
                ? unit.ToString()
                : null;
    }

    /// <summary>Non-blank lines, trimmed, with their original 1-based line numbers for error messages.</summary>
    private static IEnumerable<(int Number, string Text)> Lines(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;

        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length > 0) yield return (i + 1, trimmed);
        }
    }
}