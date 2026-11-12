using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;

namespace ProjectPantry.Tests.ViewModels;

/// <summary>
/// SRCH-01..04: search, category filtering and quantity sorting on the pantry list.
/// Rows come from a real temp SQLite database so the filters run over exactly what the
/// repository returns, including the related ingredient and its category.
/// </summary>
public partial class InventoryViewModelTests
{
    [Fact]
    public async Task SearchText_FiltersByIngredientName_CaseInsensitiveAndTrimmed()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);

        vm.SearchText = "  MILK ";

        Assert.Equal(["Almond milk", "Milk"], VisibleNames(vm));
        Assert.Equal("Showing 2 of 5 pantry items", vm.ResultSummary);
    }

    [Fact]
    public async Task SearchText_WithNoMatches_ShowsNoMatchMessage_AndClearFiltersRestoresList()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);

        vm.SearchText = "caviar";

        Assert.Empty(vm.InventoryItems);
        Assert.True(vm.HasNoSearchResults);
        Assert.False(vm.IsPantryEmpty);
        Assert.Null(vm.SelectedInventoryItem);
        Assert.Equal("No pantry items match your search or filters.", vm.SelectedIngredientDetails);
        Assert.True(vm.ClearFiltersCommand.CanExecute(null));

        vm.ClearFiltersCommand.Execute(null);

        Assert.Equal(5, vm.InventoryItems.Count);
        Assert.True(vm.HasInventoryItems);
        Assert.False(vm.HasNoSearchResults);
        Assert.Equal("5 pantry items", vm.ResultSummary);
        Assert.False(vm.ClearFiltersCommand.CanExecute(null));
    }

    [Fact]
    public async Task AvailableCategories_ListsEachCategoryOnce_PlusAllAndUncategorized()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);

        // "Dairy" and "dairy" are the same free-text category.
        Assert.Equal(
            [InventoryViewModel.AllCategories, InventoryViewModel.Uncategorized, "Baking", "Dairy"],
            vm.AvailableCategories);
        Assert.Equal(InventoryViewModel.AllCategories, vm.SelectedCategory);
    }

    [Fact]
    public async Task SelectedCategory_ShowsOnlyMatchingItems_IncludingUncategorized()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);

        vm.SelectedCategory = "Dairy";
        Assert.Equal(["Butter", "Milk"], VisibleNames(vm));

        vm.SelectedCategory = InventoryViewModel.Uncategorized;
        Assert.Equal(["Almond milk"], VisibleNames(vm));
    }

    [Fact]
    public async Task SearchAndCategory_AreCombined()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);

        vm.SearchText = "milk";
        vm.SelectedCategory = "Dairy";

        Assert.Equal(["Milk"], VisibleNames(vm));
    }

    [Fact]
    public async Task SelectedCategory_Null_FallsBackToAllCategories()
    {
        // A TwoWay ComboBox binding writes null when its item list is rebuilt.
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);
        vm.SelectedCategory = "Dairy";

        vm.SelectedCategory = null;

        Assert.Equal(InventoryViewModel.AllCategories, vm.SelectedCategory);
        Assert.Equal(5, vm.InventoryItems.Count);
    }

    [Fact]
    public async Task SortByQuantity_OrdersBothDirections_AndTiesKeepNameOrder()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);

        vm.SelectedSortOption = SortOption(InventorySortOrder.QuantityAscending);
        Assert.Equal(["Butter", "Flour", "Sugar", "Milk", "Almond milk"], VisibleNames(vm));

        vm.SelectedSortOption = SortOption(InventorySortOrder.QuantityDescending);
        Assert.Equal(["Almond milk", "Milk", "Flour", "Sugar", "Butter"], VisibleNames(vm));

        vm.SelectedSortOption = SortOption(InventorySortOrder.Name);
        Assert.Equal(["Almond milk", "Butter", "Flour", "Milk", "Sugar"], VisibleNames(vm));
    }

    [Fact]
    public async Task Sort_AppliesWithinTheFilteredResults()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);

        vm.SelectedCategory = "Baking";
        vm.SelectedSortOption = SortOption(InventorySortOrder.QuantityDescending);

        Assert.Equal(["Flour", "Sugar"], VisibleNames(vm));
    }

    [Fact]
    public async Task Filtering_KeepsVisibleSelection_OtherwiseSelectsFirstMatch()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);
        vm.SelectedInventoryItem = vm.InventoryItems.Single(item => item.Ingredient!.Name == "Milk");

        vm.SearchText = "milk";
        Assert.Equal("Milk", vm.SelectedInventoryItem!.Ingredient!.Name);

        vm.SearchText = "butter";
        Assert.Equal("Butter", vm.SelectedInventoryItem!.Ingredient!.Name);
        Assert.Contains("Butter", vm.SelectedIngredientDetails);
    }

    [Fact]
    public async Task LoadAsync_KeepsActiveFilters_AndResetsCategoryThatNoLongerExists()
    {
        using var test = await TestDatabase.CreateAsync();
        var inventory = new InventoryRepository(test.Factory);
        var vm = await CreateLoadedPantryAsync(test);
        vm.SearchText = "milk";
        await vm.LoadAsync();
        Assert.Equal(["Almond milk", "Milk"], VisibleNames(vm));

        vm.SearchText = string.Empty;
        vm.SelectedCategory = "Baking";
        foreach (var item in vm.InventoryItems.ToList())
            await inventory.DeleteAsync(item.Id);
        await vm.LoadAsync();

        Assert.DoesNotContain("Baking", vm.AvailableCategories);
        Assert.Equal(InventoryViewModel.AllCategories, vm.SelectedCategory);
        Assert.Equal(3, vm.InventoryItems.Count);
    }

    [Fact]
    public async Task DeleteInventoryItemAsync_KeepsSearchApplied()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = await CreateLoadedPantryAsync(test);
        vm.SearchText = "milk";
        var milkRow = vm.InventoryItems.Single(item => item.Ingredient!.Name == "Milk");

        Assert.True(await vm.DeleteInventoryItemAsync(milkRow.Id));

        Assert.Equal(["Almond milk"], VisibleNames(vm));
        Assert.Equal("Showing 1 of 4 pantry items", vm.ResultSummary);
    }

    /// <summary>
    /// Five rows across two categories (one entered in lower case), one uncategorized, and
    /// a quantity tie between Flour and Sugar to check that sorting is stable.
    /// </summary>
    private static async Task<InventoryViewModel> CreateLoadedPantryAsync(TestDatabase test)
    {
        var ingredients = new IngredientRepository(test.Factory);
        var inventory = new InventoryRepository(test.Factory);

        async Task AddAsync(string name, string? category, double quantity)
        {
            var ingredient = await ingredients.AddAsync(new IngredientEntity { Name = name, Category = category });
            await inventory.AddAsync(new InventoryItemEntity { IngredientId = ingredient.Id, Quantity = quantity });
        }

        await AddAsync("Milk", "dairy", 4);
        await AddAsync("Butter", "Dairy", 1);
        await AddAsync("Flour", "Baking", 2);
        await AddAsync("Sugar", "Baking", 2);
        await AddAsync("Almond milk", null, 6);

        var vm = new InventoryViewModel(inventory, new FakeNavigationService());
        await vm.LoadAsync();
        return vm;
    }

    private static InventorySortOption SortOption(InventorySortOrder order)
        => InventorySortOption.All.Single(option => option.Order == order);

    private static string[] VisibleNames(InventoryViewModel vm)
        => vm.InventoryItems.Select(item => item.Ingredient!.Name).ToArray();
}
