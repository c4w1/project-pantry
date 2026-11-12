using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class RecipeResponseParserTests
{
    private static readonly RecipeResponseParser Parser = new();

    private static IReadOnlyList<RecipeDto> Parse(string? text, RecipeGenerationRequest? request = null)
        => Parser.Parse(text, request ?? RecipeReplies.Request());

    [Fact]
    public void Valid_json_maps_every_field()
    {
        var recipe = Assert.Single(Parse(RecipeReplies.ValidJson));

        Assert.Equal("Spinach Omelette", recipe.Title);
        Assert.Equal("Uses up the spinach.", recipe.Description);
        Assert.Equal(2, recipe.Servings);
        Assert.Equal(5, recipe.PrepTimeMinutes);
        Assert.Equal(10, recipe.CookTimeMinutes);
        Assert.Equal(MealType.Breakfast, recipe.MealType);
        Assert.Equal(["Whisk the eggs.", "Wilt the spinach.", "Cook until set."], recipe.Instructions);

        Assert.Equal(new RecipeIngredientDto("Eggs", 4m, "Count", true), recipe.Ingredients[0]);
        Assert.Equal(new RecipeIngredientDto("Spinach", 60m, "Gram", true, "chopped"), recipe.Ingredients[1]);
        Assert.Equal(new RecipeIngredientDto("Feta Cheese", 50m, "Gram", false), recipe.Ingredients[2]);
    }

    [Theory]
    [InlineData("```json\n{0}\n```")]
    [InlineData("```\n{0}\n```")]
    [InlineData("Here are your recipes:\n```json\n{0}\n```\nEnjoy!")]
    [InlineData("Here are your recipes: {0} Enjoy!")]
    public void Fenced_or_wrapped_json_is_unwrapped(string wrapper)
    {
        var recipe = Assert.Single(Parse(wrapper.Replace("{0}", RecipeReplies.ValidJson)));

        Assert.Equal("Spinach Omelette", recipe.Title);
    }

    [Fact]
    public void Bare_array_and_single_recipe_object_are_accepted()
    {
        Assert.Single(Parse($"[{RecipeReplies.ValidRecipeJson}]"));
        Assert.Single(Parse(RecipeReplies.ValidRecipeJson));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData(RecipeReplies.Garbage)]
    [InlineData("{ \"recipes\": [ { \"title\": \"Broken\", ")]
    [InlineData("{ \"something\": \"else\" }")]
    [InlineData("{ \"recipes\": \"not a list\" }")]
    [InlineData("42")]
    public void Garbage_yields_no_recipes(string? text)
    {
        Assert.Empty(Parse(text));
    }

    [Fact]
    public void Recipes_missing_title_ingredients_or_instructions_are_dropped_and_the_rest_kept()
    {
        const string json = """
            { "recipes": [
              { "description": "no title", "servings": 2, "ingredients": [{"name": "Eggs"}], "instructions": ["Cook."] },
              { "title": "No ingredients", "servings": 2, "ingredients": [], "instructions": ["Cook."] },
              { "title": "No steps", "servings": 2, "ingredients": [{"name": "Eggs"}], "instructions": ["  "] },
              { "title": "Keeper", "servings": 2, "ingredients": [{"name": "Eggs"}], "instructions": ["Cook."] },
              "not even an object"
            ] }
            """;

        var recipe = Assert.Single(Parse(json));
        Assert.Equal("Keeper", recipe.Title);
    }

    [Fact]
    public void Missing_or_odd_fields_are_repaired()
    {
        const string json = """
            { "Recipes": [ {
              "Title": "  Fried Rice  ",
              "prepTimeMinutes": "10",
              "cookTimeMinutes": -5,
              "mealType": "supper",
              "ingredients": [
                { "name": "rice", "amount": "1 1/2", "unit": "cups" },
                { "name": "Soy Sauce", "amount": 0, "unit": "tbsp", "isFromPantry": "false", "notes": "  " },
                { "name": "eggs", "amount": 2, "unit": "  " },
                { "amount": 1 },
                "Salt"
              ],
              "instructions": ["1. Heat the pan.", "Step 2: Add the rice.", { "text": "3) Stir in the eggs." }, "350-degree oven not needed."]
            } ] }
            """;

        var recipe = Assert.Single(Parse(json, RecipeReplies.Request(servings: 3)));

        Assert.Equal("Fried Rice", recipe.Title);
        Assert.Equal(string.Empty, recipe.Description);
        Assert.Equal(3, recipe.Servings);               // missing: falls back to the requested servings
        Assert.Equal(10, recipe.PrepTimeMinutes);       // numeric string
        Assert.Equal(0, recipe.CookTimeMinutes);        // negative clamped
        Assert.Equal(MealType.Any, recipe.MealType);    // unknown value

        Assert.Equal(
            [
                new RecipeIngredientDto("rice", 1.5m, "Cup", false),
                new RecipeIngredientDto("Soy Sauce", null, "Tablespoon", false),
                new RecipeIngredientDto("Eggs", 2m, null, true),   // pantry spelling, flag inferred from the match
                new RecipeIngredientDto("Salt", null, null, false)
            ],
            recipe.Ingredients);
        Assert.Equal(["Heat the pan.", "Add the rice.", "Stir in the eggs.", "350-degree oven not needed."], recipe.Instructions);
    }

    [Fact]
    public void Recipe_without_servings_is_dropped_when_none_were_requested()
    {
        const string json = """{ "recipes": [ { "title": "X", "ingredients": [{"name": "Eggs"}], "instructions": ["Cook."] } ] }""";

        Assert.Empty(Parse(json, RecipeReplies.Request(servings: null)));
    }

    [Fact]
    public void Returns_at_most_the_requested_number_of_recipes()
    {
        var one = RecipeReplies.ValidRecipeJson;

        var recipes = Parse($"[{one}, {one}, {one}]", RecipeReplies.Request(recipeCount: 2));

        Assert.Equal(2, recipes.Count);
    }

    [Theory]
    [InlineData("g", "Gram")]
    [InlineData("TBSP", "Tablespoon")]
    [InlineData("tsp.", "Teaspoon")]
    [InlineData("fl oz", "FluidOunce")]
    [InlineData("milliliter", "Milliliter")]
    [InlineData("lbs", "Pound")]
    [InlineData("pinch", "pinch")]
    [InlineData("3", "3")]
    [InlineData(" ", null)]
    public void Units_are_normalized_to_measurement_unit_names_when_possible(string unit, string? expected)
    {
        Assert.Equal(expected, RecipeResponseParser.NormalizeUnit(unit));
    }
}
