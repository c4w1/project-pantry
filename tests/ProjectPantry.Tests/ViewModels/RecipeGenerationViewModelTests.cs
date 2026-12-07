using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

public sealed class RecipeGenerationViewModelTests
{
    private static readonly RecipeDto Omelette = new(
        "Omelette", "", 2, 5, 10, MealType.Breakfast,
        [new RecipeIngredientDto("Eggs", 4m, "Count", true)],
        ["Cook the eggs."]);

    private static readonly RecipeDto Soup = new(
        "Soup", "", 4, 10, 30, MealType.Dinner,
        [new RecipeIngredientDto("Stock", 1m, "Liter", false)],
        ["Simmer the stock."]);

    private static readonly IReadOnlyList<PantrySnapshotItem> Pantry =
        [new PantrySnapshotItem("Eggs", 6m, MeasurementUnit.Count)];

    private static RecipeGenerationViewModel Create(
        FakeGenerationService service,
        IPantrySnapshotBuilder? snapshot = null,
        FakeNavigationService? navigation = null)
        => new(
            service,
            snapshot ?? new FakeSnapshotBuilder(Pantry),
            navigation ?? new FakeNavigationService(),
            NullLogger<RecipeGenerationViewModel>.Instance);

    [Fact]
    public async Task Generate_sends_snapshot_and_options_and_fills_recipes()
    {
        var service = new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette]));
        var vm = Create(service);
        vm.Servings = 2;
        vm.MaxTotalTimeMinutes = 20;
        vm.SelectedMealType = MealType.Breakfast;
        vm.RecipeCount = 1;

        await vm.GenerateCommand.ExecuteAsync(null);

        Assert.Equal(Pantry, service.LastRequest!.Pantry);
        Assert.Equal(new RecipeGenerationOptions(2, 20, MealType.Breakfast, 1), service.LastRequest.Options);
        Assert.Equal(Omelette, Assert.Single(vm.Recipes).Recipe);
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task Generate_sends_dietary_preference_and_parsed_exclusions()
    {
        var service = new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette]));
        var vm = Create(service);
        vm.SelectedDietaryPreference = DietaryPreference.Vegan;
        vm.ExcludedIngredientsText = " peanuts; Milk\n peanuts ";

        await vm.GenerateCommand.ExecuteAsync(null);

        var options = service.LastRequest!.Options;
        Assert.Equal(DietaryPreference.Vegan, options.DietaryPreference);
        Assert.Equal(["peanuts", "Milk"], options.ExcludedIngredients);
    }

    [Fact]
    public async Task IsGenerating_and_IsBusy_are_true_only_while_the_request_runs()
    {
        var gate = new TaskCompletionSource<RecipeGenerationResult>();
        var vm = Create(new FakeGenerationService(gate.Task));

        var running = vm.GenerateCommand.ExecuteAsync(null);
        Assert.True(vm.IsGenerating);
        Assert.True(vm.IsBusy);

        gate.SetResult(RecipeGenerationResult.Succeeded([Omelette]));
        await running;

        Assert.False(vm.IsGenerating);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Failure_shows_the_message_and_failure_kind()
    {
        var vm = Create(new FakeGenerationService(
            RecipeGenerationResult.Failed(RecipeGenerationFailure.MissingApiKey, "Add your key in Settings.")));

        await vm.GenerateCommand.ExecuteAsync(null);

        Assert.Empty(vm.Recipes);
        Assert.True(vm.HasError);
        Assert.Equal("Add your key in Settings.", vm.ErrorMessage);
        Assert.Equal(RecipeGenerationFailure.MissingApiKey, vm.LastFailure);
    }

    [Fact]
    public async Task Unexpected_exception_becomes_an_error_message()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([])),
            new FakeSnapshotBuilder(new InvalidOperationException("db gone")));

        await vm.GenerateCommand.ExecuteAsync(null);

        Assert.True(vm.HasError);
        Assert.False(vm.IsGenerating);
    }

    [Fact]
    public async Task Cancel_stops_generation_without_an_error()
    {
        var vm = Create(new FakeGenerationService(new TaskCompletionSource<RecipeGenerationResult>().Task));

        var running = vm.GenerateCommand.ExecuteAsync(null);
        vm.GenerateCancelCommand.Execute(null);
        await running;

        Assert.False(vm.IsGenerating);
        Assert.False(vm.HasError);
    }

    [Fact]
    public async Task A_new_run_clears_the_previous_error_and_recipes()
    {
        var service = new FakeGenerationService(RecipeGenerationResult.Failed(RecipeGenerationFailure.Network, "Offline."));
        var vm = Create(service);
        await vm.GenerateCommand.ExecuteAsync(null);

        service.Next = Task.FromResult(RecipeGenerationResult.Succeeded([Omelette]));
        await vm.GenerateCommand.ExecuteAsync(null);

        Assert.False(vm.HasError);
        Assert.Null(vm.LastFailure);
        Assert.Single(vm.Recipes);
    }

    [Theory]
    [InlineData(RecipeGenerationFailure.MissingApiKey, "Open Settings", typeof(SettingsViewModel))]
    [InlineData(RecipeGenerationFailure.InvalidApiKey, "Open Settings", typeof(SettingsViewModel))]
    [InlineData(RecipeGenerationFailure.NoUsablePantryData, "Open Pantry", typeof(InventoryViewModel))]
    public async Task A_failure_the_user_can_fix_offers_a_way_to_fix_it(
        RecipeGenerationFailure failure, string actionText, Type destination)
    {
        var navigation = new FakeNavigationService();
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Failed(failure, "Nope.")), navigation: navigation);

        await vm.GenerateCommand.ExecuteAsync(null);

        Assert.True(vm.HasErrorAction);
        Assert.Equal(actionText, vm.ErrorActionText);

        vm.RunErrorActionCommand.Execute(null);

        Assert.Equal(destination, Assert.Single(navigation.Calls).ViewModelType);
    }

    [Theory]
    [InlineData(RecipeGenerationFailure.RateLimited)]
    [InlineData(RecipeGenerationFailure.Network)]
    [InlineData(RecipeGenerationFailure.EmptyResponse)]
    [InlineData(RecipeGenerationFailure.MalformedResponse)]
    public async Task A_failure_the_user_cant_fix_elsewhere_offers_no_action(RecipeGenerationFailure failure)
    {
        var navigation = new FakeNavigationService();
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Failed(failure, "Nope.")), navigation: navigation);

        await vm.GenerateCommand.ExecuteAsync(null);
        vm.RunErrorActionCommand.Execute(null);

        Assert.True(vm.HasError);
        Assert.False(vm.HasErrorAction);
        Assert.Empty(vm.ErrorActionText);
        Assert.Empty(navigation.Calls);
    }

    [Fact]
    public async Task An_error_action_appearing_is_announced_to_the_page()
    {
        var vm = Create(new FakeGenerationService(
            RecipeGenerationResult.Failed(RecipeGenerationFailure.MissingApiKey, "Add your key.")));
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.GenerateCommand.ExecuteAsync(null);

        Assert.Contains(nameof(vm.HasError), raised);
        Assert.Contains(nameof(vm.HasErrorAction), raised);
        Assert.Contains(nameof(vm.ErrorActionText), raised);
    }

    [Theory]
    [InlineData(RecipeGenerationFailure.MissingApiKey)]
    [InlineData(RecipeGenerationFailure.InvalidApiKey)]
    [InlineData(RecipeGenerationFailure.NoUsablePantryData)]
    public async Task Coming_back_clears_an_error_the_user_went_to_fix(RecipeGenerationFailure failure)
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Failed(failure, "Nope.")));
        await vm.GenerateCommand.ExecuteAsync(null);

        vm.OnNavigatedTo(null);

        Assert.False(vm.HasError);
        Assert.Null(vm.LastFailure);
        Assert.False(vm.HasErrorAction);
    }

    [Fact]
    public async Task Coming_back_keeps_any_other_error()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Failed(RecipeGenerationFailure.Network, "Offline.")));
        await vm.GenerateCommand.ExecuteAsync(null);

        vm.OnNavigatedTo(null);

        Assert.Equal("Offline.", vm.ErrorMessage);
        Assert.Equal(RecipeGenerationFailure.Network, vm.LastFailure);
    }

    [Fact]
    public async Task Opening_a_recipe_passes_it_to_the_detail_page_and_keeps_the_results()
    {
        var navigation = new FakeNavigationService();
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette, Soup])), navigation: navigation);
        await vm.GenerateCommand.ExecuteAsync(null);
        var soup = vm.Recipes[1];

        vm.OpenRecipeCommand.Execute(soup);
        vm.OnNavigatedTo(null);

        var call = Assert.Single(navigation.Calls);
        Assert.Equal(typeof(RecipeDetailViewModel), call.ViewModelType);
        Assert.Same(soup, call.Parameter);
        Assert.Equal(2, vm.Recipes.Count);
        Assert.Same(soup, vm.Recipes[1]);
    }

    [Fact]
    public async Task The_empty_state_shows_only_before_anything_has_happened()
    {
        var gate = new TaskCompletionSource<RecipeGenerationResult>();
        var vm = Create(new FakeGenerationService(gate.Task));
        Assert.True(vm.ShowEmptyState);
        Assert.False(vm.HasRecipes);

        var running = vm.GenerateCommand.ExecuteAsync(null);
        Assert.False(vm.ShowEmptyState);

        gate.SetResult(RecipeGenerationResult.Succeeded([Omelette]));
        await running;

        Assert.False(vm.ShowEmptyState);
        Assert.True(vm.HasRecipes);
    }

    [Fact]
    public async Task The_empty_state_stays_away_during_an_error_and_returns_after_a_cancel()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Failed(RecipeGenerationFailure.Network, "Offline.")));
        await vm.GenerateCommand.ExecuteAsync(null);
        Assert.False(vm.ShowEmptyState);

        var cancelled = Create(new FakeGenerationService(new TaskCompletionSource<RecipeGenerationResult>().Task));
        var running = cancelled.GenerateCommand.ExecuteAsync(null);
        cancelled.GenerateCancelCommand.Execute(null);
        await running;
        Assert.True(cancelled.ShowEmptyState);
    }

    [Fact]
    public async Task Results_arriving_and_clearing_are_announced_to_the_page()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.GenerateCommand.ExecuteAsync(null);

        Assert.Contains(nameof(vm.HasRecipes), raised);
        Assert.Contains(nameof(vm.ShowEmptyState), raised);
    }

    [Fact]
    public void The_meal_types_list_every_option()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));

        Assert.Equal(Enum.GetValues<MealType>(), vm.MealTypes);
    }

    [Fact]
    public void The_dietary_preferences_list_every_option()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));

        Assert.Equal(Enum.GetValues<DietaryPreference>(), vm.DietaryPreferences);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(2.4, 2)]
    [InlineData(2.6, 3)]
    [InlineData(double.NaN, null)]
    [InlineData(0, null)]
    [InlineData(-3, null)]
    [InlineData(1e300, null)]
    public void The_optional_boxes_turn_what_was_entered_into_a_whole_number_or_nothing(double entered, int? expected)
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));

        vm.ServingsInput = entered;
        vm.MaxTotalTimeInput = entered;

        Assert.Equal(expected, vm.Servings);
        Assert.Equal(expected, vm.MaxTotalTimeMinutes);
    }

    [Fact]
    public void The_optional_boxes_start_empty_and_follow_the_values()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));
        Assert.True(double.IsNaN(vm.ServingsInput));
        Assert.True(double.IsNaN(vm.MaxTotalTimeInput));

        vm.Servings = 4;
        vm.MaxTotalTimeMinutes = 30;

        Assert.Equal(4, vm.ServingsInput);
        Assert.Equal(30, vm.MaxTotalTimeInput);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    [InlineData(4.4, 4)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(11, 10)]
    [InlineData(1e300, 10)]
    [InlineData(double.NaN, RecipeGenerationViewModel.DefaultRecipeCount)]
    public void The_recipe_count_box_stays_within_the_limits(double entered, int expected)
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));
        vm.RecipeCount = 7;

        vm.RecipeCountInput = entered;

        Assert.Equal(expected, vm.RecipeCount);
        Assert.Equal(expected, vm.RecipeCountInput);
    }

    [Fact]
    public void A_box_showing_something_else_is_told_to_correct_itself_even_when_the_value_is_unchanged()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));
        vm.Servings = 3;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.ServingsInput = 3.2;

        Assert.Equal(3, vm.Servings);
        Assert.Contains(nameof(vm.ServingsInput), raised);
    }

    [Fact]
    public void An_empty_count_box_is_told_to_show_the_default_again_when_the_count_was_already_the_default()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.RecipeCountInput = double.NaN;

        Assert.Contains(nameof(vm.RecipeCountInput), raised);
    }

    [Fact]
    public void A_box_already_matching_the_value_raises_nothing_so_the_two_way_binding_can_settle()
    {
        var vm = Create(new FakeGenerationService(RecipeGenerationResult.Succeeded([Omelette])));
        vm.Servings = 3;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.ServingsInput = 3;
        vm.MaxTotalTimeInput = double.NaN;
        vm.RecipeCountInput = RecipeGenerationViewModel.DefaultRecipeCount;

        Assert.Empty(raised);
    }

    private sealed class FakeGenerationService(Task<RecipeGenerationResult> next) : IRecipeGenerationService
    {
        public FakeGenerationService(RecipeGenerationResult result) : this(Task.FromResult(result)) { }

        public Task<RecipeGenerationResult> Next { get; set; } = next;
        public RecipeGenerationRequest? LastRequest { get; private set; }

        public Task<RecipeGenerationResult> GenerateAsync(RecipeGenerationRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return Next.WaitAsync(cancellationToken);
        }
    }

    private sealed class FakeSnapshotBuilder : IPantrySnapshotBuilder
    {
        private readonly IReadOnlyList<PantrySnapshotItem>? _items;
        private readonly Exception? _error;

        public FakeSnapshotBuilder(IReadOnlyList<PantrySnapshotItem> items) => _items = items;
        public FakeSnapshotBuilder(Exception error) => _error = error;

        public Task<IReadOnlyList<PantrySnapshotItem>> BuildAsync(CancellationToken cancellationToken = default)
            => _error is null ? Task.FromResult(_items!) : Task.FromException<IReadOnlyList<PantrySnapshotItem>>(_error);
    }
}
