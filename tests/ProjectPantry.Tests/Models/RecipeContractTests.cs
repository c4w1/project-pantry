using System.Text.Json;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Tests.Models;

public sealed class RecipeContractTests
{
    private static RecipeDto ValidRecipe() => new(
        "Spinach Omelette",
        "A quick omelette that uses up the spinach.",
        Servings: 2,
        PrepTimeMinutes: 5,
        CookTimeMinutes: 10,
        MealType.Breakfast,
        [
            new RecipeIngredientDto("Eggs", 4m, "Count", IsFromPantry: true),
            new RecipeIngredientDto("Spinach", 60m, "Gram", IsFromPantry: true, Notes: "roughly chopped"),
            new RecipeIngredientDto("Feta Cheese", 50m, "Gram", IsFromPantry: false),
            new RecipeIngredientDto("Salt", null, "pinch", IsFromPantry: false)
        ],
        ["Whisk the eggs with a pinch of salt.", "Wilt the spinach in a hot pan.", "Add the eggs and cook until set."]);

    [Fact]
    public void Valid_recipe_has_no_errors_and_reports_total_time()
    {
        var recipe = ValidRecipe();

        Assert.Empty(RecipeContractValidation.ValidateRecipe(recipe));
        Assert.Equal(15, recipe.TotalTimeMinutes);
    }

    [Fact]
    public void Recipe_without_ingredients_or_instructions_is_invalid()
    {
        var recipe = ValidRecipe() with { Title = " ", Ingredients = [], Instructions = [] };

        var errors = RecipeContractValidation.ValidateRecipe(recipe);

        Assert.Contains(errors, error => error.Contains("Title"));
        Assert.Contains(errors, error => error.Contains("ingredient"));
        Assert.Contains(errors, error => error.Contains("instruction"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Ingredient_amount_must_be_positive_when_provided(int amount)
    {
        var ingredient = new RecipeIngredientDto("Rice", amount, "Cup", IsFromPantry: true);

        Assert.Contains(RecipeContractValidation.ValidateIngredient(ingredient), error => error.Contains("Amount"));
    }

    [Fact]
    public void Request_rejects_non_positive_pantry_quantities_and_bad_options()
    {
        var request = new RecipeGenerationRequest(
            [new PantrySnapshotItem("Rice", 0m, MeasurementUnit.Cup)],
            new RecipeGenerationOptions(Servings: 0, MaxTotalTimeMinutes: -5, RecipeCount: 0));

        var errors = RecipeContractValidation.ValidateRequest(request);

        Assert.Contains(errors, error => error.Contains("Quantity"));
        Assert.Contains(errors, error => error.Contains("Servings"));
        Assert.Contains(errors, error => error.Contains("MaxTotalTimeMinutes"));
        Assert.Contains(errors, error => error.Contains("RecipeCount"));
    }

    [Fact]
    public void Failed_result_has_no_recipes_and_a_message()
    {
        var result = RecipeGenerationResult.Failed(RecipeGenerationFailure.RateLimited, "Try again in a minute.");

        Assert.False(result.Success);
        Assert.Empty(result.Recipes);
        Assert.Equal(RecipeGenerationFailure.RateLimited, result.Failure);
    }

    [Fact]
    public void Recipe_round_trips_through_web_json_with_meal_type_by_name()
    {
        var json = JsonSerializer.Serialize(ValidRecipe(), JsonSerializerOptions.Web);

        Assert.Contains("\"mealType\":\"Breakfast\"", json);
        Assert.Contains("\"isFromPantry\":true", json);
        Assert.DoesNotContain("totalTimeMinutes", json);

        var copy = JsonSerializer.Deserialize<RecipeDto>(json, JsonSerializerOptions.Web)!;
        Assert.Equal("Spinach Omelette", copy.Title);
        Assert.Equal(4, copy.Ingredients.Count);
        Assert.Equal(3, copy.Instructions.Count);
    }
}
