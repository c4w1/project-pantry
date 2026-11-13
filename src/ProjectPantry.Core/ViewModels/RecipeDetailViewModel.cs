using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Models.Cooking;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// Shows the recipe selected on the list page.
/// The navigation parameter is a RecipeDto.
/// </summary>
public sealed partial class RecipeDetailViewModel : ViewModelBase, INavigationAware
{
    private readonly INavigationService _navigation;
    private readonly ICookingStarter _cooking;
    private Guid _recipeId = Guid.NewGuid();

    public RecipeDetailViewModel(
        ICookingStarter cooking,
        INavigationService navigation)
    {
        _cooking = cooking;
        _navigation = navigation;
        Title = "Recipe";
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCookingCommand))]
    [NotifyCanExecuteChangedFor(nameof(MarkAsCookedCommand))]
    public partial RecipeItemViewModel? Recipe { get; set; }

    /// <summary>Ingredients supplied by the RecipeDto contract.</summary>
    public ObservableCollection<RecipeIngredientDto> Ingredients { get; } = [];

    /// <summary>Instructions supplied by the RecipeDto contract.</summary>
    public ObservableCollection<string> Steps { get; } = [];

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

        Title = value?.Title ?? "Recipe";

        if (value is null)
        {
            return;
        }

        var recipe = value.Recipe;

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
    }

    [RelayCommand]
    private void GoBack() => _navigation.GoBack();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    /// <summary>
    /// Set when a different recipe is already in progress;
    /// drives the discard prompt.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDiscardPromptVisible))]
    public partial string DiscardPromptRecipeTitle { get; set; } = string.Empty;

    public bool IsDiscardPromptVisible =>
        !string.IsNullOrEmpty(DiscardPromptRecipeTitle);

    private bool _pendingMarkAsCooked;

    [RelayCommand(CanExecute = nameof(CanStartCooking))]
    private void StartCooking() =>
        Launch(markAsCooked: false, discardExisting: false);

    [RelayCommand(CanExecute = nameof(CanMarkAsCooked))]
    private void MarkAsCooked() =>
        Launch(markAsCooked: true, discardExisting: false);

    /// <summary>The explicit "Discard and start" action.</summary>
    [RelayCommand]
    private void DiscardAndStart()
    {
        var markAsCooked = _pendingMarkAsCooked;

        DiscardPromptRecipeTitle = string.Empty;

        Launch(markAsCooked, discardExisting: true);
    }

    [RelayCommand]
    private void CancelDiscard() =>
        DiscardPromptRecipeTitle = string.Empty;

    // Cooking mode requires both ingredients and instructions.
    // Marking a recipe as cooked only requires ingredients.
    private bool CanStartCooking() =>
        Recipe is not null &&
        Ingredients.Count > 0 &&
        Steps.Count > 0;

    private bool CanMarkAsCooked() =>
        Recipe is not null &&
        Ingredients.Count > 0;

    private void Launch(bool markAsCooked, bool discardExisting)
    {
        ErrorMessage = string.Empty;

        if (ToDraft() is not { } draft)
        {
            return;
        }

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
                DiscardPromptRecipeTitle =
                    result.BlockingRecipeTitle ?? "another recipe";
                break;

            case CookingStartStatus.InvalidRecipe:
                ErrorMessage =
                    "This recipe is missing some information we need to start cooking.";
                break;

            case CookingStartStatus.NavigationUnavailable:
                ErrorMessage =
                    "We couldn't open cooking mode. Please try again.";
                break;
        }
    }

    /// <summary>
    /// Converts the recipe-generation contract into the cooking-session contract.
    /// </summary>
    private CookingSessionDraft? ToDraft()
    {
        if (Recipe?.Recipe is not { } recipe)
        {
            return null;
        }

        return new CookingSessionDraft(
            // RecipeDto does not contain a persistent recipe ID.
            RecipeId: _recipeId,

            RecipeTitle: recipe.Title,

            Ingredients:
            [
                .. Ingredients.Select((ingredient, index) =>
                    new RecipeIngredientRequirement(
                        SequenceNumber: index + 1,

                        // Preserve the contract's ingredient name.
                        // In particular, pantry names must remain exact.
                        IngredientName: ingredient.Name,

                        DisplayText: FormatIngredient(ingredient),

                        // Amount and Unit come directly from the DTO.
                        Quantity: ingredient.Amount,
                        Unit: ParseMeasurementUnit(ingredient.Unit),

                        // The RecipeDto contract has no IsOptional field.
                        IsOptional: false))
            ],

            // RecipeDto.Instructions contains strings, not RecipeInstruction objects.
            Steps:
            [
                .. Steps.Select((step, index) =>
                    new RecipeStep(index + 1, step))
            ],

            // Servings is a required positive integer in the RecipeDto contract.
            BaseServings: recipe.Servings);
    }

    /// <summary>
    /// Produces a readable ingredient description without losing
    /// nullable amounts, free-text units, or ingredient notes.
    /// </summary>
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
        if (string.IsNullOrWhiteSpace(unit))
            return null;

        if (Enum.TryParse<MeasurementUnit>(
            unit,
            ignoreCase: true,
            out var parsed)
            && Enum.IsDefined(typeof(MeasurementUnit), parsed))
        {
            return parsed;
        }

        return null;
    }
}