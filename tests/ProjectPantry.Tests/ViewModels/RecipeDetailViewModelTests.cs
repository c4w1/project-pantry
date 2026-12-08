using ProjectPantry.Core.Data.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Cooking;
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
        ISavedRecipeRepository? savedRecipes = null,
        ICookingStarter? cooking = null)
    {
        var pantryCheck = new PantryCheckViewModel(
            availability: null!,
            logger: NullLogger<PantryCheckViewModel>.Instance);

        return new RecipeDetailViewModel(
            cooking: cooking!,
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

    /// <summary>
    /// Cooking mode resumes a session only for the same recipe ID. Reopening a saved recipe builds a new
    /// view model, so the ID has to come from the saved recipe, not from the view model.
    /// </summary>
    [Fact]
    public void Reopening_a_saved_recipe_resumes_its_cooking_session()
    {
        var starter = new RecordingCookingStarter();
        var saved = new SavedRecipe(Guid.NewGuid(), Omelette.Recipe, DateTime.UtcNow);
        var vm = CreateViewModel(new FakeNavigationService(), cooking: starter);

        vm.OnNavigatedTo(saved);
        vm.StartCookingCommand.Execute(null);
        vm.OnNavigatedTo(saved);
        vm.StartCookingCommand.Execute(null);

        Assert.Equal(
            new[] { CookingStartStatus.Started, CookingStartStatus.Resumed },
            starter.Results.Select(r => r.Status));
        Assert.False(vm.IsDiscardPromptVisible);
        Assert.Equal(saved.Id, starter.Drafts[^1].RecipeId);
    }

    [Fact]
    public void A_different_saved_recipe_still_asks_before_replacing_the_session()
    {
        var starter = new RecordingCookingStarter();
        var vm = CreateViewModel(new FakeNavigationService(), cooking: starter);

        vm.OnNavigatedTo(new SavedRecipe(Guid.NewGuid(), Omelette.Recipe, DateTime.UtcNow));
        vm.StartCookingCommand.Execute(null);
        vm.OnNavigatedTo(new SavedRecipe(Guid.NewGuid(), Omelette.Recipe, DateTime.UtcNow));
        vm.StartCookingCommand.Execute(null);

        Assert.Equal(CookingStartStatus.SessionInProgress, starter.Results[^1].Status);
        Assert.True(vm.IsDiscardPromptVisible);
    }

    /// <summary>
    /// A unit the app doesn't know ("2 cloves") can't be deducted. The line is shown but not measured,
    /// instead of the whole recipe being rejected as incomplete.
    /// </summary>
    [Fact]
    public void A_line_with_an_unknown_unit_is_display_only_and_cooking_still_starts()
    {
        var starter = new RecordingCookingStarter();
        var vm = CreateViewModel(new FakeNavigationService(), cooking: starter);
        vm.OnNavigatedTo(new RecipeItemViewModel(new RecipeDto(
            "Garlic eggs", "", 2, 5, 10, MealType.Breakfast,
            [new RecipeIngredientDto("Eggs", 4m, "Count", true), new RecipeIngredientDto("Garlic", 2m, "cloves", false)],
            ["Cook the eggs with the garlic."])));

        vm.StartCookingCommand.Execute(null);

        Assert.Equal(CookingStartStatus.Started, Assert.Single(starter.Results).Status);
        Assert.False(vm.HasError);
        var lines = Assert.Single(starter.Drafts).Ingredients;
        Assert.Equal((4m, MeasurementUnit.Count), (lines[0].Quantity!.Value, lines[0].Unit!.Value));
        Assert.Null(lines[1].Quantity);
        Assert.Null(lines[1].Unit);
        Assert.Equal("2 cloves Garlic", lines[1].DisplayText);
    }

    /// <summary>REC-03: cooking gets the amounts for the servings the user picked, not the recipe's own.</summary>
    [Fact]
    public void Cooking_uses_the_amounts_for_the_chosen_servings()
    {
        var starter = new RecordingCookingStarter();
        var vm = CreateViewModel(new FakeNavigationService(), cooking: starter);
        vm.OnNavigatedTo(Omelette);

        vm.TargetServings = 3;
        vm.StartCookingCommand.Execute(null);

        var draft = Assert.Single(starter.Drafts);
        Assert.Equal(3, draft.BaseServings);
        var eggs = Assert.Single(draft.Ingredients);
        Assert.Equal(6m, eggs.Quantity);
        Assert.Equal("6 Eggs", eggs.DisplayText);
    }

    /// <summary>The real starter and session store, with a navigator that always succeeds.</summary>
    private sealed class RecordingCookingStarter : ICookingStarter
    {
        private readonly CookingStarter _inner = new(
            new CookingSessionStore(NullLogger<CookingSessionStore>.Instance),
            new AlwaysNavigates(),
            NullLogger<CookingStarter>.Instance);

        public List<CookingSessionDraft> Drafts { get; } = [];

        public List<CookingStartResult> Results { get; } = [];

        public CookingStartResult StartCooking(CookingSessionDraft draft, bool discardExisting = false) =>
            Record(draft, _inner.StartCooking(draft, discardExisting));

        public CookingStartResult MarkAsCooked(CookingSessionDraft draft, bool discardExisting = false) =>
            Record(draft, _inner.MarkAsCooked(draft, discardExisting));

        private CookingStartResult Record(CookingSessionDraft draft, CookingStartResult result)
        {
            Drafts.Add(draft);
            Results.Add(result);
            return result;
        }

        private sealed class AlwaysNavigates : ICookingNavigator
        {
            public bool GoToCookingMode(Guid sessionId) => true;

            public bool GoToFinishCooking(Guid sessionId) => true;
        }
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
