using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Shows the recipe the list page opened, which arrives as the navigation parameter.</summary>
public sealed partial class RecipeDetailViewModel : ViewModelBase, INavigationAware
{
    private readonly INavigationService _navigation;
    private readonly ISavedRecipeRepository? _savedRecipes;

    public RecipeDetailViewModel(INavigationService navigation)
        : this(navigation, null)
    {
    }

    public RecipeDetailViewModel(INavigationService navigation, ISavedRecipeRepository? savedRecipes)
    {
        _navigation = navigation;
        _savedRecipes = savedRecipes;
        Title = "Recipe";
    }

    [ObservableProperty]
    public partial RecipeItemViewModel? Recipe { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private bool isSaved;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private bool isSaving;

    [ObservableProperty]
    private string saveMessage = string.Empty;

    public bool CanSave => Recipe is not null && !IsSaved && !IsSaving && _savedRecipes is not null;

    public void OnNavigatedTo(object? parameter)
    {
        SaveMessage = string.Empty;
        IsSaving = false;
        switch (parameter)
        {
            case SavedRecipe savedRecipe:
                Recipe = new RecipeItemViewModel(savedRecipe.Recipe);
                IsSaved = true;
                break;
            case RecipeItemViewModel recipe:
                Recipe = recipe;
                IsSaved = false;
                break;
            default:
                Recipe = null;
                IsSaved = false;
                break;
        }

        OnPropertyChanged(nameof(CanSave));
    }

    [RelayCommand]
    private void GoBack() => _navigation.GoBack();

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!CanSave || Recipe is null || _savedRecipes is null)
            return;

        try
        {
            IsSaving = true;
            await _savedRecipes.SaveAsync(Recipe.Recipe);
            IsSaved = true;
            SaveMessage = "Saved to your recipes.";
        }
        catch (Exception)
        {
            SaveMessage = "This recipe could not be saved. Please try again.";
        }
        finally
        {
            IsSaving = false;
        }
    }
}
