using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Browses recipes saved on this device and reopens one in the normal detail screen.</summary>
public partial class SavedRecipesViewModel : ViewModelBase, INavigationAware
{
    private readonly ISavedRecipeRepository _savedRecipes;
    private readonly INavigationService _navigation;
    private int _loadGeneration;

    public SavedRecipesViewModel(ISavedRecipeRepository savedRecipes, INavigationService navigation)
    {
        _savedRecipes = savedRecipes ?? throw new ArgumentNullException(nameof(savedRecipes));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        Title = "Saved Recipes";
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecipes), nameof(IsEmpty))]
    private ObservableCollection<SavedRecipeItemViewModel> recipes = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(IsEmpty))]
    private string errorMessage = string.Empty;

    public bool HasRecipes => Recipes.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsEmpty => !IsBusy && !HasError && !HasRecipes;

    public void OnNavigatedTo(object? parameter) => _ = LoadAsync();

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var generation = Interlocked.Increment(ref _loadGeneration);
        IsBusy = true;
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(IsEmpty));

        try
        {
            var savedRecipes = await _savedRecipes.GetAllAsync(cancellationToken);
            if (generation != Volatile.Read(ref _loadGeneration))
                return;

            Recipes = new ObservableCollection<SavedRecipeItemViewModel>(
                savedRecipes.Select(recipe => new SavedRecipeItemViewModel(recipe)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (generation == Volatile.Read(ref _loadGeneration))
                ErrorMessage = "Saved recipes could not be loaded. Please try again.";
        }
        finally
        {
            if (generation == Volatile.Read(ref _loadGeneration))
            {
                IsBusy = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private void OpenRecipe(SavedRecipeItemViewModel recipe)
    {
        if (recipe is not null)
            _navigation.NavigateTo<RecipeDetailViewModel>(recipe.SavedRecipe);
    }
}
