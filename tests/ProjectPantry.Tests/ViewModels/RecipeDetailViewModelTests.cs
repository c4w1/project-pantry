using ProjectPantry.Core.Data.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

public sealed class RecipeDetailViewModelTests
{
    private static readonly RecipeItemViewModel Omelette = new(new RecipeDto(
        "Omelette", "", 2, 5, 10, MealType.Breakfast,
        [new RecipeIngredientDto("Eggs", 4m, "Count", true)],
        ["Cook the eggs."]));

    private static RecipeDetailViewModel CreateViewModel(
        INavigationService navigation,
        ISavedRecipeRepository? savedRecipes = null)
    {
        var pantryCheck = new PantryCheckViewModel(
            availability: null!,
            logger: NullLogger<PantryCheckViewModel>.Instance);

        return new RecipeDetailViewModel(
            cooking: null!,
            navigation: navigation,
            savedRecipes: savedRecipes,
            pantryCheck: pantryCheck);
    }

    [Fact]
    public void OnNavigatedTo_with_recipe_shows_the_recipe_it_was_given()
    {
        var vm = CreateViewModel(new FakeNavigationService());

        vm.OnNavigatedTo(Omelette);

        Assert.Same(Omelette, vm.Recipe);
        Assert.False(vm.IsSaved);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a recipe")]
    public void OnNavigatedTo_with_invalid_parameter_shows_nothing(
        object? parameter)
    {
        var vm = CreateViewModel(new FakeNavigationService());

        vm.OnNavigatedTo(Omelette);
        vm.OnNavigatedTo(parameter);

        Assert.Null(vm.Recipe);
        Assert.False(vm.IsSaved);
    }

    [Fact]
    public void GoBackCommand_goes_back()
    {
        var navigation = new FakeNavigationService();
        var vm = CreateViewModel(navigation);

        vm.GoBackCommand.Execute(null);

        Assert.Equal(1, navigation.GoBackCalls);
    }

    [Fact]
    public void A_generated_recipe_can_be_saved()
    {
        var vm = CreateViewModel(new FakeNavigationService(), new FakeSavedRecipeRepository());

        vm.OnNavigatedTo(Omelette);

        Assert.False(vm.IsSaved);
        Assert.True(vm.CanSave);
    }

    [Fact]
    public void Without_a_repository_nothing_can_be_saved()
    {
        var vm = CreateViewModel(new FakeNavigationService());

        vm.OnNavigatedTo(Omelette);

        Assert.False(vm.CanSave);
    }

    /// <summary>REC-04: reopening a saved recipe shows the same details and doesn't offer to save it again.</summary>
    [Fact]
    public void A_saved_recipe_reopens_with_its_details_and_is_already_saved()
    {
        var vm = CreateViewModel(new FakeNavigationService(), new FakeSavedRecipeRepository());
        var saved = new SavedRecipe(Guid.NewGuid(), Omelette.Recipe, DateTime.UtcNow);

        vm.OnNavigatedTo(saved);

        Assert.NotNull(vm.Recipe);
        Assert.Same(Omelette.Recipe, vm.Recipe.Recipe);
        Assert.Equal(Omelette.DetailSummaryText, vm.Recipe.DetailSummaryText);
        Assert.Equal(Omelette.PantryIngredients, vm.Recipe.PantryIngredients);
        Assert.Equal(Omelette.Steps, vm.Recipe.Steps);
        Assert.True(vm.IsSaved);
        Assert.False(vm.CanSave);
    }

    [Fact]
    public async Task SaveCommand_saves_the_recipe_once_and_says_so()
    {
        var repository = new FakeSavedRecipeRepository();
        var vm = CreateViewModel(new FakeNavigationService(), repository);
        vm.OnNavigatedTo(Omelette);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Same(Omelette.Recipe, Assert.Single(repository.Saved));
        Assert.True(vm.IsSaved);
        Assert.False(vm.CanSave);
        Assert.False(vm.IsSaving);
        Assert.Equal("Saved to your recipes.", vm.SaveMessage);
    }

    [Fact]
    public async Task A_failed_save_says_so_and_can_be_retried()
    {
        var repository = new FakeSavedRecipeRepository { Fail = true };
        var vm = CreateViewModel(new FakeNavigationService(), repository);
        vm.OnNavigatedTo(Omelette);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsSaved);
        Assert.False(vm.IsSaving);
        Assert.True(vm.CanSave);
        Assert.Equal("This recipe could not be saved. Please try again.", vm.SaveMessage);
    }

    [Fact]
    public async Task Navigating_away_clears_the_last_save_message()
    {
        var vm = CreateViewModel(new FakeNavigationService(), new FakeSavedRecipeRepository());
        vm.OnNavigatedTo(Omelette);
        await vm.SaveCommand.ExecuteAsync(null);

        vm.OnNavigatedTo(Omelette);

        Assert.Equal(string.Empty, vm.SaveMessage);
    }

    /// <summary>
    /// The recipes page keeps its results, so the user can save, go back, reopen the same recipe and save
    /// again. That must not leave two copies in the saved list.
    /// </summary>
    [Fact]
    public async Task Saving_the_same_generated_recipe_after_reopening_it_keeps_one_copy()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new SavedRecipeRepository(test.Factory);
        var vm = CreateViewModel(new FakeNavigationService(), repository);

        vm.OnNavigatedTo(Omelette);
        await vm.SaveCommand.ExecuteAsync(null);
        vm.OnNavigatedTo(Omelette);
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        Assert.Single(await repository.GetAllAsync());
    }

    /// <summary>
    /// REC-01 with the servings box (REC-03): scaled amounts are rounded and their units pluralised the same
    /// way as the recipe's own list, so a third of a cup reads "0.33 cups", not "0.333 Cup".
    /// </summary>
    [Fact]
    public void Scaled_ingredients_read_like_the_recipe_list()
    {
        var pancakes = new RecipeItemViewModel(new RecipeDto(
            "Pancakes", "", 3, 5, 10, MealType.Breakfast,
            [new RecipeIngredientDto("Flour", 1m, "Cup", true)],
            ["Mix and cook."]));
        var vm = CreateViewModel(new FakeNavigationService());

        vm.OnNavigatedTo(pancakes);
        Assert.Equal("1 cup Flour", Assert.Single(vm.ScaledPantryIngredients));

        vm.TargetServings = 1;
        Assert.Equal("0.33 cups Flour", Assert.Single(vm.ScaledPantryIngredients));

        vm.TargetServings = 6;
        Assert.Equal("2 cups Flour", Assert.Single(vm.ScaledPantryIngredients));
    }

    private sealed class FakeSavedRecipeRepository : ISavedRecipeRepository
    {
        public List<RecipeDto> Saved { get; } = [];

        public bool Fail { get; init; }

        public Task<SavedRecipe> SaveAsync(RecipeDto recipe, CancellationToken cancellationToken = default)
        {
            if (Fail)
                throw new InvalidOperationException("Disk full.");

            Saved.Add(recipe);
            return Task.FromResult(new SavedRecipe(Guid.NewGuid(), recipe, DateTime.UtcNow));
        }

        public Task<IReadOnlyList<SavedRecipe>> GetAllAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SavedRecipe?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
