using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Validates new ingredient input and saves it through the ingredient repository.</summary>
public partial class AddIngredientViewModel : ViewModelBase
{
    private readonly IIngredientRepository _ingredientRepository;

    public AddIngredientViewModel(IIngredientRepository ingredientRepository)
    {
        _ingredientRepository = ingredientRepository;
        Title = "Add Ingredient";
    }

    /// <summary>Units available for the add-ingredient form's selection control.</summary>
    public IReadOnlyList<MeasurementUnit> AvailableUnits { get; } = Enum.GetValues<MeasurementUnit>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial string Category { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial MeasurementUnit DefaultUnit { get; set; } = MeasurementUnit.Count;

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSaved { get; set; }

    /// <summary>Explains why the current input cannot be saved, or is empty when it is valid.</summary>
    public string ValidationMessage
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Name))
                return "Ingredient name is required.";
            if (Name.Trim().Length > 100)
                return "Ingredient name must be 100 characters or fewer.";
            if (!string.IsNullOrWhiteSpace(Category) && Category.Trim().Length > 50)
                return "Category must be 50 characters or fewer.";
            if (!Enum.IsDefined(DefaultUnit))
                return "Select a valid default unit.";

            return string.Empty;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ErrorMessage = string.Empty;
        IsSaved = false;
        IsBusy = true;
        SaveCommand.NotifyCanExecuteChanged();

        var trimmedName = Name.Trim();
        try
        {
            // Check first for clear feedback; the database's unique index still protects concurrent saves.
            if (await _ingredientRepository.GetByNameAsync(trimmedName) is not null)
            {
                ErrorMessage = "An ingredient with this name already exists.";
                return;
            }

            await _ingredientRepository.AddAsync(new IngredientEntity
            {
                Name = trimmedName,
                Category = string.IsNullOrWhiteSpace(Category) ? null : Category.Trim(),
                DefaultUnit = DefaultUnit
            });

            IsSaved = true;
        }
        catch (DbUpdateException)
        {
            ErrorMessage = "The ingredient could not be saved. It may already exist.";
        }
        catch (Exception)
        {
            ErrorMessage = "The ingredient could not be saved. Please try again.";
        }
        finally
        {
            IsBusy = false;
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanSave() => !IsBusy && string.IsNullOrEmpty(ValidationMessage);
}