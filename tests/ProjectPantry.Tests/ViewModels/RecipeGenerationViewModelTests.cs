using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Tests.ViewModels;

public sealed class RecipeGenerationViewModelTests
{
    private static readonly RecipeDto Omelette = new(
        "Omelette", "", 2, 5, 10, MealType.Breakfast,
        [new RecipeIngredientDto("Eggs", 4m, "Count", true)],
        ["Cook the eggs."]);

    private static readonly IReadOnlyList<PantrySnapshotItem> Pantry =
        [new PantrySnapshotItem("Eggs", 6m, MeasurementUnit.Count)];

    private static RecipeGenerationViewModel Create(FakeGenerationService service, IPantrySnapshotBuilder? snapshot = null)
        => new(service, snapshot ?? new FakeSnapshotBuilder(Pantry), NullLogger<RecipeGenerationViewModel>.Instance);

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
        Assert.Equal(Omelette, Assert.Single(vm.Recipes));
        Assert.False(vm.HasError);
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
