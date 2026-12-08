using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Helpers;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

// Row ViewModel for an Ingredient
public partial class ManualIngredientViewModel : ObservableObject
{
    [ObservableProperty]
    public partial int Index { get; set; }
    public IReadOnlyList<string> SuggestedUnits { get; } = Enum.GetValues<MeasurementUnit>()
        .Select(unit => unit == MeasurementUnit.FluidOunce ? "Fluid Ounce" : unit.ToString())
        .ToArray();
    [ObservableProperty] 
    public partial string Name { get; set; } = string.Empty;

    // NumberBox uses double. NaN represents a cleared/empty state.
    [ObservableProperty] 
    public partial double AmountInput { get; set; } = double.NaN;

    [ObservableProperty] 
    public partial string? Unit { get; set; }

    [ObservableProperty] 
    public partial string? Notes { get; set; }
}

// Row ViewModel for a Step
public partial class ManualStepViewModel : ObservableObject
{
    [ObservableProperty]
    public partial int Index { get; set; }

    [ObservableProperty] 
    public partial string Text { get; set; } = string.Empty;
}

public partial class AddRecipeViewModel : ViewModelBase
{
    private readonly IPantrySnapshotBuilder _pantrySnapshotBuilder;
    private readonly ILogger<AddRecipeViewModel> _logger;

    public AddRecipeViewModel(IPantrySnapshotBuilder pantrySnapshotBuilder, ILogger<AddRecipeViewModel> logger)
    {
        _pantrySnapshotBuilder = pantrySnapshotBuilder;
        _logger = logger;
        
        // Start with one empty row for convenience
        AddIngredient();
        AddStep();
    }

    public IReadOnlyList<string> MealTypeNames { get; } = Enum.GetNames<MealType>();

    [ObservableProperty] public partial string TitleInput { get; set; } = string.Empty;
    [ObservableProperty] public partial string DescriptionInput { get; set; } = string.Empty;
    [ObservableProperty] public partial double ServingsInput { get; set; } = 2;
    [ObservableProperty] public partial double PrepMinutesInput { get; set; }
    [ObservableProperty] public partial double CookMinutesInput { get; set; }
    [ObservableProperty] public partial int MealTypeIndex { get; set; }

    public ObservableCollection<ManualIngredientViewModel> Ingredients { get; } = new();
    public ObservableCollection<ManualStepViewModel> Steps { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasError => ErrorMessage.Length > 0;
    public RecipeDto? Result { get; private set; }

    [RelayCommand]
    private void AddIngredient()
    {
        Ingredients.Add(new ManualIngredientViewModel { Index = Ingredients.Count + 1 });
    }

    [RelayCommand]
    private void RemoveIngredient(ManualIngredientViewModel item)
    {
        Ingredients.Remove(item);
        for (int i = 0; i < Ingredients.Count; i++) Ingredients[i].Index = i + 1;
    }

    [RelayCommand]
    private void AddStep()
    {
        Steps.Add(new ManualStepViewModel { Index = Steps.Count + 1 });
    }

    [RelayCommand]
    private void RemoveStep(ManualStepViewModel item)
    {
        Steps.Remove(item);
        for (int i = 0; i < Steps.Count; i++) Steps[i].Index = i + 1;
    }

    public async Task<bool> TryBuildAsync(CancellationToken cancellationToken = default)
    {
        var pantryNames = await LoadPantryNamesAsync(cancellationToken);

        var mealTypes = Enum.GetValues<MealType>();
        var mealType = MealTypeIndex >= 0 && MealTypeIndex < mealTypes.Length ? mealTypes[MealTypeIndex] : MealType.Any;

        // Validate units before mapping the rows into recipe data
        foreach (var ingredient in Ingredients)
        {
            if (string.IsNullOrWhiteSpace(ingredient.Unit))
            {
                continue;
            }

            var validUnit = ingredient.SuggestedUnits
                .FirstOrDefault(u => u.Equals(ingredient.Unit.Trim(), StringComparison.OrdinalIgnoreCase));

            if (validUnit is null)
            {
                Result = null;
                ErrorMessage = $"Invalid unit '{ingredient.Unit}' for ingredient #{ingredient.Index}. Select a unit from the list.";
                return false;
            }

            ingredient.Unit = validUnit == "Fluid Ounce"
                ? nameof(MeasurementUnit.FluidOunce)
                : validUnit;
        }

        // Map row ViewModels into the pure data records for the builder
        var ingredientInputs = Ingredients.Select(i =>
        {
            return new ManualIngredientInput(
                i.Name,
                double.IsNaN(i.AmountInput) ? 0 : (decimal)i.AmountInput,
                i.Unit,
                i.Notes);
        }).ToList();

        var stepInputs = Steps.Select(s => s.Text).ToList();

        var build = ManualRecipeBuilder.Build(
            new ManualRecipeInput(
                TitleInput, DescriptionInput, ToWholeNumber(ServingsInput),
                ToWholeNumber(PrepMinutesInput), ToWholeNumber(CookMinutesInput), mealType,
                ingredientInputs, stepInputs),
            pantryNames);

        if (!build.Success)
        {
            Result = null;
            ErrorMessage = string.Join(Environment.NewLine, build.Errors);
            return false;
        }

        Result = build.Recipe;
        ErrorMessage = string.Empty;
        _logger.LogInformation("Manual recipe built with {IngredientCount} ingredients and {StepCount} steps",
            build.Recipe!.Ingredients.Count, build.Recipe.Instructions.Count);
        return true;
    }

    private async Task<IReadOnlyDictionary<string, string>> LoadPantryNamesAsync(CancellationToken cancellationToken)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var snapshot = await _pantrySnapshotBuilder.BuildAsync(cancellationToken);
            foreach (var item in snapshot) names.TryAdd(item.Name, item.Name);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't read the pantry while adding a manual recipe");
        }
        return names;
    }

    private static int ToWholeNumber(double value) =>
        double.IsNaN(value) ? 0 : (int)Math.Clamp(Math.Round(value), 0, 100_000);
}