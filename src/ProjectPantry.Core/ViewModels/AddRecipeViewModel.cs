using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Helpers;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// State for the Add recipe dialog. The dialog calls <see cref="TryBuildAsync"/> when the user presses Add;
/// on success <see cref="Result"/> holds the recipe, which the page hands to RecipeGenerationViewModel.
/// All parsing and checking lives in <see cref="ManualRecipeBuilder"/> so it is unit tested without a UI.
/// </summary>
public partial class AddRecipeViewModel : ViewModelBase
{
    private readonly IPantrySnapshotBuilder _pantrySnapshotBuilder;
    private readonly ILogger<AddRecipeViewModel> _logger;

    public AddRecipeViewModel(IPantrySnapshotBuilder pantrySnapshotBuilder, ILogger<AddRecipeViewModel> logger)
    {
        _pantrySnapshotBuilder = pantrySnapshotBuilder;
        _logger = logger;
    }

    /// <summary>Names for the meal type box, in <see cref="MealType"/> order (index 0 is Any).</summary>
    public IReadOnlyList<string> MealTypeNames { get; } = Enum.GetNames<MealType>();

    [ObservableProperty]
    public partial string TitleInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DescriptionInput { get; set; } = string.Empty;

    // NumberBox.Value is a double and is NaN when the box is cleared; ToWholeNumber handles that.
    [ObservableProperty]
    public partial double ServingsInput { get; set; } = 2;

    [ObservableProperty]
    public partial double PrepMinutesInput { get; set; }

    [ObservableProperty]
    public partial double CookMinutesInput { get; set; }

    [ObservableProperty]
    public partial int MealTypeIndex { get; set; }

    [ObservableProperty]
    public partial string IngredientsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string InstructionsText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasError => ErrorMessage.Length > 0;

    /// <summary>The finished recipe after a successful <see cref="TryBuildAsync"/>; otherwise null.</summary>
    public RecipeDto? Result { get; private set; }

    /// <summary>Builds and checks the recipe. Returns false, with <see cref="ErrorMessage"/> set, if anything is wrong.</summary>
    public async Task<bool> TryBuildAsync(CancellationToken cancellationToken = default)
    {
        var pantryNames = await LoadPantryNamesAsync(cancellationToken);

        var mealTypes = Enum.GetValues<MealType>();
        var mealType = MealTypeIndex >= 0 && MealTypeIndex < mealTypes.Length ? mealTypes[MealTypeIndex] : MealType.Any;

        var build = ManualRecipeBuilder.Build(
            new ManualRecipeInput(
                TitleInput,
                DescriptionInput,
                ToWholeNumber(ServingsInput),
                ToWholeNumber(PrepMinutesInput),
                ToWholeNumber(CookMinutesInput),
                mealType,
                IngredientsText,
                InstructionsText),
            pantryNames);

        if (!build.Success)
        {
            Result = null;
            ErrorMessage = string.Join(Environment.NewLine, build.Errors);
            return false;
        }

        Result = build.Recipe;
        ErrorMessage = string.Empty;
        _logger.LogInformation(
            "Manual recipe built with {IngredientCount} ingredients and {StepCount} steps",
            build.Recipe!.Ingredients.Count, build.Recipe.Instructions.Count);
        return true;
    }

    /// <summary>
    /// Pantry spellings, so "spinach" typed here matches the pantry's "Spinach" and is marked as from the pantry.
    /// Optional: if the pantry can't be read the recipe is still added, with nothing marked as from the pantry.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> LoadPantryNamesAsync(CancellationToken cancellationToken)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var snapshot = await _pantrySnapshotBuilder.BuildAsync(cancellationToken);
            foreach (var item in snapshot) names.TryAdd(item.Name, item.Name);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't read the pantry while adding a manual recipe");
        }

        return names;
    }

    private static int ToWholeNumber(double value) =>
        double.IsNaN(value) ? 0 : (int)Math.Clamp(Math.Round(value), 0, 100_000);
}