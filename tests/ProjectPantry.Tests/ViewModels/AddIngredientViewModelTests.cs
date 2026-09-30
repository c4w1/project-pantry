using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;

namespace ProjectPantry.Tests.ViewModels;

public class AddIngredientViewModelTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SaveCommand_CannotExecute_WhenNameIsBlank(string name)
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = new AddIngredientViewModel(
            new IngredientRepository(test.Factory),
            new InventoryRepository(test.Factory))
        { Name = name };

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal("Ingredient name is required.", vm.ValidationMessage);
    }

    [Fact]
    public async Task SaveCommand_PersistsTrimmedIngredient_AndCreatesInventoryRow()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredientRepository = new IngredientRepository(test.Factory);
        var inventoryRepository = new InventoryRepository(test.Factory);
        var vm = new AddIngredientViewModel(ingredientRepository, inventoryRepository)
        {
            Name = "  Brown rice ",
            Category = " Grains ",
            DefaultUnit = MeasurementUnit.Kilogram
        };

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        Assert.Empty(vm.ErrorMessage);
        var saved = Assert.IsType<IngredientEntity>(await ingredientRepository.GetByNameAsync("Brown rice"));
        Assert.Equal("Grains", saved.Category);
        Assert.Equal(MeasurementUnit.Kilogram, saved.DefaultUnit);

        var inventoryRows = await inventoryRepository.GetByIngredientIdAsync(saved.Id);
        var row = Assert.Single(inventoryRows);
        Assert.Equal(0, row.Quantity);
        Assert.Equal(MeasurementUnit.Kilogram, row.Unit);
    }

    [Fact]
    public async Task SaveCommand_DoesNotLeavePageImmediately_AfterSuccessfulSave()
    {
        using var test = await TestDatabase.CreateAsync();
        var navigation = new FakeNavigationService();
        var ingredientRepository = new IngredientRepository(test.Factory);
        var inventoryRepository = new InventoryRepository(test.Factory);
        var vm = new AddIngredientViewModel(ingredientRepository, inventoryRepository, navigation)
        {
            Name = "Spinach",
            DefaultUnit = MeasurementUnit.Count
        };

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        Assert.Null(navigation.LastRequestedType);
    }

    [Fact]
    public async Task SaveCommand_ReportsDuplicateName()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new IngredientRepository(test.Factory);
        var inventoryRepository = new InventoryRepository(test.Factory);
        var existing = await repository.AddAsync(new IngredientEntity { Name = "Milk" });
        await inventoryRepository.AddAsync(new InventoryItemEntity
        {
            IngredientId = existing.Id,
            Quantity = 0,
            Unit = MeasurementUnit.Count,
            StorageLocation = StorageLocation.Pantry
        });
        var vm = new AddIngredientViewModel(repository, inventoryRepository) { Name = " milk " };

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsSaved);
        Assert.Equal("An ingredient with this name already exists.", vm.ErrorMessage);
    }

    [Fact]
    public async Task SaveCommand_CreatesMissingInventoryRow_WhenIngredientAlreadyExists()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredientRepository = new IngredientRepository(test.Factory);
        var inventoryRepository = new InventoryRepository(test.Factory);
        var existing = await ingredientRepository.AddAsync(new IngredientEntity
        {
            Name = "Spinach",
            DefaultUnit = MeasurementUnit.Count
        });

        var vm = new AddIngredientViewModel(ingredientRepository, inventoryRepository)
        {
            Name = "spinach",
            DefaultUnit = MeasurementUnit.Count
        };

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        var rows = await inventoryRepository.GetByIngredientIdAsync(existing.Id);
        var row = Assert.Single(rows);
        Assert.Equal(0, row.Quantity);
        Assert.Equal(MeasurementUnit.Count, row.Unit);
    }

    [Fact]
    public async Task SaveCommand_StoresEmptyCategoryAsNull()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new IngredientRepository(test.Factory);
        var inventoryRepository = new InventoryRepository(test.Factory);
        var vm = new AddIngredientViewModel(repository, inventoryRepository)
        {
            Name = "Salt",
            Category = "   "
        };

        await vm.SaveCommand.ExecuteAsync(null);

        var saved = await repository.GetByNameAsync("Salt");
        Assert.NotNull(saved);
        Assert.Null(saved.Category);
    }

    private sealed class FakeNavigationService : ProjectPantry.Core.Services.INavigationService
    {
        public bool CanGoBack => false;
        public Type? CurrentViewModelType => null;
        public event EventHandler<Type>? Navigated;
        public Type? LastRequestedType { get; private set; }

        public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class
        {
            LastRequestedType = typeof(TViewModel);
            Navigated?.Invoke(this, typeof(TViewModel));
            return true;
        }

        public bool NavigateTo(Type viewModelType, object? parameter = null)
        {
            LastRequestedType = viewModelType;
            Navigated?.Invoke(this, viewModelType);
            return true;
        }

        public bool GoBack()
        {
            LastRequestedType = typeof(object);
            return true;
        }
    }
}