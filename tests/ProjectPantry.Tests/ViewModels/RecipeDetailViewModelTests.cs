using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

public sealed class RecipeDetailViewModelTests
{
    private static readonly RecipeItemViewModel Omelette = new(new RecipeDto(
        "Omelette", "", 2, 5, 10, MealType.Breakfast,
        [],
        ["Cook the eggs."]));

    private static RecipeDetailViewModel CreateViewModel(
        INavigationService navigation)
    {
        var pantryCheck = new PantryCheckViewModel(
            availability: null!,
            logger: NullLogger<PantryCheckViewModel>.Instance);

        return new RecipeDetailViewModel(
            cooking: null!,
            navigation: navigation,
            savedRecipes: null,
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
}
