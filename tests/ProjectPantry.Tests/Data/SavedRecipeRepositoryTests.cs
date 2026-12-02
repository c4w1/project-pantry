using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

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

    /// <summary>REC-04: a save made before the app closed is complete after it reopens.</summary>
    [Fact]
    public async Task A_saved_recipe_survives_closing_and_reopening_the_app()
    {
        using var test = await TestDatabase.CreateAsync();
        var detailed = new RecipeDto(
            "Shakshuka", "Eggs poached in spiced tomato.", 4, 10, 25, MealType.Dinner,
            [
                new RecipeIngredientDto("Eggs", 6m, "Count", true),
                new RecipeIngredientDto("Canned Tomatoes", 800m, "Gram", true, "crushed"),
                new RecipeIngredientDto("Cumin", 1.5m, "Teaspoon", false),
                new RecipeIngredientDto("Salt", null, null, false, "to taste")
            ],
            ["Simmer the tomatoes with cumin.", "Make wells and crack in the eggs.", "Cover until set."]);
        var saved = await new SavedRecipeRepository(test.Factory).SaveAsync(detailed);
        test.ReleaseConnections();

        // A new factory and migration pass on the same file, as the app does at startup.
        var reopenedFactory = new PantryDbContextFactory(test.FilePath);
        await new DatabaseService(reopenedFactory).InitializeAsync();
        var reopened = new SavedRecipeRepository(reopenedFactory);

        var listed = Assert.Single(await reopened.GetAllAsync());
        var byId = await reopened.GetByIdAsync(saved.Id);

        Assert.Equal(saved.Id, listed.Id);
        Assert.NotNull(byId);
        foreach (var recipe in new[] { listed.Recipe, byId.Recipe })
        {
            Assert.Equal(detailed.Title, recipe.Title);
            Assert.Equal(detailed.Description, recipe.Description);
            Assert.Equal(4, recipe.Servings);
            Assert.Equal(10, recipe.PrepTimeMinutes);
            Assert.Equal(25, recipe.CookTimeMinutes);
            Assert.Equal(MealType.Dinner, recipe.MealType);
            Assert.Equal(detailed.Ingredients, recipe.Ingredients);
            Assert.Equal(detailed.Instructions, recipe.Instructions);
        }
        Assert.Equal(saved.SavedAt, listed.SavedAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task Saving_the_same_recipe_twice_keeps_one_copy()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new SavedRecipeRepository(test.Factory);

        var first = await repository.SaveAsync(Omelette);
        var second = await repository.SaveAsync(Omelette with { });

        Assert.Equal(first.Id, second.Id);
        Assert.Single(await repository.GetAllAsync());
    }

    [Fact]
    public async Task Recipes_that_differ_in_any_detail_are_saved_separately()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new SavedRecipeRepository(test.Factory);

        await repository.SaveAsync(Omelette);
        await repository.SaveAsync(Omelette with { Servings = 4 });
        await repository.SaveAsync(Omelette with { Instructions = ["Whisk the eggs.", "Cook gently."] });

        Assert.Equal(3, (await repository.GetAllAsync()).Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"title":"Broken","servings":2,"ingredients":[],"instructions":["Cook."]}""")]
    [InlineData("""{"title":"Broken","description":"","servings":2,"ingredients":[null],"instructions":["Cook."]}""")]
    [InlineData("""{"title":"Broken","description":"","servings":2,"mealType":"Brunch","ingredients":[],"instructions":[]}""")]
    public async Task A_damaged_save_is_skipped_without_hiding_the_others(string recipeJson)
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new SavedRecipeRepository(test.Factory);
        var good = await repository.SaveAsync(Omelette);
        var damagedId = Guid.NewGuid();
        await using (var db = test.Factory.CreateDbContext())
        {
            db.SavedRecipes.Add(new SavedRecipeEntity
            {
                Id = damagedId,
                Title = "Broken",
                RecipeJson = recipeJson,
                SavedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var all = await repository.GetAllAsync();

        Assert.Equal(good.Id, Assert.Single(all).Id);
        Assert.Null(await repository.GetByIdAsync(damagedId));
    }
}
