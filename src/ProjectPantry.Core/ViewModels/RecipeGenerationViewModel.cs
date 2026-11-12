using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// AI-09: the binding surface for the recipe pages. Generate builds a pantry snapshot, calls
/// <see cref="IRecipeGenerationService"/>, and exposes the outcome. No provider code lives here; the
/// pages themselves belong to the recipe-pages work.
/// </summary>
public partial class RecipeGenerationViewModel : ViewModelBase
{
    private readonly IRecipeGenerationService _generationService;
    private readonly IPantrySnapshotBuilder _snapshotBuilder;
    private readonly ILogger<RecipeGenerationViewModel> _logger;

    public RecipeGenerationViewModel(
        IRecipeGenerationService generationService,
        IPantrySnapshotBuilder snapshotBuilder,
        ILogger<RecipeGenerationViewModel> logger)
    {
        _generationService = generationService;
        _snapshotBuilder = snapshotBuilder;
        _logger = logger;

        Title = "Recipes";
    }

    public static IReadOnlyList<MealType> MealTypes { get; } = Enum.GetValues<MealType>();

    /// <summary>Recipes from the last successful generation. Cleared when a new one starts.</summary>
    public ObservableCollection<RecipeDto> Recipes { get; } = [];

    [ObservableProperty]
    public partial int? Servings { get; set; }

    [ObservableProperty]
    public partial int? MaxTotalTimeMinutes { get; set; }

    [ObservableProperty]
    public partial MealType SelectedMealType { get; set; } = MealType.Any;

    [ObservableProperty]
    public partial int RecipeCount { get; set; } = 3;

    /// <summary>True while a request is in flight. Mirrors <see cref="ViewModelBase.IsBusy"/>.</summary>
    [ObservableProperty]
    public partial bool IsGenerating { get; set; }

    /// <summary>Why the last generation failed, or null. Lets a page offer e.g. "Open Settings" for key problems.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial RecipeGenerationFailure? LastFailure { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    partial void OnIsGeneratingChanged(bool value) => IsBusy = value;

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
            var request = new RecipeGenerationRequest(
                pantry,
                new RecipeGenerationOptions(Servings, MaxTotalTimeMinutes, SelectedMealType, RecipeCount));

            var result = await _generationService.GenerateAsync(request, cancellationToken);

            if (result.Success)
            {
                foreach (var recipe in result.Recipes)
                    Recipes.Add(recipe);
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
}
