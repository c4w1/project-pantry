using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Edits ingredient catalog details without changing its pantry inventory rows.</summary>
public partial class EditIngredientViewModel : ViewModelBase, INavigationAware
{
    private readonly IIngredientRepository _ingredientRepository;
    private readonly INavigationService _navigation;
    private IngredientEntity? _loadedIngredient;
    private MeasurementUnit? _originalDefaultUnit;

    public EditIngredientViewModel(IIngredientRepository ingredientRepository, INavigationService navigation)
    {
        _ingredientRepository = ingredientRepository;
        _navigation = navigation;
        Title = "Edit Ingredient";
    }

    public IReadOnlyList<MeasurementUnit> AvailableUnits { get; } = Enum.GetValues<MeasurementUnit>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial int IngredientId { get; set; }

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
    [NotifyPropertyChangedFor(nameof(DefaultUnitWarning))]
    public partial MeasurementUnit DefaultUnit { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(DefaultUnitWarning))]
    private bool isLoaded;

    public string DefaultUnitWarning => IsLoaded && _originalDefaultUnit is MeasurementUnit originalUnit && DefaultUnit != originalUnit
        ? "This changes the default for future pantry entries only. Existing quantities and units are not converted."
        : string.Empty;

    public string ValidationMessage
    {
        get
        {
            if (IngredientId <= 0)
                return "Select an ingredient to edit.";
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

    public async Task LoadAsync(int ingredientId, CancellationToken cancellationToken = default)
    {
        _loadedIngredient = null;
        IsLoaded = false;
        IngredientId = ingredientId;
        IsBusy = true;
        SaveCommand.NotifyCanExecuteChanged();
        ErrorMessage = string.Empty;

        try
        {
            var ingredient = await _ingredientRepository.GetByIdAsync(ingredientId, cancellationToken);
            if (ingredient is null)
            {
                ErrorMessage = "This ingredient could not be found. It may have been deleted.";
                return;
            }

            _loadedIngredient = ingredient;
            _originalDefaultUnit = ingredient.DefaultUnit;
            Name = ingredient.Name;
            Category = ingredient.Category ?? string.Empty;
            DefaultUnit = ingredient.DefaultUnit;
            IsLoaded = true;
        }
        catch (Exception)
        {
            ErrorMessage = "The ingredient could not be loaded. Please try again.";
        }
        finally
        {
            IsBusy = false;
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    public void OnNavigatedTo(object? parameter)
    {
        if (parameter is int ingredientId)
            _ = LoadAsync(ingredientId);
        else
            ErrorMessage = "This ingredient could not be opened. Return to the pantry and try again.";
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ErrorMessage = string.Empty;
        IsBusy = true;
        SaveCommand.NotifyCanExecuteChanged();

        try
        {
            var existingName = await _ingredientRepository.GetByNameAsync(Name.Trim());
            if (existingName is not null && existingName.Id != IngredientId)
            {
                ErrorMessage = "Another ingredient already uses this name.";
                return;
            }

            var ingredient = _loadedIngredient;
            if (ingredient is null)
            {
                ErrorMessage = "This ingredient could not be found. It may have been deleted.";
                return;
            }

            ingredient.Name = Name.Trim();
            ingredient.Category = string.IsNullOrWhiteSpace(Category) ? null : Category.Trim();
            ingredient.DefaultUnit = DefaultUnit;
            await _ingredientRepository.UpdateAsync(ingredient);
            _navigation.GoBack();
        }
        catch (DbUpdateConcurrencyException)
        {
            IsLoaded = false;
            ErrorMessage = "This ingredient changed or was removed while you were editing. Cancel and reopen it to get the latest version.";
        }
        catch (DbUpdateException)
        {
            ErrorMessage = "The ingredient could not be updated. The name may already be in use.";
        }
        catch (Exception)
        {
            ErrorMessage = "The ingredient could not be updated. Please try again.";
        }
        finally
        {
            IsBusy = false;
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanSave() => IsLoaded && !IsBusy && string.IsNullOrEmpty(ValidationMessage);
}