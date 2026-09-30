using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;

namespace ProjectPantry.Tests.ViewModels;

public class EditViewModelTests
{
    [Fact]
    public async Task EditIngredient_SaveCommand_UpdatesCatalogWithoutChangingInventory()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var ingredient = await ingredients.AddAsync(new IngredientEntity { Name = "Milk", DefaultUnit = MeasurementUnit.Liter });
        var pantryItem = await inventory.AddAsync(new InventoryItemEntity
        {
            IngredientId = ingredient.Id,
            Quantity = 2,
            Unit = MeasurementUnit.Liter,
            StorageLocation = StorageLocation.Fridge
        });
        var navigation = new FakeNavigationService();
        var vm = new EditIngredientViewModel(ingredients, navigation);

        await vm.LoadAsync(ingredient.Id);
        vm.Name = "Whole milk";
        vm.Category = "Dairy";
        vm.DefaultUnit = MeasurementUnit.Milliliter;
        await vm.SaveCommand.ExecuteAsync(null);

        var updatedIngredient = await ingredients.GetByIdAsync(ingredient.Id);
        var unchangedPantryItem = await inventory.GetByIdAsync(pantryItem.Id);
        Assert.Equal("Whole milk", updatedIngredient!.Name);
        Assert.Equal("Dairy", updatedIngredient.Category);
        Assert.Equal(MeasurementUnit.Milliliter, updatedIngredient.DefaultUnit);
        Assert.Equal(2, unchangedPantryItem!.Quantity);
        Assert.Equal(MeasurementUnit.Liter, unchangedPantryItem.Unit);
        Assert.Equal(1, navigation.GoBackCount);
    }

    [Fact]
    public async Task EditIngredient_SaveCommand_RejectsNameUsedByAnotherIngredient()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var first = await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        var second = await ingredients.AddAsync(new IngredientEntity { Name = "Cream" });
        var vm = new EditIngredientViewModel(ingredients, new FakeNavigationService());

        await vm.LoadAsync(first.Id);
        vm.Name = second.Name;
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Another ingredient already uses this name.", vm.ErrorMessage);
        Assert.Equal("Milk", (await ingredients.GetByIdAsync(first.Id))!.Name);
    }

    [Fact]
    public async Task EditInventoryItem_SaveCommand_UpdatesQuantityAndPantryFields()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var ingredient = await ingredients.AddAsync(new IngredientEntity { Name = "Apples" });
        var pantryItem = await inventory.AddAsync(new InventoryItemEntity
        {
            IngredientId = ingredient.Id,
            Quantity = 3,
            Unit = MeasurementUnit.Each,
            StorageLocation = StorageLocation.Pantry,
            ExpirationDate = new DateOnly(2026, 10, 10),
            PurchaseDate = new DateOnly(2026, 9, 20)
        });
        var navigation = new FakeNavigationService();
        var vm = new EditInventoryItemViewModel(inventory, navigation);

        await vm.LoadAsync(pantryItem.Id);
        Assert.True(vm.HasExpirationDate);
        Assert.True(vm.HasPurchaseDate);
        Assert.Equal(new DateOnly(2026, 10, 10), DateOnly.FromDateTime(vm.ExpirationDate!.Value.DateTime));
        Assert.Equal(new DateOnly(2026, 9, 20), DateOnly.FromDateTime(vm.PurchaseDate!.Value.DateTime));
        vm.Quantity = 1.5;
        vm.Unit = MeasurementUnit.Kilogram;
        vm.StorageLocation = StorageLocation.Fridge;
        vm.Store = "  Market  ";
        vm.HasExpirationDate = false;
        vm.HasPurchaseDate = true;
        vm.PurchaseDate = new DateTimeOffset(2026, 9, 25, 0, 0, 0, TimeSpan.Zero);
        await vm.SaveCommand.ExecuteAsync(null);

        var updated = await inventory.GetByIdAsync(pantryItem.Id);
        Assert.Equal(1.5, updated!.Quantity);
        Assert.Equal(MeasurementUnit.Kilogram, updated.Unit);
        Assert.Equal(StorageLocation.Fridge, updated.StorageLocation);
        Assert.Equal("Market", updated.Store);
        Assert.Null(updated.ExpirationDate);
        Assert.Equal(new DateOnly(2026, 9, 25), updated.PurchaseDate);
        Assert.Equal("Apples", updated.Ingredient!.Name);
        Assert.Equal(1, navigation.GoBackCount);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task EditInventoryItem_SaveCommand_CannotExecuteForInvalidQuantity(double quantity)
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var ingredient = await ingredients.AddAsync(new IngredientEntity { Name = "Apples" });
        var pantryItem = await inventory.AddAsync(new InventoryItemEntity { IngredientId = ingredient.Id, Quantity = 3 });
        var vm = new EditInventoryItemViewModel(inventory, new FakeNavigationService());

        await vm.LoadAsync(pantryItem.Id);
        vm.Quantity = quantity;

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal("Quantity must be a non-negative number.", vm.ValidationMessage);
    }

    [Fact]
    public async Task EditInventoryItem_SaveCommand_ReportsRowDeletedWhileFormWasOpen()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var ingredient = await ingredients.AddAsync(new IngredientEntity { Name = "Apples" });
        var pantryItem = await inventory.AddAsync(new InventoryItemEntity { IngredientId = ingredient.Id, Quantity = 3 });
        var navigation = new FakeNavigationService();
        var vm = new EditInventoryItemViewModel(inventory, navigation);

        await vm.LoadAsync(pantryItem.Id);
        await inventory.DeleteAsync(pantryItem.Id);
        vm.Quantity = 4;
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("This pantry item could not be found. It may have been deleted.", vm.ErrorMessage);
        Assert.Equal(0, navigation.GoBackCount);
    }

    [Fact]
    public async Task EditInventoryItem_SaveCommand_CannotExecute_WhenRecordDidNotLoad()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = new EditInventoryItemViewModel(
            new InventoryRepository(test.Factory),
            new FakeNavigationService());

        await vm.LoadAsync(999);

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal("This pantry item could not be found. It may have been deleted.", vm.ErrorMessage);
    }

    [Fact]
    public async Task EditIngredient_SaveCommand_CannotExecute_WhenRecordDidNotLoad()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = new EditIngredientViewModel(
            new IngredientRepository(test.Factory),
            new FakeNavigationService());

        await vm.LoadAsync(999);

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal("This ingredient could not be found. It may have been deleted.", vm.ErrorMessage);
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public bool CanGoBack => GoBackCount > 0;
        public Type? CurrentViewModelType => null;
        public event EventHandler<Type>? Navigated { add { } remove { } }
        public int GoBackCount { get; private set; }

        public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class => true;
        public bool NavigateTo(Type viewModelType, object? parameter = null) => true;
        public bool GoBack()
        {
            GoBackCount++;
            return true;
        }
    }
}