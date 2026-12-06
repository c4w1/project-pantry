using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Tests.ViewModels;

public sealed class RecipeItemViewModelTests
{
    private static RecipeDto Recipe(
        string description = "A quick breakfast.",
        int servings = 2,
        int prep = 5,
        int cook = 10,
        MealType mealType = MealType.Breakfast,
        IReadOnlyList<RecipeIngredientDto>? ingredients = null,
        IReadOnlyList<string>? instructions = null) =>
        new("Omelette", description, servings, prep, cook, mealType,
            ingredients ?? [new RecipeIngredientDto("Eggs", 4m, "Count", true)],
            instructions ?? ["Whisk the eggs.", "Cook them."]);

    private static string Line(decimal? amount, string? unit, string? notes = null, string name = "Milk") =>
        new RecipeItemViewModel(Recipe(ingredients: [new RecipeIngredientDto(name, amount, unit, true, notes)]))
            .PantryIngredients.Single();

    [Fact]
    public void Exposes_the_recipe_it_was_built_from()
    {
        var recipe = Recipe();

        var item = new RecipeItemViewModel(recipe);

        Assert.Same(recipe, item.Recipe);
        Assert.Equal("Omelette", item.Title);
        Assert.Equal("A quick breakfast.", item.Description);
        Assert.Equal("Omelette", item.ToString());
    }

    [Fact]
    public void A_null_recipe_is_rejected() =>
        Assert.Throws<ArgumentNullException>(() => new RecipeItemViewModel(null!));

    [Theory]
    [InlineData("A quick breakfast.", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void HasDescription_is_false_for_a_blank_description(string description, bool expected) =>
        Assert.Equal(expected, new RecipeItemViewModel(Recipe(description)).HasDescription);

    [Theory]
    [InlineData(5, 10, "15 min")]
    [InlineData(0, 1, "1 min")]
    [InlineData(30, 29, "59 min")]
    [InlineData(30, 30, "1 hr")]
    [InlineData(45, 50, "1 hr 35 min")]
    [InlineData(60, 65, "2 hr 5 min")]
    [InlineData(120, 60, "3 hr")]
    public void TotalTimeText_adds_prep_and_cook(int prep, int cook, string expected) =>
        Assert.Equal(expected, new RecipeItemViewModel(Recipe(prep: prep, cook: cook)).TotalTimeText);

    [Fact]
    public void TotalTimeText_says_so_when_the_recipe_gives_no_time() =>
        Assert.Equal("Time not given", new RecipeItemViewModel(Recipe(prep: 0, cook: 0)).TotalTimeText);

    [Theory]
    [InlineData(1, "1 serving")]
    [InlineData(2, "2 servings")]
    [InlineData(12, "12 servings")]
    public void ServingsText_uses_the_right_plural(int servings, string expected) =>
        Assert.Equal(expected, new RecipeItemViewModel(Recipe(servings: servings)).ServingsText);

    [Theory]
    [InlineData(MealType.Any, "Any meal")]
    [InlineData(MealType.Dinner, "Dinner")]
    [InlineData(MealType.Dessert, "Dessert")]
    public void MealTypeText_names_the_meal(MealType mealType, string expected) =>
        Assert.Equal(expected, new RecipeItemViewModel(Recipe(mealType: mealType)).MealTypeText);

    [Fact]
    public void SummaryText_joins_time_servings_and_meal() =>
        Assert.Equal("15 min · 2 servings · Breakfast", new RecipeItemViewModel(Recipe()).SummaryText);

    [Fact]
    public void DetailSummaryText_also_splits_the_time() =>
        Assert.Equal(
            "1 hr 35 min (prep 45 min, cook 50 min) · 2 servings · Breakfast",
            new RecipeItemViewModel(Recipe(prep: 45, cook: 50)).DetailSummaryText);

    [Fact]
    public void DetailSummaryText_leaves_out_the_split_when_there_is_no_time() =>
        Assert.Equal(
            "Time not given · 2 servings · Breakfast",
            new RecipeItemViewModel(Recipe(prep: 0, cook: 0)).DetailSummaryText);

    /// <summary>REC-02: a missing time is stored as 0, so it is left out instead of reading "0 min".</summary>
    [Theory]
    [InlineData(0, 20, "20 min (cook 20 min)")]
    [InlineData(10, 0, "10 min (prep 10 min)")]
    [InlineData(5, 90, "1 hr 35 min (prep 5 min, cook 1 hr 30 min)")]
    public void DetailSummaryText_shows_only_the_times_the_recipe_gives(int prep, int cook, string expectedTime) =>
        Assert.Equal(
            $"{expectedTime} · 2 servings · Breakfast",
            new RecipeItemViewModel(Recipe(prep: prep, cook: cook)).DetailSummaryText);

    [Fact]
    public void Ingredients_are_split_by_IsFromPantry_and_keep_their_order()
    {
        var item = new RecipeItemViewModel(Recipe(ingredients:
        [
            new RecipeIngredientDto("Eggs", 4m, "Count", true),
            new RecipeIngredientDto("Feta Cheese", 50m, "Gram", false),
            new RecipeIngredientDto("Spinach", 60m, "Gram", true),
            new RecipeIngredientDto("Salt", null, null, false, "to taste")
        ]));

        Assert.Equal(["4 Eggs", "60 grams Spinach"], item.PantryIngredients);
        Assert.Equal(["50 grams Feta Cheese", "Salt (to taste)"], item.IngredientsToBuy);
        Assert.Equal("2 from your pantry, 2 to buy", item.IngredientCountsText);
        Assert.True(item.HasPantryIngredients);
        Assert.True(item.HasIngredientsToBuy);
    }

    [Fact]
    public void A_recipe_with_nothing_to_buy_has_an_empty_buy_list()
    {
        var item = new RecipeItemViewModel(Recipe());

        Assert.Empty(item.IngredientsToBuy);
        Assert.False(item.HasIngredientsToBuy);
        Assert.Equal("1 from your pantry, 0 to buy", item.IngredientCountsText);
    }

    [Fact]
    public void A_recipe_with_nothing_from_the_pantry_has_an_empty_pantry_list()
    {
        var item = new RecipeItemViewModel(Recipe(ingredients: [new RecipeIngredientDto("Eggs", 4m, "Count", false)]));

        Assert.Empty(item.PantryIngredients);
        Assert.False(item.HasPantryIngredients);
        Assert.Equal("0 from your pantry, 1 to buy", item.IngredientCountsText);
    }

    [Theory]
    [InlineData(4, "Count", "4 Milk")]
    [InlineData(4, "Each", "4 Milk")]
    [InlineData(4, null, "4 Milk")]
    [InlineData(4, "  ", "4 Milk")]
    [InlineData(1, "Cup", "1 cup Milk")]
    [InlineData(2, "Cup", "2 cups Milk")]
    [InlineData(2, "cup", "2 cups Milk")]
    [InlineData(1.5, "Tablespoon", "1.5 tablespoons Milk")]
    [InlineData(0.333333, "Liter", "0.33 liters Milk")]
    [InlineData(1, "FluidOunce", "1 fluid ounce Milk")]
    [InlineData(8, "FluidOunce", "8 fluid ounces Milk")]
    [InlineData(1, "pinch", "1 pinch Milk")]
    [InlineData(2, " clove ", "2 clove Milk")]
    [InlineData(2, "99", "2 99 Milk")]
    [InlineData(0.999, "Cup", "1 cup Milk")]
    [InlineData(1.004, "Cup", "1 cup Milk")]
    [InlineData(1.005, "Cup", "1.01 cups Milk")]
    [InlineData(0.004, "Gram", "<0.01 grams Milk")]
    [InlineData(0.004, null, "<0.01 Milk")]
    public void An_ingredient_line_shows_its_amount_and_unit(double amount, string? unit, string expected) =>
        Assert.Equal(expected, Line((decimal)amount, unit));

    [Theory]
    [InlineData("Cup")]
    [InlineData("pinch")]
    [InlineData(null)]
    public void An_ingredient_without_an_amount_shows_no_unit(string? unit) =>
        Assert.Equal("Milk", Line(null, unit));

    [Theory]
    [InlineData(null, "2 cups Milk")]
    [InlineData("", "2 cups Milk")]
    [InlineData("  ", "2 cups Milk")]
    [InlineData("warmed", "2 cups Milk (warmed)")]
    [InlineData(" warmed ", "2 cups Milk (warmed)")]
    public void An_ingredient_line_adds_its_notes(string? notes, string expected) =>
        Assert.Equal(expected, Line(2m, "Cup", notes));

    [Fact]
    public void Steps_are_numbered_in_cooking_order()
    {
        var item = new RecipeItemViewModel(Recipe(instructions: ["Whisk.", "Cook.", "Serve."]));

        Assert.Equal(
            [new RecipeStepItem("1.", "Whisk."), new RecipeStepItem("2.", "Cook."), new RecipeStepItem("3.", "Serve.")],
            item.Steps);
    }
}
