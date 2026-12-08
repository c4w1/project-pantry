using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;

namespace ProjectPantry.Tests.ViewModels;

public partial class InventoryViewModelTests
{
    [Fact]
    public void AddIngredientCommand_NavigatesToAddIngredientViewModel()
    {
        // The fake repository keeps this test focused on navigation, not persistence.
        var navigation = new FakeNavigationService();
        var vm = new InventoryViewModel(new FakeInventoryRepository(), navigation);

        vm.AddIngredientCommand.Execute(null);

        Assert.Equal(typeof(AddIngredientViewModel), navigation.LastRequestedType);
    }

    [Fact]
    public async Task LoadAsync_LoadsRowsFromDatabase_AndShowsSelectedDetail()
    {
        // This is the real persistence path: load the database and verify a saved item appears in the pantry.
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var milk = await ingredients.AddAsync(new IngredientEntity { Name = "Milk", DefaultUnit = MeasurementUnit.Liter });
        await inventory.AddAsync(new InventoryItemEntity
        {
            IngredientId = milk.Id,
            Quantity = 2,
            Unit = MeasurementUnit.Liter,
            ExpirationDate = new DateOnly(2026, 10, 5),
            Store = "Kroger",
            StorageLocation = StorageLocation.Fridge
        });

        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();

        Assert.Single(vm.InventoryItems);
        Assert.True(vm.HasInventoryItems);
        Assert.False(vm.IsPantryEmpty);
        Assert.Equal("Milk", vm.SelectedInventoryItem?.Ingredient?.Name);
        Assert.Contains("Milk", vm.SelectedIngredientDetails);
        Assert.Contains("2", vm.SelectedIngredientDetails);
    }

    [Fact]
    public async Task LoadAsync_GroupsSameIngredientAndUnit_AndShowsTheirCombinedTotal()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var milk = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        // Two cartons that expire on different days are separate entries in one group. Rows that
        // match in every respect, expiration date included, are merged when the pantry is read.
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 1.5, Unit = MeasurementUnit.Liter, ExpirationDate = new DateOnly(2026, 12, 1) });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 2, Unit = MeasurementUnit.Liter, ExpirationDate = new DateOnly(2026, 12, 8) });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 1, Unit = MeasurementUnit.Gallon });

        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();

        Assert.Equal(2, vm.InventoryGroups.Count);
        var literGroup = vm.InventoryGroups.Single(group => group.Unit == MeasurementUnit.Liter);
        Assert.Equal("Milk", literGroup.IngredientName);
        Assert.Equal(3.5, literGroup.TotalQuantity);
        Assert.Equal("3.5 Liter", literGroup.TotalQuantityText);
        Assert.Equal(2, literGroup.Entries.Count);
        Assert.Contains("Total: 3.5 Liter", vm.SelectedGroupDetails);
        Assert.Equal("2 pantry items", vm.ResultSummary);

        vm.SelectedSortOption = InventorySortOption.All.Single(option => option.Order == InventorySortOrder.QuantityAscending);
        Assert.Equal(MeasurementUnit.Gallon, vm.InventoryGroups[0].Unit);
        vm.SelectedSortOption = InventorySortOption.All.Single(option => option.Order == InventorySortOrder.QuantityDescending);
        Assert.Equal(MeasurementUnit.Liter, vm.InventoryGroups[0].Unit);
    }

    [Fact]
    public async Task SelectingBatchWithinGroupKeepsEditAndDeleteTargetSpecific()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var milk = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 1, Unit = MeasurementUnit.Liter, ExpirationDate = new DateOnly(2026, 12, 1) });
        var second = await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 2, Unit = MeasurementUnit.Liter, ExpirationDate = new DateOnly(2026, 12, 8) });
        var navigation = new FakeNavigationService();
        var vm = new InventoryViewModel(inventory, navigation);
        await vm.LoadAsync();

        vm.SelectedInventoryItem = vm.SelectedInventoryGroup!.Entries.Single(item => item.Id == second.Id);
        vm.EditInventoryItemCommand.Execute(null);

        Assert.Equal(typeof(EditInventoryItemViewModel), navigation.LastRequestedType);
        Assert.Equal(second.Id, navigation.LastParameter);
    }

    [Fact]
    public async Task LoadAsync_WhenPantryIsEmpty_ShowsHelpfulEmptyState()
    {
        var vm = new InventoryViewModel(new FakeInventoryRepository(), new FakeNavigationService());

        await vm.LoadAsync();

        Assert.Equal("Your pantry is empty. Use Add Ingredient to get started.", vm.SelectedIngredientDetails);
        Assert.False(vm.HasSelectedInventoryItem);
        Assert.True(vm.IsPantryEmpty);
        Assert.False(vm.HasInventoryItems);
    }

    [Fact]
    public async Task ChangingSelection_UpdatesSelectedIngredientDetails()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var eggs = await ingredients.AddAsync(new IngredientEntity { Name = "Eggs", DefaultUnit = MeasurementUnit.Count });
        var milk = await ingredients.AddAsync(new IngredientEntity { Name = "Milk", DefaultUnit = MeasurementUnit.Liter });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = eggs.Id, Quantity = 12, Unit = MeasurementUnit.Count });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 2, Unit = MeasurementUnit.Liter });

        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();
        Assert.Contains("Eggs", vm.SelectedIngredientDetails);

        vm.SelectedInventoryItem = vm.InventoryItems.Single(item => item.IngredientId == milk.Id);

        Assert.Contains("Milk", vm.SelectedIngredientDetails);
        Assert.Contains("Quantity: 2", vm.SelectedIngredientDetails);
        Assert.DoesNotContain("Eggs", vm.SelectedIngredientDetails);
    }

    [Fact]
    public async Task ClearingDetailsSelection_RestoresSelectedGroupEntryAndActions()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var milk = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 2 });
        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();

        // Simulates the TwoWay ListView selection being reset while returning to the cached page.
        vm.SelectedInventoryItem = null;

        Assert.NotNull(vm.SelectedInventoryItem);
        Assert.Equal(milk.Id, vm.SelectedInventoryItem!.IngredientId);
        Assert.True(vm.EditIngredientCommand.CanExecute(null));
        Assert.True(vm.EditInventoryItemCommand.CanExecute(null));
        Assert.True(vm.HasSelectedInventoryItem);
    }

    [Fact]
    public async Task EditCommands_NavigateToTheMatchingEditorWithSelectedRecordId()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var ingredient = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        var item = await inventory.AddAsync(new InventoryItemEntity { IngredientId = ingredient.Id });
        var navigation = new FakeNavigationService();
        var vm = new InventoryViewModel(inventory, navigation);
        await vm.LoadAsync();

        vm.EditIngredientCommand.Execute(null);
        Assert.Equal(typeof(EditIngredientViewModel), navigation.LastRequestedType);
        Assert.Equal(ingredient.Id, navigation.LastParameter);

        vm.EditInventoryItemCommand.Execute(null);
        Assert.Equal(typeof(EditInventoryItemViewModel), navigation.LastRequestedType);
        Assert.Equal(item.Id, navigation.LastParameter);
    }

    [Fact]
    public async Task DeleteInventoryItemAsync_RemovesOnlyPantryRow_AndSelectsRemainingItem()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var milk = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        var eggs = await ingredients.AddAsync(new IngredientEntity { Name = "Eggs" });
        var milkRow = await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 1 });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = eggs.Id, Quantity = 12 });
        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();
        var inventoryVisibilityNotifications = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InventoryViewModel.HasInventoryItems))
                inventoryVisibilityNotifications.Add(vm.HasInventoryItems);
        };

        var deleted = await vm.DeleteInventoryItemAsync(milkRow.Id);

        Assert.True(deleted);
        Assert.Null(await inventory.GetByIdAsync(milkRow.Id));
        Assert.NotNull(await ingredients.GetByIdAsync(milk.Id));
        Assert.Single(vm.InventoryItems);
        Assert.Equal("Eggs", vm.SelectedInventoryItem!.Ingredient!.Name);
        Assert.False(inventoryVisibilityNotifications[0]);
        Assert.True(inventoryVisibilityNotifications[^1]);
    }

    [Fact]
    public async Task DeleteInventoryItemAsync_ReportsRowAlreadyRemoved_AndRefreshesList()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var ingredient = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        var item = await inventory.AddAsync(new InventoryItemEntity { IngredientId = ingredient.Id });
        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();
        await inventory.DeleteAsync(item.Id);

        var deleted = await vm.DeleteInventoryItemAsync(item.Id);

        Assert.False(deleted);
        Assert.Empty(vm.InventoryItems);
        Assert.Null(vm.SelectedInventoryItem);
        Assert.Equal("This pantry item was already removed.", vm.ErrorMessage);
    }

    [Fact]
    public async Task LoadAsync_ResetsSelection_WhenPreviouslySelectedItemIsNoLongerInTheList()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var first = await ingredients.AddAsync(new IngredientEntity { Name = "Milk", DefaultUnit = MeasurementUnit.Liter });
        var second = await ingredients.AddAsync(new IngredientEntity { Name = "Eggs", DefaultUnit = MeasurementUnit.Count });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = first.Id, Quantity = 1, Unit = MeasurementUnit.Liter });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = second.Id, Quantity = 2, Unit = MeasurementUnit.Count });

        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();
        vm.SelectedInventoryItem = vm.InventoryItems[1];

        await inventory.DeleteAsync(first.Id);
        await vm.LoadAsync();

        Assert.NotNull(vm.SelectedInventoryItem);
        Assert.Equal("Eggs", vm.SelectedInventoryItem!.Ingredient!.Name);
    }

    [Fact]
    public async Task LoadAsync_PreservesSelectedRowAndRefreshesItsEditedIngredientDetails()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var milk = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        var eggs = await ingredients.AddAsync(new IngredientEntity { Name = "Eggs" });
        await inventory.AddAsync(new InventoryItemEntity { IngredientId = milk.Id, Quantity = 2 });
        var eggsRow = await inventory.AddAsync(new InventoryItemEntity { IngredientId = eggs.Id, Quantity = 12 });
        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();
        vm.SelectedInventoryItem = vm.InventoryItems.Single(item => item.Id == eggsRow.Id);

        eggs.Name = "Large eggs";
        await ingredients.UpdateAsync(eggs);
        await vm.LoadAsync();

        Assert.Equal(eggsRow.Id, vm.SelectedInventoryItem!.Id);
        Assert.Contains("Large eggs", vm.SelectedIngredientDetails);
        Assert.Contains("Quantity: 12", vm.SelectedIngredientDetails);
    }

    /// <summary>
    /// Lightweight stub: the view model only cares that a destination was requested,
    /// not whether the app frame actually executed the navigation.
    /// </summary>
    private sealed class FakeNavigationService : INavigationService
    {
        public bool CanGoBack => false;

        public Type? CurrentViewModelType => null;

        public event EventHandler<Type>? Navigated;

        public Type? LastRequestedType { get; private set; }
        public object? LastParameter { get; private set; }

        public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class
        {
            LastRequestedType = typeof(TViewModel);
            LastParameter = parameter;
            Navigated?.Invoke(this, typeof(TViewModel));
            return true;
        }

        public bool NavigateTo(Type viewModelType, object? parameter = null)
        {
            LastRequestedType = viewModelType;
            LastParameter = parameter;
            Navigated?.Invoke(this, viewModelType);
            return true;
        }

        public bool GoBack() => false;
    }

    /// <summary>
    /// Empty repository used for navigation tests where the database output is irrelevant.
    /// The real data path is covered by the load test above using a temp SQLite database.
    /// </summary>
    private sealed class FakeInventoryRepository : IInventoryRepository
    {
        public Task<IReadOnlyList<InventoryItemEntity>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<InventoryItemEntity>>([]);

        public Task<InventoryItemEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
            => Task.FromResult<InventoryItemEntity?>(null);

        public Task<IReadOnlyList<InventoryItemEntity>> GetByIngredientIdAsync(int ingredientId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<InventoryItemEntity>>([]);

        public Task<IReadOnlyList<InventoryItemEntity>> GetExpiringAsync(DateOnly onOrBefore, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<InventoryItemEntity>>([]);

        public Task<InventoryItemEntity> AddAsync(InventoryItemEntity item, CancellationToken cancellationToken = default)
            => Task.FromResult(item);

        public Task UpdateAsync(InventoryItemEntity item, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }
}
