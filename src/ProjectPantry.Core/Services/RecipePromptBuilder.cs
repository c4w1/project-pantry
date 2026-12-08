using System.Globalization;
using System.Text;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Provider-neutral prompt. JsonSchema is the reply shape (<c>{ "recipes": [RecipeDto...] }</c>); each
/// client passes it to its provider's structured/JSON output mode.
/// </summary>
public sealed record RecipePrompt(string SystemText, string UserText, string JsonSchema);

/// <summary>AI-06 / AI-10: turns a generation request into the prompt sent to the provider.</summary>
public interface IRecipePromptBuilder
{
    RecipePrompt Build(RecipeGenerationRequest request);
}

/// <inheritdoc cref="IRecipePromptBuilder"/>
public sealed class RecipePromptBuilder(TimeProvider timeProvider) : IRecipePromptBuilder
{
    /// <summary>Items expiring within this many days (inclusive) are flagged "use soon".</summary>
    public const int ExpiringSoonDays = 3;

    public const string PantrySectionHeading = "AVAILABLE IN PANTRY";
    public const string AdditionsSectionHeading = "OPTIONAL ADDITIONS";

    private static readonly string UnitNames = string.Join(", ", Enum.GetNames<MeasurementUnit>());
    private static readonly string MealTypeNames = string.Join(", ", Enum.GetNames<MealType>());

    /// <summary>
    /// Every object closes with additionalProperties: false and lists every property as required (nullable
    /// ones allow null), which strict modes on Anthropic and OpenAI need. No numeric or length constraints:
    /// they aren't supported by every provider, so the parser enforces them instead.
    /// </summary>
    public static readonly string RecipeJsonSchema = $$"""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["recipes"],
          "properties": {
            "recipes": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["title", "description", "servings", "prepTimeMinutes", "cookTimeMinutes", "mealType", "ingredients", "instructions"],
                "properties": {
                  "title": { "type": "string" },
                  "description": { "type": "string" },
                  "servings": { "type": "integer" },
                  "prepTimeMinutes": { "type": "integer" },
                  "cookTimeMinutes": { "type": "integer" },
                  "mealType": { "type": "string", "enum": [{{string.Join(", ", Enum.GetNames<MealType>().Select(name => $"\"{name}\""))}}] },
                  "ingredients": {
                    "type": "array",
                    "items": {
                      "type": "object",
                      "additionalProperties": false,
                      "required": ["name", "amount", "unit", "isFromPantry", "notes"],
                      "properties": {
                        "name": { "type": "string" },
                        "amount": { "type": ["number", "null"] },
                        "unit": { "type": ["string", "null"] },
                        "isFromPantry": { "type": "boolean" },
                        "notes": { "type": ["string", "null"] }
                      }
                    }
                  },
                  "instructions": { "type": "array", "items": { "type": "string" } }
                }
              }
            }
          }
        }
        """;

    private static readonly string SystemText = $$"""
        You are the recipe assistant in PantryPal, a home pantry app. You suggest practical home-cooking
        recipes built around what the user already has, so less food goes to waste.

        Rules:
        - Build each recipe mainly from the {{PantrySectionHeading}} list. Prefer items marked "use soon".
        - Never use an item marked "expired".
        - For a pantry item, set "isFromPantry": true, copy its name exactly as listed, use the listed unit
          where it makes sense, and never use more than the amount on hand.
        - Anything else the recipe needs is an optional addition the user would have to buy: set
          "isFromPantry": false. Keep these few. Basic staples (salt, pepper, cooking oil, water) count as
          additions unless they are in the pantry list.
        - "unit" must be one of: {{UnitNames}}. If none fits, use a short word such as "pinch" or "clove",
          or null when there is no unit. Use "Count" for whole items such as eggs.
        - "amount" is a positive number, or null for "to taste".
        - "mealType" is one of: {{MealTypeNames}}.
        - "instructions" are short steps in cooking order, without step numbers.
        - "prepTimeMinutes" and "cookTimeMinutes" are realistic whole minutes.
        - Reply with JSON only, matching this shape: { "recipes": [ ... ] }. No markdown, no commentary.
        """;

    public RecipePrompt Build(RecipeGenerationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var today = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
        var options = request.Options ?? new RecipeGenerationOptions();
        var exclusions = RecipeFilterRules.NormalizeExclusions(options.ExcludedIngredients);
        var user = new StringBuilder();

        user.AppendLine($"Today is {today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.");
        user.AppendLine();
        user.AppendLine($"{PantrySectionHeading} (name: amount unit, notes):");
        foreach (var item in request.Pantry ?? [])
        {
            user.AppendLine($"- {item.Name}: {FormatAmount(item.Quantity)} {item.Unit}{DescribeItem(item, today)}");
        }

        user.AppendLine();
        user.AppendLine($"{AdditionsSectionHeading}:");
        user.AppendLine("- Ingredients not listed above may be included only as optional additions the user would need to buy (\"isFromPantry\": false).");

        user.AppendLine();
        user.AppendLine("REQUEST:");
        var count = Math.Clamp(options.RecipeCount, 1, RecipeContractValidation.MaxRecipeCount);
        user.AppendLine($"- Number of recipes: {count}");
        user.AppendLine(options.Servings is > 0
            ? $"- Servings per recipe: {options.Servings}"
            : "- Servings per recipe: your choice");
        user.AppendLine(options.MaxTotalTimeMinutes is > 0
            ? $"- Maximum total time (prep + cook): {options.MaxTotalTimeMinutes} minutes"
            : "- Maximum total time: no limit");
        user.AppendLine(options.MealType == MealType.Any
            ? "- Meal type: any"
            : $"- Meal type: {options.MealType}");
        user.AppendLine(Enum.IsDefined(options.DietaryPreference) && options.DietaryPreference != DietaryPreference.Any
            ? $"- Dietary preference: {FormatDietaryPreference(options.DietaryPreference)}"
            : "- Dietary preference: none");

        if (exclusions.Count > 0)
        {
            user.AppendLine();
            user.AppendLine("EXPLICIT INGREDIENT EXCLUSIONS:");
            foreach (var exclusion in exclusions)
                user.AppendLine($"- {exclusion}");
            user.AppendLine("Do not include these ingredients in any recipe ingredient list, including optional additions.");
        }

        return new RecipePrompt(SystemText, user.ToString().TrimEnd(), RecipeJsonSchema);
    }

    private static string FormatDietaryPreference(DietaryPreference preference) => preference switch
    {
        DietaryPreference.GlutenFree => "gluten-free",
        _ => preference.ToString().ToLowerInvariant()
    };

    private static string DescribeItem(PantrySnapshotItem item, DateOnly today)
    {
        var notes = new List<string>();

        if (item.ExpirationDate is { } expires)
        {
            var date = expires.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var daysLeft = expires.DayNumber - today.DayNumber;
            notes.Add(daysLeft < 0 ? $"expired {date}"
                : daysLeft <= ExpiringSoonDays ? $"use soon, expires {date}"
                : $"expires {date}");
        }

        if (item.StorageLocation is { } location)
        {
            notes.Add(location.ToString().ToLowerInvariant());
        }

        return notes.Count == 0 ? string.Empty : $" ({string.Join(", ", notes)})";
    }

    private static string FormatAmount(decimal amount) =>
        amount.ToString("0.###", CultureInfo.InvariantCulture);
}
