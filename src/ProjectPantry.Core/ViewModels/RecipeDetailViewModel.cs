using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Models.Cooking;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

public sealed partial class RecipeDetailViewModel : ViewModelBase, INavigationAware
{
    private readonly INavigationService _navigation;
    private readonly ICookingStarter _cooking;
    private Guid _recipeId = Guid.NewGuid();
    private int _baseServings = 1;
    private readonly ISavedRecipeRepository? _savedRecipes;

    public RecipeDetailViewModel(
        ICookingStarter cooking,
        INavigationService navigation,
        PantryCheckViewModel pantryCheck)
    {
        _cooking = cooking;
        _navigation = navigation;
        PantryCheck = pantryCheck;
        _savedRecipes = savedRecipes;
        Title = "Recipe";
    }

    /// <summary>Read-only "what's missing from your pantry" panel. Never deducts anything.</summary>
    public PantryCheckViewModel PantryCheck { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCookingCommand))]
    [NotifyCanExecuteChangedFor(nameof(MarkAsCookedCommand))]
    public partial RecipeItemViewModel? Recipe { get; set; }

    // Replaces the direct bindings to RecipeItemViewModel so the UI updates on scale
    public ObservableCollection<string> ScaledPantryIngredients { get; } = [];
    public ObservableCollection<string> ScaledIngredientsToBuy { get; } = [];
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

    public ObservableCollection<RecipeIngredientDto> Ingredients { get; } = [];
    public ObservableCollection<string> Steps { get; } = [];

    [ObservableProperty]
    public partial int TargetServings { get; set; } = 1;

    public void OnNavigatedTo(object? parameter)
    {
        Recipe = parameter switch
        {
            RecipeItemViewModel item => item,
            RecipeDto dto => new RecipeItemViewModel(dto),
            _ => null
        };
    }

    partial void OnRecipeChanged(RecipeItemViewModel? value)
    {
        _recipeId = value?.Id ?? Guid.Empty;

        Ingredients.Clear();
        Steps.Clear();
        ScaledPantryIngredients.Clear();
        ScaledIngredientsToBuy.Clear();

        Title = value?.Title ?? "Recipe";

        if (value?.Recipe is not { } recipe)
        {
            // No recipe: clear the pantry check too.
            RefreshPantryCheck(immediate: true);
            return;
        }

        _baseServings = recipe.Servings > 0 ? recipe.Servings : 1;
        TargetServings = _baseServings;

        if (recipe.Ingredients is not null)
        {
            foreach (var ingredient in recipe.Ingredients)
            {
                Ingredients.Add(ingredient);
            }
        }

        if (recipe.Instructions is not null)
        {
            foreach (var instruction in recipe.Instructions)
            {
                Steps.Add(instruction);
            }
        }

        UpdateScaledIngredients();

        // Ingredients are loaded now, so check them against the pantry straight away.
        RefreshPantryCheck(immediate: true);
    }

    // Triggered automatically by CommunityToolkit.Mvvm when TargetServings changes
    partial void OnTargetServingsChanged(int value)
    {
        if (value > 0 && Recipe?.Recipe != null)
        {
            UpdateScaledIngredients();

            // Debounced, so spinning the servings box doesn't hit the database on every click.
            RefreshPantryCheck(immediate: false);
        }
    }

    /// <summary>
    /// Re-runs the read-only pantry comparison for the current recipe and servings. The check catches and
    /// logs its own failures, so the returned task is deliberately not observed.
    /// </summary>
    private void RefreshPantryCheck(bool immediate)
    {
        // A snapshot, so the check never sees the collection change underneath it.
        _ = PantryCheck.RefreshAsync(Ingredients.ToList(), _baseServings, TargetServings, immediate);
    }

    private void UpdateScaledIngredients()
    {
        ScaledPantryIngredients.Clear();
        ScaledIngredientsToBuy.Clear();

        var scaleFactor = (decimal)TargetServings / _baseServings;

        foreach (var ingredient in Ingredients)
        {
            var displayIngredient = ingredient;

            // Apply scaling rules: pass through null amounts; round to 3 decimal places[cite: 2]
            if (ingredient.Amount.HasValue)
            {
                var scaledAmount = Math.Round(ingredient.Amount.Value * scaleFactor, 3, MidpointRounding.AwayFromZero);
                displayIngredient = ingredient with { Amount = scaledAmount };
            }

            var text = FormatIngredient(displayIngredient);
            if (ingredient.IsFromPantry)
            {
                ScaledPantryIngredients.Add(text);
            }
            else
            {
                ScaledIngredientsToBuy.Add(text);
            }
        }
    }

    // ... Keep GoBackCommand, StartCookingCommand, and Navigation properties identical ...
    [RelayCommand]
    private void GoBack() => _navigation.GoBack();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDiscardPromptVisible))]
    public partial string DiscardPromptRecipeTitle { get; set; } = string.Empty;

    public bool IsDiscardPromptVisible => !string.IsNullOrEmpty(DiscardPromptRecipeTitle);

    private bool _pendingMarkAsCooked;

    [RelayCommand(CanExecute = nameof(CanStartCooking))]
    private void StartCooking() => Launch(markAsCooked: false, discardExisting: false);

    [RelayCommand(CanExecute = nameof(CanMarkAsCooked))]
    private void MarkAsCooked() => Launch(markAsCooked: true, discardExisting: false);

    [RelayCommand]
    private void DiscardAndStart()
    {
        var markAsCooked = _pendingMarkAsCooked;
        DiscardPromptRecipeTitle = string.Empty;
        Launch(markAsCooked, discardExisting: true);
    }

    [RelayCommand]
    private void CancelDiscard() => DiscardPromptRecipeTitle = string.Empty;

    private bool CanStartCooking() => Recipe is not null && Ingredients.Count > 0 && Steps.Count > 0;
    private bool CanMarkAsCooked() => Recipe is not null && Ingredients.Count > 0;

    private void Launch(bool markAsCooked, bool discardExisting)
    {
        ErrorMessage = string.Empty;

        if (ToDraft() is not { } draft) return;

        var result = markAsCooked
            ? _cooking.MarkAsCooked(draft, discardExisting)
            : _cooking.StartCooking(draft, discardExisting);

        switch (result.Status)
        {
            case CookingStartStatus.Started:
            case CookingStartStatus.Resumed:
                break;
            case CookingStartStatus.SessionInProgress:
                _pendingMarkAsCooked = markAsCooked;
                DiscardPromptRecipeTitle = result.BlockingRecipeTitle ?? "another recipe";
                break;
            case CookingStartStatus.InvalidRecipe:
                ErrorMessage = "This recipe is missing some information we need to start cooking.";
                break;
            case CookingStartStatus.NavigationUnavailable:
                ErrorMessage = "We couldn't open cooking mode. Please try again.";
                break;
        }
    }

    private CookingSessionDraft? ToDraft()
    {
        if (Recipe?.Recipe is not { } recipe) return null;

        return new CookingSessionDraft(
            RecipeId: _recipeId,
            RecipeTitle: recipe.Title,
            // BaseServings must be the servings the required quantities are scaled to[cite: 2, 3]
            BaseServings: TargetServings,

            Ingredients:
            [
                .. Ingredients.Select((ingredient, index) =>
                {
                    // Scale the amount for the cooking session draft identically
                    decimal? scaledAmount = ingredient.Amount.HasValue
                        ? Math.Round(ingredient.Amount.Value * ((decimal)TargetServings / _baseServings), 3, MidpointRounding.AwayFromZero)
                        : null;

                    var scaledIngredient = ingredient with { Amount = scaledAmount };

                    return new RecipeIngredientRequirement(
                        SequenceNumber: index + 1,
                        IngredientName: ingredient.Name,
                        DisplayText: FormatIngredient(scaledIngredient),
                        Quantity: scaledAmount,
                        Unit: ParseMeasurementUnit(ingredient.Unit),
                        IsOptional: false);
                })
            ],
            Steps:
            [
                .. Steps.Select((step, index) => new RecipeStep(index + 1, step))
            ]);
    }

    private static string FormatIngredient(RecipeIngredientDto ingredient)
    {
        var parts = new List<string>();

        if (ingredient.Amount is { } amount)
        {
            parts.Add(amount.ToString(CultureInfo.CurrentCulture));
        }

        if (!string.IsNullOrWhiteSpace(ingredient.Unit))
        {
            parts.Add(ingredient.Unit);
        }

        var quantityAndUnit = string.Join(" ", parts);

        var displayText = string.IsNullOrEmpty(quantityAndUnit)
            ? ingredient.Name
            : $"{quantityAndUnit} {ingredient.Name}";

        if (!string.IsNullOrWhiteSpace(ingredient.Notes))
        {
            displayText += $" ({ingredient.Notes})";
        }

        return displayText;
    }

    private static MeasurementUnit? ParseMeasurementUnit(string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit)) return null;

        if (Enum.TryParse<MeasurementUnit>(unit, ignoreCase: true, out var parsed)
            && Enum.IsDefined(typeof(MeasurementUnit), parsed))
        {
            return parsed;
        }

        return null;
    }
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
