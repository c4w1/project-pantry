using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Shows the recipe the list page opened, which arrives as the navigation parameter.</summary>
public sealed partial class RecipeDetailViewModel : ViewModelBase, INavigationAware
{
    private readonly INavigationService _navigation;

    public RecipeDetailViewModel(INavigationService navigation)
    {
        _navigation = navigation;
        Title = "Recipe";
    }

    [ObservableProperty]
    public partial RecipeItemViewModel? Recipe { get; set; }

    public void OnNavigatedTo(object? parameter) => Recipe = parameter as RecipeItemViewModel;

    [RelayCommand]
    private void GoBack() => _navigation.GoBack();
}
