using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Tests.Data;

public sealed class SavedRecipeRepositoryTests
{
    private static readonly RecipeDto Omelette = new(
        "Omelette", "A quick breakfast.", 2, 5, 10, MealType.Breakfast,
        [new RecipeIngredientDto("Eggs", 4m, "Count", true)],
        ["Whisk the eggs.", "Cook in a pan."]);

    [Fact]
    public async Task SaveAsync_persists_the_complete_recipe_across_contexts()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new SavedRecipeRepository(test.Factory);

        var saved = await repository.SaveAsync(Omelette);
        var all = await repository.GetAllAsync();
        var reopened = await repository.GetByIdAsync(saved.Id);

        var listItem = Assert.Single(all);
        Assert.Equal(saved.Id, listItem.Id);
        Assert.Equal("Omelette", listItem.Recipe.Title);
        Assert.Equal(2, listItem.Recipe.Instructions.Count);
        Assert.Equal(Omelette.Title, reopened?.Recipe.Title);
        Assert.Equal(Omelette.Ingredients[0], reopened?.Recipe.Ingredients[0]);
    }

    [Fact]
    public async Task GetAllAsync_returns_newest_saved_recipe_first()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new SavedRecipeRepository(test.Factory);

        await repository.SaveAsync(Omelette);
        await Task.Delay(10);
        await repository.SaveAsync(Omelette with { Title = "Herb omelette" });

        var recipes = await repository.GetAllAsync();

        Assert.Collection(recipes,
            recipe => Assert.Equal("Herb omelette", recipe.Recipe.Title),
            recipe => Assert.Equal("Omelette", recipe.Recipe.Title));
    }

    [Fact]
    public async Task SaveAsync_rejects_an_invalid_recipe()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new SavedRecipeRepository(test.Factory);

        await Assert.ThrowsAsync<ArgumentException>(() => repository.SaveAsync(Omelette with { Title = " " }));
    }
}
