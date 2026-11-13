using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.ViewModels;

/// <summary>One numbered step in a recipe's method.</summary>
public sealed record RecipeStepItem(string NumberText, string Text);

/// <summary>
/// How one generated recipe appears on its card and detail page. "From your pantry" only means the recipe
/// marked the ingredient <see cref="RecipeIngredientDto.IsFromPantry"/>. Whether the pantry holds enough
/// is still an open team decision, so nothing here compares amounts with inventory.
/// </summary>
public sealed class RecipeItemViewModel
{
    private const string Separator = " · ";

    public RecipeItemViewModel(RecipeDto recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);

        Recipe = recipe;
        PantryIngredients = recipe.Ingredients
            .Where(ingredient => ingredient.IsFromPantry)
            .Select(FormatIngredient)
            .ToList();
        IngredientsToBuy = recipe.Ingredients
            .Where(ingredient => !ingredient.IsFromPantry)
            .Select(FormatIngredient)
            .ToList();
        Steps = recipe.Instructions
            .Select((step, index) => new RecipeStepItem($"{index + 1}.", step))
            .ToList();
    }

    public RecipeDto Recipe { get; }

    public string Title => Recipe.Title;

    public string Description => Recipe.Description;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Recipe.Description);

    public string TotalTimeText => Recipe.TotalTimeMinutes > 0
        ? FormatMinutes(Recipe.TotalTimeMinutes)
        : "Time not given";

    public string ServingsText => Recipe.Servings == 1 ? "1 serving" : $"{Recipe.Servings} servings";

    public string MealTypeText => Recipe.MealType == MealType.Any ? "Any meal" : Recipe.MealType.ToString();

    /// <summary>The card's line, e.g. "15 min · 2 servings · Breakfast".</summary>
    public string SummaryText => string.Join(Separator, TotalTimeText, ServingsText, MealTypeText);

    /// <summary>The detail page's line, which also splits the time into prep and cook.</summary>
    public string DetailSummaryText => string.Join(Separator, DetailTimeText, ServingsText, MealTypeText);

    public string IngredientCountsText =>
        $"{PantryIngredients.Count} from your pantry, {IngredientsToBuy.Count} to buy";

    public IReadOnlyList<string> PantryIngredients { get; }

    public IReadOnlyList<string> IngredientsToBuy { get; }

    public bool HasPantryIngredients => PantryIngredients.Count > 0;

    public bool HasIngredientsToBuy => IngredientsToBuy.Count > 0;

    public IReadOnlyList<RecipeStepItem> Steps { get; }
    public Guid Id { get; } = Guid.NewGuid();

    public override string ToString() => Title;

    private string DetailTimeText => Recipe.TotalTimeMinutes > 0
        ? $"{TotalTimeText} (prep {FormatMinutes(Recipe.PrepTimeMinutes)}, cook {FormatMinutes(Recipe.CookTimeMinutes)})"
        : TotalTimeText;

    private static string FormatMinutes(int minutes)
    {
        var hours = minutes / 60;
        var remainder = minutes % 60;

        if (hours == 0)
            return $"{remainder} min";

        return remainder == 0 ? $"{hours} hr" : $"{hours} hr {remainder} min";
    }

    /// <summary>E.g. "2 cups Milk", "1 pinch Nutmeg", "4 Eggs" or "Salt (to taste)".</summary>
    private static string FormatIngredient(RecipeIngredientDto ingredient)
    {
        var text = ingredient.Name;

        if (ingredient.Amount is { } amount)
        {
            var unit = FormatUnit(amount, ingredient.Unit);
            text = unit.Length == 0 ? $"{amount:0.##} {text}" : $"{amount:0.##} {unit} {text}";
        }

        return string.IsNullOrWhiteSpace(ingredient.Notes) ? text : $"{text} ({ingredient.Notes.Trim()})";
    }

    /// <summary>
    /// Units normally arrive as <see cref="MeasurementUnit"/> names. Anything else is free text from the
    /// AI ("pinch", "clove") and is shown as written.
    /// </summary>
    private static string FormatUnit(decimal amount, string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit))
            return string.Empty;

        if (!Enum.TryParse<MeasurementUnit>(unit, ignoreCase: true, out var known) || !Enum.IsDefined(known))
            return unit.Trim();

        if (known is MeasurementUnit.Count or MeasurementUnit.Each)
            return string.Empty;

        var name = known == MeasurementUnit.FluidOunce ? "fluid ounce" : known.ToString().ToLowerInvariant();
        return amount == 1 ? name : $"{name}s";
    }
}
