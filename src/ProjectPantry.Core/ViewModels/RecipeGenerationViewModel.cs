using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// AI-09: the binding surface for the recipes page. Generate builds a pantry snapshot, calls
/// <see cref="IRecipeGenerationService"/>, and exposes the outcome. No provider code lives here.
/// </summary>
public partial class RecipeGenerationViewModel : ViewModelBase, INavigationAware
{
    public const int DefaultRecipeCount = 3;

    private readonly IRecipeGenerationService _generationService;
    private readonly IPantrySnapshotBuilder _snapshotBuilder;
    private readonly INavigationService _navigation;
    private readonly ILogger<RecipeGenerationViewModel> _logger;

    public RecipeGenerationViewModel(
        IRecipeGenerationService generationService,
        IPantrySnapshotBuilder snapshotBuilder,
        INavigationService navigation,
        ILogger<RecipeGenerationViewModel> logger)
    {
        _generationService = generationService;
        _snapshotBuilder = snapshotBuilder;
        _navigation = navigation;
        _logger = logger;

        Title = "Recipes";

        Recipes.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasRecipes));
            OnPropertyChanged(nameof(ShowEmptyState));
        };
    }

    public IReadOnlyList<MealType> MealTypes { get; } = Enum.GetValues<MealType>();

    public IReadOnlyList<DietaryPreference> DietaryPreferences { get; } = Enum.GetValues<DietaryPreference>();

    /// <summary>
    /// Recipes from the last successful generation, plus any added by hand with <see cref="AddRecipe"/>.
    /// All of them are cleared when a new generation starts. Nothing here is saved.
    /// </summary>
    public ObservableCollection<RecipeItemViewModel> Recipes { get; } = [];

    public bool HasRecipes => Recipes.Count > 0;

    /// <summary>True when there's nothing to show yet: no recipes, no error and nothing running.</summary>
    public bool ShowEmptyState => !IsGenerating && !HasError && !HasRecipes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ServingsInput))]
    public partial int? Servings { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MaxTotalTimeInput))]
    public partial int? MaxTotalTimeMinutes { get; set; }

    [ObservableProperty]
    public partial MealType SelectedMealType { get; set; } = MealType.Any;

    [ObservableProperty]
    public partial DietaryPreference SelectedDietaryPreference { get; set; } = DietaryPreference.Any;

    /// <summary>Comma, semicolon, or line-separated ingredient names that must not be shown in results.</summary>
    [ObservableProperty]
    public partial string ExcludedIngredientsText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecipeCountInput))]
    public partial int RecipeCount { get; set; } = DefaultRecipeCount;

    /// <summary>The servings box. A NumberBox shows NaN as empty, which here means no preference.</summary>
    public double ServingsInput
    {
        get => Servings ?? double.NaN;
        set
        {
            Servings = ToOptionalWholeNumber(value);
            CorrectInputIfNeeded(value, ServingsInput, nameof(ServingsInput));
        }
    }

    /// <summary>The max total time box. A NumberBox shows NaN as empty, which here means no limit.</summary>
    public double MaxTotalTimeInput
    {
        get => MaxTotalTimeMinutes ?? double.NaN;
        set
        {
            MaxTotalTimeMinutes = ToOptionalWholeNumber(value);
            CorrectInputIfNeeded(value, MaxTotalTimeInput, nameof(MaxTotalTimeInput));
        }
    }

    /// <summary>The recipe count box. An empty box goes back to the default, since a count is required.</summary>
    public double RecipeCountInput
    {
        get => RecipeCount;
        set
        {
            RecipeCount = double.IsNaN(value)
                ? DefaultRecipeCount
                : (int)Math.Round(Math.Clamp(value, 1, RecipeContractValidation.MaxRecipeCount));
            CorrectInputIfNeeded(value, RecipeCountInput, nameof(RecipeCountInput));
        }
    }

    /// <summary>True while a request is in flight. Mirrors <see cref="ViewModelBase.IsBusy"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    public partial bool IsGenerating { get; set; }

    /// <summary>Why the last generation failed, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ErrorActionText))]
    [NotifyPropertyChangedFor(nameof(HasErrorAction))]
    public partial RecipeGenerationFailure? LastFailure { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    /// <summary>The label for the button that goes where the user can fix this error, or empty if nowhere can.</summary>
    public string ErrorActionText => LastFailure switch
    {
        RecipeGenerationFailure.MissingApiKey or RecipeGenerationFailure.InvalidApiKey => "Open Settings",
        RecipeGenerationFailure.NoUsablePantryData => "Open Pantry",
        _ => string.Empty
    };

    public bool HasErrorAction => ErrorActionText.Length > 0;

    partial void OnIsGeneratingChanged(bool value) => IsBusy = value;

    /// <summary>
    /// The page is cached, so it comes back showing whatever it showed before. If the user went to fix a
    /// key or pantry problem, that message may no longer be true. Recipes and other errors stay.
    /// </summary>
    public void OnNavigatedTo(object? parameter)
    {
        if (!HasErrorAction)
            return;

        LastFailure = null;
        ErrorMessage = string.Empty;
    }

    [RelayCommand]
    private void RunErrorAction()
    {
        switch (LastFailure)
        {
            case RecipeGenerationFailure.MissingApiKey or RecipeGenerationFailure.InvalidApiKey:
                _navigation.NavigateTo<SettingsViewModel>();
                break;

            case RecipeGenerationFailure.NoUsablePantryData:
                _navigation.NavigateTo<InventoryViewModel>();
                break;
        }
    }

    [RelayCommand]
    private void OpenRecipe(RecipeItemViewModel recipe) => _navigation.NavigateTo<RecipeDetailViewModel>(recipe);

    /// <summary>
    /// Adds a recipe the user typed in (the page's Add recipe dialog builds and checks it) to the top of the
    /// list, so it opens, and later starts cooking, exactly like a generated one. The collection's change
    /// handler refreshes <see cref="HasRecipes"/> and <see cref="ShowEmptyState"/>.
    /// </summary>
    public void AddRecipe(RecipeDto recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);

        Recipes.Insert(0, new RecipeItemViewModel(recipe));
    }

    /// <summary>Cancel with <c>GenerateCancelCommand</c>; a cancelled run leaves no error.</summary>
    [RelayCommand(IncludeCancelCommand = true)]
    public async Task GenerateAsync(CancellationToken cancellationToken)
    {
        if (IsGenerating)
            return;

        IsGenerating = true;
        ErrorMessage = string.Empty;
        LastFailure = null;
        Recipes.Clear();

        try
        {
            var pantry = await _snapshotBuilder.BuildAsync(cancellationToken);
            var exclusions = RecipeFilterRules.ParseExcludedIngredients(ExcludedIngredientsText);
            var request = new RecipeGenerationRequest(
                pantry,
                new RecipeGenerationOptions(
                    Servings,
                    MaxTotalTimeMinutes,
                    SelectedMealType,
                    RecipeCount,
                    SelectedDietaryPreference,
                    exclusions.Count == 0 ? null : exclusions));

            var result = await _generationService.GenerateAsync(request, cancellationToken);

            if (result.Success)
            {
                foreach (var recipe in result.Recipes)
                    Recipes.Add(new RecipeItemViewModel(recipe));
            }
            else
            {
                LastFailure = result.Failure;
                ErrorMessage = result.Message ?? "Recipe generation failed. Try again.";
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The user cancelled; nothing to report.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Recipe generation failed unexpectedly");
            ErrorMessage = "Something went wrong while generating recipes. Try again.";
        }
        finally
        {
            IsGenerating = false;
        }
    }

    private static int? ToOptionalWholeNumber(double value)
    {
        if (double.IsNaN(value))
            return null;

        var whole = Math.Round(value);
        return whole is >= 1 and <= int.MaxValue ? (int)whole : null;
    }

    /// <summary>
    /// A box showing 3.2 or a blank count holds something other than the value kept here, and if that value
    /// didn't change nothing else tells the box. Double.Equals treats NaN as equal to itself, so an empty
    /// box stays quiet and the two-way binding can't loop.
    /// </summary>
    private void CorrectInputIfNeeded(double entered, double current, string propertyName)
    {
        if (!entered.Equals(current))
            OnPropertyChanged(propertyName);
    }
}
