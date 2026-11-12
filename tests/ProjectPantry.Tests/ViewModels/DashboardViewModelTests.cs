// tests/ProjectPantry.Tests/ViewModels/DashboardViewModelTests.cs
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;

namespace ProjectPantry.Tests.ViewModels;

/// <summary>
/// Constructed directly with a fake, never through the DI container, per CONTRIBUTING.
/// These run on any OS — that is the whole reason DashboardViewModel lives in Core.
/// </summary>
public class DashboardViewModelTests
{
    // ---- Fake -------------------------------------------------------------
    // Hand-rolled rather than a mocking library: the interface is tiny and a fake
    // with a recorded call list reads better in a failure message than a mock
    // verification error.
    private sealed class FakeNavigationService : INavigationService
    {
        public List<(Type ViewModelType, object? Parameter)> Calls { get; } = new();

        public bool CanGoBack { get; set; }
        public Type? CurrentViewModelType { get; private set; }
        public event EventHandler<Type>? Navigated;

        public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class
            => NavigateTo(typeof(TViewModel), parameter);

        public bool NavigateTo(Type viewModelType, object? parameter = null)
        {
            Calls.Add((viewModelType, parameter));
            CurrentViewModelType = viewModelType;
            Navigated?.Invoke(this, viewModelType);
            return true;
        }

        public bool GoBack()
        {
            if (!CanGoBack) return false;
            CanGoBack = false;
            return true;
        }
    }

    private sealed class FakeInventoryRepository(IReadOnlyList<InventoryItemEntity> rows, Exception? failure = null) : IInventoryRepository
    {
        public Task<IReadOnlyList<InventoryItemEntity>> GetAllAsync(CancellationToken cancellationToken = default)
            => failure is null ? Task.FromResult(rows) : Task.FromException<IReadOnlyList<InventoryItemEntity>>(failure);

        public Task<InventoryItemEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<InventoryItemEntity>> GetByIngredientIdAsync(int ingredientId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<InventoryItemEntity>> GetExpiringAsync(DateOnly onOrBefore, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InventoryItemEntity> AddAsync(InventoryItemEntity item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateAsync(InventoryItemEntity item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static readonly DateOnly Today = new(2026, 10, 28);

    private static DashboardViewModel CreateSut(out FakeNavigationService nav)
        => CreateSut(out nav, []);

    private static DashboardViewModel CreateSut(
        out FakeNavigationService nav,
        IReadOnlyList<InventoryItemEntity> rows,
        Exception? failure = null)
    {
        nav = new FakeNavigationService();
        return new DashboardViewModel(
            nav,
            new FakeInventoryRepository(rows, failure),
            new FixedTimeProvider(new DateTimeOffset(2026, 10, 28, 12, 0, 0, TimeSpan.Zero)),
            NullLogger<DashboardViewModel>.Instance);
    }

    private static InventoryItemEntity Row(int ingredientId, double quantity, DateOnly? expires = null) => new()
    {
        IngredientId = ingredientId,
        Quantity = quantity,
        ExpirationDate = expires
    };

    // ---- Construction -----------------------------------------------------

    [Fact]
    public void Constructor_NullNavigation_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new DashboardViewModel(
            null!,
            new FakeInventoryRepository([]),
            TimeProvider.System,
            NullLogger<DashboardViewModel>.Instance));
    }

    // ---- Refresh ----------------------------------------------------------

    [Fact]
    public async Task Refresh_CountsDistinctIngredientsWithStock()
    {
        var sut = CreateSut(out _, [Row(1, 2), Row(1, 3), Row(2, 0.5), Row(3, 0)]);

        await sut.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(2, sut.TotalIngredients);
        Assert.True(sut.HasInventory);
        Assert.False(sut.IsPantryEmpty);
    }

    [Fact]
    public async Task Refresh_ExpiringSoonUsesTheRecipePromptWindow()
    {
        var lastDayInWindow = Today.AddDays(RecipePromptBuilder.ExpiringSoonDays);
        var sut = CreateSut(out _,
        [
            Row(1, 1, Today),                  // today: counted
            Row(2, 1, lastDayInWindow),        // last day of the window: counted
            Row(3, 1, lastDayInWindow.AddDays(1)),   // just outside
            Row(4, 1, Today.AddDays(-1)),      // already expired: "expired", not "use soon"
            Row(5, 1),                         // no date
            Row(6, 0, Today),                  // nothing left to use up
            Row(7, 1, Today), Row(7, 2, Today.AddDays(1)),   // two rows, one ingredient
        ]);

        await sut.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(3, sut.ItemsExpiringSoon);
    }

    [Fact]
    public async Task Refresh_OutOfStockCountsIngredientsWhoseRowsTotalZero()
    {
        var sut = CreateSut(out _, [Row(1, 0), Row(1, 0), Row(2, 0), Row(2, 1), Row(3, 4)]);

        await sut.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(1, sut.ItemsLowInStock);
    }

    [Fact]
    public async Task Refresh_EmptyInventoryShowsTheEmptyState()
    {
        var sut = CreateSut(out _, []);

        await sut.RefreshCommand.ExecuteAsync(null);

        Assert.True(sut.IsPantryEmpty);
        Assert.False(sut.HasError);
    }

    [Fact]
    public async Task Refresh_DatabaseErrorShowsAMessageInsteadOfTheEmptyState()
    {
        var sut = CreateSut(out _, [], new InvalidOperationException("SQLite Error 1: no such table: Inventory"));

        await sut.RefreshCommand.ExecuteAsync(null);

        Assert.True(sut.HasError);
        Assert.DoesNotContain("SQLite", sut.ErrorMessage);
        Assert.False(sut.IsPantryEmpty);
        Assert.False(sut.HasInventory);
        Assert.False(sut.IsBusy);
    }

    [Fact]
    public async Task Refresh_ReadsARealDatabase()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var milk = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        var eggs = await ingredients.AddAsync(new IngredientEntity { Name = "Eggs" });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 2, ExpirationDate = DateOnly.FromDateTime(DateTime.Today) });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = eggs.Id, Quantity = 0 });
        var sut = new DashboardViewModel(
            new FakeNavigationService(), inventory, TimeProvider.System, NullLogger<DashboardViewModel>.Instance);

        await sut.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(1, sut.TotalIngredients);
        Assert.Equal(1, sut.ItemsExpiringSoon);
        Assert.Equal(1, sut.ItemsLowInStock);
    }

    [Fact]
    public async Task OnNavigatedTo_LoadsTheSummary()
    {
        var sut = CreateSut(out _, [Row(1, 1)]);

        sut.OnNavigatedTo(null);
        await sut.RefreshCommand.ExecutionTask!;

        Assert.Equal(1, sut.TotalIngredients);
    }

    [Fact]
    public void NewViewModel_StartsInEmptyState()
    {
        var sut = CreateSut(out _);

        Assert.Equal(0, sut.TotalIngredients);
        Assert.Equal(0, sut.ItemsLowInStock);
        Assert.Equal(0, sut.ItemsExpiringSoon);
        Assert.True(sut.IsPantryEmpty);
        Assert.False(sut.HasInventory);
    }

    // ---- Summary properties ----------------------------------------------

    [Fact]
    public void TotalIngredients_RaisesPropertyChanged()
    {
        var sut = CreateSut(out _);
        var raised = new List<string?>();
        sut.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        sut.TotalIngredients = 12;

        Assert.Contains(nameof(DashboardViewModel.TotalIngredients), raised);
    }

    [Fact]
    public void TotalIngredients_AlsoNotifiesComputedEmptyStateProperties()
    {
        // Guards the easy-to-miss bug: IsPantryEmpty / HasInventory are plain
        // computed properties, so without the explicit OnPropertyChanged calls the
        // empty-state block never swaps out and Home looks broken after data loads.
        var sut = CreateSut(out _);
        var raised = new List<string?>();
        sut.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        sut.TotalIngredients = 3;

        Assert.Contains(nameof(DashboardViewModel.IsPantryEmpty), raised);
        Assert.Contains(nameof(DashboardViewModel.HasInventory), raised);
    }

    [Theory]
    [InlineData(0, true,  false)]
    [InlineData(1, false, true)]
    [InlineData(99, false, true)]
    public void EmptyState_TracksTotalIngredients(int total, bool expectedEmpty, bool expectedHasInventory)
    {
        var sut = CreateSut(out _);

        sut.TotalIngredients = total;

        Assert.Equal(expectedEmpty, sut.IsPantryEmpty);
        Assert.Equal(expectedHasInventory, sut.HasInventory);
    }

    [Fact]
    public void LowStockAndExpiring_AreIndependentOfEmptyState()
    {
        var sut = CreateSut(out _);

        sut.ItemsLowInStock = 4;
        sut.ItemsExpiringSoon = 2;

        Assert.Equal(4, sut.ItemsLowInStock);
        Assert.Equal(2, sut.ItemsExpiringSoon);
        Assert.True(sut.IsPantryEmpty);   // still zero ingredients tracked
    }

    // ---- Commands ---------------------------------------------------------

    [Fact]
    public void GoToPantryCommand_NavigatesToInventoryViewModel()
    {
        var sut = CreateSut(out var nav);

        sut.GoToPantryCommand.Execute(null);

        var call = Assert.Single(nav.Calls);
        Assert.Equal(typeof(InventoryViewModel), call.ViewModelType);
        Assert.Null(call.Parameter);
    }

    [Fact]
    public void GoToSettingsCommand_NavigatesToSettingsViewModel()
    {
        var sut = CreateSut(out var nav);

        sut.GoToSettingsCommand.Execute(null);

        var call = Assert.Single(nav.Calls);
        Assert.Equal(typeof(SettingsViewModel), call.ViewModelType);
    }

    [Fact]
    public void GoToRecipesCommand_NavigatesToRecipeGenerationViewModel()
    {
        var sut = CreateSut(out var nav);

        sut.GoToRecipesCommand.Execute(null);

        var call = Assert.Single(nav.Calls);
        Assert.Equal(typeof(RecipeGenerationViewModel), call.ViewModelType);
    }

    [Fact]
    public void Commands_NavigateByViewModelType_NotPageType()
    {
        // The architectural assertion: a ViewModel must never hand a Page type to
        // the navigation service. Page types live in the App project, which Core
        // cannot reference — if this ever changes shape, Core stops building on
        // Linux. Asserting the namespace catches it as a test failure first.
        var sut = CreateSut(out var nav);

        sut.GoToPantryCommand.Execute(null);
        sut.GoToSettingsCommand.Execute(null);

        Assert.All(nav.Calls, c =>
            Assert.StartsWith("ProjectPantry.Core.ViewModels", c.ViewModelType.Namespace));
    }

    [Fact]
    public void BothCommands_CanExecuteWithoutParameters()
    {
        var sut = CreateSut(out _);

        Assert.True(sut.GoToPantryCommand.CanExecute(null));
        Assert.True(sut.GoToSettingsCommand.CanExecute(null));
    }

    // ---- Navigation lifecycle --------------------------------------------

    [Fact]
    public void OnNavigatedTo_DoesNotThrowAndDoesNotNavigate()
    {
        // An accidental navigation or an unhandled exception on the refresh path
        // fails here rather than at app startup.
        var sut = CreateSut(out var nav);

        sut.OnNavigatedTo(null);
        sut.OnNavigatedTo(42);

        Assert.Empty(nav.Calls);
    }

    [Fact]
    public void ViewModel_ImplementsINavigationAware()
    {
        var sut = CreateSut(out _);
        Assert.IsAssignableFrom<INavigationAware>(sut);
    }
}
