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

    [Fact]
    public async Task LoadAsync_with_nothing_saved_shows_the_empty_state()
    {
        var vm = new SavedRecipesViewModel(new FakeSavedRecipeRepository([]), new FakeNavigationService());

        await vm.LoadAsync();

        Assert.False(vm.HasRecipes);
        Assert.False(vm.HasError);
        Assert.False(vm.IsBusy);
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public async Task LoadAsync_shows_an_error_when_the_database_cannot_be_read()
    {
        var vm = new SavedRecipesViewModel(new FakeSavedRecipeRepository([]) { Fail = true }, new FakeNavigationService());

        await vm.LoadAsync();

        Assert.True(vm.HasError);
        Assert.Equal("Saved recipes could not be loaded. Please try again.", vm.ErrorMessage);
        Assert.False(vm.IsEmpty);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task A_saved_list_item_shows_the_recipe_summary_and_save_date()
    {
        var savedAt = new DateTime(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc);
        var vm = new SavedRecipesViewModel(
            new FakeSavedRecipeRepository([Saved with { SavedAt = savedAt }]), new FakeNavigationService());

        await vm.LoadAsync();

        var item = Assert.Single(vm.Recipes);
        Assert.Equal("Omelette", item.Title);
        Assert.Equal("15 min · 2 servings · Breakfast", item.SummaryText);
        Assert.Equal($"Saved {savedAt.ToLocalTime():MMM d, yyyy}", item.SavedOnText);
    }

    private sealed class FakeSavedRecipeRepository(IReadOnlyList<SavedRecipe> recipes) : ISavedRecipeRepository
    {
        public bool Fail { get; init; }

        public Task<SavedRecipe> SaveAsync(RecipeDto recipe, CancellationToken cancellationToken = default)
            => Task.FromResult(new SavedRecipe(Guid.NewGuid(), recipe, DateTime.UtcNow));

        public Task<IReadOnlyList<SavedRecipe>> GetAllAsync(CancellationToken cancellationToken = default)
            => Fail ? throw new InvalidOperationException("Database locked.") : Task.FromResult(recipes);

        public Task<SavedRecipe?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(recipes.SingleOrDefault(recipe => recipe.Id == id));
    }
}
