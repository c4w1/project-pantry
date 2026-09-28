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
        var vm = new AddIngredientViewModel(new IngredientRepository(test.Factory)) { Name = name };

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal("Ingredient name is required.", vm.ValidationMessage);
    }

    [Fact]
    public async Task SaveCommand_PersistsTrimmedIngredient()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new IngredientRepository(test.Factory);
        var vm = new AddIngredientViewModel(repository)
        {
            Name = "  Brown rice ",
            Category = " Grains ",
            DefaultUnit = MeasurementUnit.Kilogram
        };

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        Assert.Empty(vm.ErrorMessage);
        var saved = Assert.IsType<IngredientEntity>(await repository.GetByNameAsync("Brown rice"));
        Assert.Equal("Grains", saved.Category);
        Assert.Equal(MeasurementUnit.Kilogram, saved.DefaultUnit);
    }

    [Fact]
    public async Task SaveCommand_ReportsDuplicateName()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new IngredientRepository(test.Factory);
        await repository.AddAsync(new IngredientEntity { Name = "Milk" });
        var vm = new AddIngredientViewModel(repository) { Name = " milk " };

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsSaved);
        Assert.Equal("An ingredient with this name already exists.", vm.ErrorMessage);
    }

    [Fact]
    public async Task SaveCommand_StoresEmptyCategoryAsNull()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new IngredientRepository(test.Factory);
        var vm = new AddIngredientViewModel(repository)
        {
            Name = "Salt",
            Category = "   "
        };

        await vm.SaveCommand.ExecuteAsync(null);

        var saved = await repository.GetByNameAsync("Salt");
        Assert.NotNull(saved);
        Assert.Null(saved.Category);
    }
}