using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class RecipeFilterRulesTests
{
    private static readonly RecipeDto Recipe = new(
        "Test recipe", "", 2, 5, 10, MealType.Any,
        [
            new RecipeIngredientDto("Roasted Peanuts", 50m, "Gram", false),
            new RecipeIngredientDto("Whole Milk", 1m, "Cup", false),
            new RecipeIngredientDto("Eggs", 2m, "Count", true)
        ],
        ["Cook."]);

    [Fact]
    public void Parses_comma_semicolon_and_line_separated_terms_without_duplicates()
    {
        var exclusions = RecipeFilterRules.ParseExcludedIngredients(" peanuts; milk\nPeanuts,  ");

        Assert.Equal(["peanuts", "milk"], exclusions);
    }

    [Fact]
    public void Finds_case_insensitive_phrase_and_singular_plural_matches()
    {
        var matches = RecipeFilterRules.FindExcludedIngredients(Recipe, ["peanut", "MILK", "shellfish"]);

        Assert.Equal(["peanut", "MILK"], matches);
    }

    [Fact]
    public void Blank_or_overlong_restrictions_are_ignored()
    {
        var exclusions = RecipeFilterRules.NormalizeExclusions([" ", new string('a', RecipeContractValidation.MaxIngredientNameLength + 1)]);

        Assert.Empty(exclusions);
    }
}
