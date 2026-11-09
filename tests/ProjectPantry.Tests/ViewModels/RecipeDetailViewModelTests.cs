using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

public sealed class RecipeDetailViewModelTests
{
    private static readonly RecipeItemViewModel Omelette = new(new RecipeDto(
        "Omelette", "", 2, 5, 10, MealType.Breakfast,
        [new RecipeIngredientDto("Eggs", 4m, "Count", true)],
        ["Cook the eggs."]));

    [Fact]
    public void OnNavigatedTo_shows_the_recipe_it_was_given()
    {
        var vm = new RecipeDetailViewModel(new FakeNavigationService());

        vm.OnNavigatedTo(Omelette);

        Assert.Same(Omelette, vm.Recipe);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a recipe")]
    public void OnNavigatedTo_with_anything_else_shows_nothing(object? parameter)
    {
        var vm = new RecipeDetailViewModel(new FakeNavigationService());
        vm.OnNavigatedTo(Omelette);

        vm.OnNavigatedTo(parameter);

        Assert.Null(vm.Recipe);
    }

    [Fact]
    public void GoBackCommand_goes_back()
    {
        var navigation = new FakeNavigationService();
        var vm = new RecipeDetailViewModel(navigation);

        vm.GoBackCommand.Execute(null);

        Assert.Equal(1, navigation.GoBackCalls);
    }
}
