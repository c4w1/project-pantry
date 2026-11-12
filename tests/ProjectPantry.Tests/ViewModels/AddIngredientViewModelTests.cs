using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;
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
            DefaultUnit = MeasurementUnit.Kilogram,
            Quantity = 2.5
        };
        await vm.CheckExistingIngredientAsync();

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        Assert.Empty(vm.ErrorMessage);
        var saved = Assert.IsType<IngredientEntity>(await ingredientRepository.GetByNameAsync("Brown rice"));
        Assert.Equal("Grains", saved.Category);
        Assert.Equal(MeasurementUnit.Kilogram, saved.DefaultUnit);

        var inventoryRows = await inventoryRepository.GetByIngredientIdAsync(saved.Id);
        var row = Assert.Single(inventoryRows);
        Assert.Equal(2.5, row.Quantity);
        Assert.Equal(MeasurementUnit.Kilogram, row.Unit);
    }

    [Fact]
    public async Task SaveCommand_SavesTheFirstPantryEntryDetailsForANewIngredient()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        var vm = new AddIngredientViewModel(ingredients, inventory)
        {
            Name = "Yogurt",
            DefaultUnit = MeasurementUnit.Ounce,
            Quantity = 32,
            StorageLocation = StorageLocation.Fridge,
            Store = "  Market  ",
            HasPurchaseDate = true,
            PurchaseDate = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero),
            HasExpirationDate = true,
            ExpirationDate = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero)
        };
        await vm.CheckExistingIngredientAsync();

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        var ingredient = await ingredients.GetByNameAsync("Yogurt");
        var row = Assert.Single(await inventory.GetByIngredientIdAsync(ingredient!.Id));
        Assert.Equal(32, row.Quantity);
        Assert.Equal(MeasurementUnit.Ounce, row.Unit);
        Assert.Equal(StorageLocation.Fridge, row.StorageLocation);
        Assert.Equal("Market", row.Store);
        Assert.Equal(new DateOnly(2026, 10, 1), row.PurchaseDate);
        Assert.Equal(new DateOnly(2026, 10, 20), row.ExpirationDate);
    }

    [Fact]
    public async Task SaveCommand_NewIngredientAppearsInTheRecipePantrySnapshot()
    {
        using var test = await TestDatabase.CreateAsync();
        var inventory = new InventoryRepository(test.Factory);
        var vm = new AddIngredientViewModel(new IngredientRepository(test.Factory), inventory)
        {
            Name = "Spinach",
            DefaultUnit = MeasurementUnit.Ounce,
            Quantity = 6
        };
        await vm.CheckExistingIngredientAsync();

        await vm.SaveCommand.ExecuteAsync(null);

        var snapshot = await new PantrySnapshotBuilder(inventory).BuildAsync();
        Assert.Equal("Spinach", Assert.Single(snapshot).Name);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task SaveCommand_CannotExecute_WhenQuantityIsNotAboveZero(double quantity)
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = new AddIngredientViewModel(new IngredientRepository(test.Factory), new InventoryRepository(test.Factory))
        {
            Name = "Spinach",
            Quantity = quantity
        };
        await vm.CheckExistingIngredientAsync();

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal("Quantity must be greater than zero.", vm.ValidationMessage);
    }

    [Fact]
    public async Task SaveCommand_CannotExecute_WhenPurchaseDateIsAfterExpiration()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = new AddIngredientViewModel(new IngredientRepository(test.Factory), new InventoryRepository(test.Factory))
        {
            Name = "Spinach",
            Quantity = 1
        };
        await vm.CheckExistingIngredientAsync();
        vm.HasPurchaseDate = true;
        vm.HasExpirationDate = true;
        vm.PurchaseDate = new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero);
        vm.ExpirationDate = new DateTimeOffset(2026, 10, 9, 0, 0, 0, TimeSpan.Zero);

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal("Purchase date cannot be after the expiration date.", vm.ValidationMessage);
    }

    [Fact]
    public async Task SaveCommand_RechecksWhenQuantityChanges()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = new AddIngredientViewModel(new IngredientRepository(test.Factory), new InventoryRepository(test.Factory))
        {
            Name = "Spinach"
        };
        await vm.CheckExistingIngredientAsync();
        var canExecuteChanged = 0;
        vm.SaveCommand.CanExecuteChanged += (_, _) => canExecuteChanged++;

        vm.Quantity = 1;

        Assert.True(canExecuteChanged > 0);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task SaveCommand_LeavesNoOrphanIngredient_WhenTheFirstPantryEntryFails()
    {
        using var test = await TestDatabase.CreateAsync();
        await using (var db = test.Factory.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER FailInventoryInsert BEFORE INSERT ON Inventory BEGIN SELECT RAISE(ABORT, 'simulated failure'); END;");
        }

        var ingredients = new IngredientRepository(test.Factory);
        var vm = new AddIngredientViewModel(ingredients, new InventoryRepository(test.Factory))
        {
            Name = "Spinach",
            Quantity = 1
        };
        await vm.CheckExistingIngredientAsync();

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsSaved);
        Assert.NotEmpty(vm.ErrorMessage);
        Assert.DoesNotContain("simulated failure", vm.ErrorMessage);
        Assert.Null(await ingredients.GetByNameAsync("Spinach"));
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
            DefaultUnit = MeasurementUnit.Count,
            Quantity = 1
        };
        await vm.CheckExistingIngredientAsync();

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        Assert.Null(navigation.LastRequestedType);
    }

    [Fact]
    public async Task NameLookup_SwitchesToPantryEntryMode_WhenIngredientAlreadyExists()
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
        var vm = new AddIngredientViewModel(repository, inventoryRepository) { Name = " milk ", Quantity = 1 };

        Assert.True(vm.IsCheckingIngredient);
        await vm.CheckExistingIngredientAsync();

        Assert.False(vm.IsSaved);
        Assert.False(vm.IsCheckingIngredient);
        Assert.True(vm.IsExistingIngredient);
        Assert.Equal("Add Pantry Entry", vm.Title);
        Assert.False(vm.ShowNewIngredientFields);
        Assert.True(vm.ShowExistingPantryEntryFields);
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.True(vm.AddAnotherPantryEntryCommand.CanExecute(null));
        Assert.Empty(vm.ErrorMessage);
        Assert.True(vm.CanAddAnotherPantryEntry);
        Assert.Contains("already in your catalog", vm.ExistingIngredientMessage);
        Assert.Empty(vm.UnitChangeWarning);
        vm.Unit = MeasurementUnit.Milliliter;
        Assert.Contains("does not convert the quantity", vm.UnitChangeWarning);
        Assert.Single(await inventoryRepository.GetByIngredientIdAsync(existing.Id));
    }

    [Fact]
    public async Task NameLookup_DoesNotKeepStaleMatch_AfterNameChanges()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var vm = new AddIngredientViewModel(ingredients, new InventoryRepository(test.Factory)) { Quantity = 1 };
        await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });

        vm.Name = "Milk";
        vm.Name = "Oat milk";
        await vm.CheckExistingIngredientAsync();

        Assert.False(vm.IsExistingIngredient);
        Assert.Equal("Add Ingredient", vm.Title);
        Assert.True(vm.ShowNewIngredientFields);
        Assert.False(vm.ShowExistingPantryEntryFields);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task AddAnotherPantryEntryCommand_CreatesSecondRowWithoutDuplicatingIngredient()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredientRepository = new IngredientRepository(test.Factory);
        var inventoryRepository = new InventoryRepository(test.Factory);
        var existing = await ingredientRepository.AddAsync(new IngredientEntity
        {
            Name = "Milk",
            DefaultUnit = MeasurementUnit.Liter
        });
        var firstEntry = await inventoryRepository.AddAsync(new InventoryItemEntity
        {
            IngredientId = existing.Id,
            Quantity = 2,
            Unit = MeasurementUnit.Liter,
            StorageLocation = StorageLocation.Fridge
        });
        var vm = new AddIngredientViewModel(ingredientRepository, inventoryRepository)
        {
            Name = "milk"
        };
        var successMessageNotified = false;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.SuccessMessage))
                successMessageNotified = true;
        };

        await vm.CheckExistingIngredientAsync();
        vm.Quantity = 1.5;
        vm.StorageLocation = StorageLocation.Freezer;
        vm.Store = "  Market  ";
        vm.HasPurchaseDate = true;
        vm.PurchaseDate = new DateTimeOffset(2026, 9, 29, 0, 0, 0, TimeSpan.Zero);
        vm.HasExpirationDate = true;
        vm.ExpirationDate = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero);
        await vm.AddAnotherPantryEntryCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        Assert.True(successMessageNotified);
        Assert.Equal("Pantry entry added.", vm.SuccessMessage);
        Assert.False(vm.AddAnotherPantryEntryCommand.CanExecute(null));
        Assert.Single(await ingredientRepository.GetAllAsync());
        var entries = await inventoryRepository.GetByIngredientIdAsync(existing.Id);
        Assert.Equal(2, entries.Count);
        var secondEntry = Assert.Single(entries, entry => entry.Id != firstEntry.Id);
        Assert.Equal(1.5, secondEntry.Quantity);
        Assert.Equal(MeasurementUnit.Liter, secondEntry.Unit);
        Assert.Equal(StorageLocation.Freezer, secondEntry.StorageLocation);
        Assert.Equal("Market", secondEntry.Store);
        Assert.Equal(new DateOnly(2026, 9, 29), secondEntry.PurchaseDate);
        Assert.Equal(new DateOnly(2026, 10, 20), secondEntry.ExpirationDate);
    }

    [Fact]
    public async Task AddPantryEntryCommand_RepairsExistingIngredientWithoutInventoryRows()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredientRepository = new IngredientRepository(test.Factory);
        var inventoryRepository = new InventoryRepository(test.Factory);
        var existing = await ingredientRepository.AddAsync(new IngredientEntity
        {
            Name = "Spinach",
            DefaultUnit = MeasurementUnit.Liter
        });

        var vm = new AddIngredientViewModel(ingredientRepository, inventoryRepository)
        {
            Name = "spinach",
            DefaultUnit = MeasurementUnit.Count,
            Quantity = 3
        };
        await vm.CheckExistingIngredientAsync();

        Assert.True(vm.IsExistingIngredient);
        await vm.AddAnotherPantryEntryCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        var rows = await inventoryRepository.GetByIngredientIdAsync(existing.Id);
        var row = Assert.Single(rows);
        Assert.Equal(3, row.Quantity);
        Assert.Equal(MeasurementUnit.Liter, row.Unit);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public async Task AddPantryEntryCommand_CannotExecute_WhenQuantityIsNotAboveZero(double quantity)
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        await ingredients.AddAsync(new IngredientEntity { Name = "Milk" });
        var vm = new AddIngredientViewModel(ingredients, new InventoryRepository(test.Factory)) { Name = "Milk", Quantity = quantity };
        await vm.CheckExistingIngredientAsync();

        Assert.True(vm.IsExistingIngredient);
        Assert.False(vm.AddAnotherPantryEntryCommand.CanExecute(null));
        Assert.Equal("Quantity must be greater than zero.", vm.ValidationMessage);
    }

    [Fact]
    public async Task AddPantryEntryCommand_CannotExecute_WhenPurchaseDateIsAfterExpiration()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);
        await ingredients.AddAsync(new IngredientEntity { Name = "Milk", DefaultUnit = MeasurementUnit.Liter });
        var vm = new AddIngredientViewModel(ingredients, inventory) { Name = "Milk", Quantity = 1 };
        await vm.CheckExistingIngredientAsync();
        vm.HasPurchaseDate = true;
        vm.HasExpirationDate = true;
        vm.PurchaseDate = new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero);
        vm.ExpirationDate = new DateTimeOffset(2026, 10, 9, 0, 0, 0, TimeSpan.Zero);

        Assert.False(vm.AddAnotherPantryEntryCommand.CanExecute(null));
        Assert.Equal("Purchase date cannot be after the expiration date.", vm.ValidationMessage);
    }

    [Fact]
    public async Task ExistingEntryDateCheckboxes_DefaultDatesOnFirstEnable_AndKeepChosenDates()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredients = new IngredientRepository(test.Factory);
        await ingredients.AddAsync(new IngredientEntity { Name = "Milk", DefaultUnit = MeasurementUnit.Liter });
        var vm = new AddIngredientViewModel(ingredients, new InventoryRepository(test.Factory)) { Name = "Milk" };
        await vm.CheckExistingIngredientAsync();

        vm.HasPurchaseDate = true;
        vm.HasExpirationDate = true;

        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(vm.PurchaseDate!.Value.DateTime));
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today.AddDays(1)), DateOnly.FromDateTime(vm.ExpirationDate!.Value.DateTime));

        vm.PurchaseDate = new DateTimeOffset(DateTime.Today.AddDays(-2));
        vm.ExpirationDate = new DateTimeOffset(DateTime.Today.AddDays(7));
        vm.HasPurchaseDate = false;
        vm.HasExpirationDate = false;
        vm.HasPurchaseDate = true;
        vm.HasExpirationDate = true;

        Assert.Equal(DateOnly.FromDateTime(DateTime.Today.AddDays(-2)), DateOnly.FromDateTime(vm.PurchaseDate!.Value.DateTime));
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today.AddDays(7)), DateOnly.FromDateTime(vm.ExpirationDate!.Value.DateTime));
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
            Category = "   ",
            Quantity = 1
        };
        await vm.CheckExistingIngredientAsync();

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