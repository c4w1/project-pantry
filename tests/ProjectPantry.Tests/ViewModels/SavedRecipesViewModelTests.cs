using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

public sealed class SavedRecipesViewModelTests
{
    private static readonly SavedRecipe Saved = new(
        Guid.NewGuid(),
        new RecipeDto("Omelette", "", 2, 5, 10, MealType.Breakfast,
            [new RecipeIngredientDto("Eggs", 4m, "Count", true)], ["Cook."]),
        DateTime.UtcNow);

    [Fact]
    public async Task LoadAsync_shows_saved_recipes_and_opening_one_uses_the_detail_page()
    {
        var navigation = new FakeNavigationService();
        var vm = new SavedRecipesViewModel(new FakeSavedRecipeRepository([Saved]), navigation);

        await vm.LoadAsync();
        vm.OpenRecipeCommand.Execute(Assert.Single(vm.Recipes));

        Assert.True(vm.HasRecipes);
        var call = Assert.Single(navigation.Calls);
        Assert.Equal(typeof(RecipeDetailViewModel), call.ViewModelType);
        Assert.Same(Saved, call.Parameter);
    }

    private sealed class FakeSavedRecipeRepository(IReadOnlyList<SavedRecipe> recipes) : ISavedRecipeRepository
    {
        public Task<SavedRecipe> SaveAsync(RecipeDto recipe, CancellationToken cancellationToken = default)
            => Task.FromResult(new SavedRecipe(Guid.NewGuid(), recipe, DateTime.UtcNow));

        public Task<IReadOnlyList<SavedRecipe>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(recipes);

        public Task<SavedRecipe?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(recipes.SingleOrDefault(recipe => recipe.Id == id));
    }
}
