using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Validates new ingredient input and saves it through the ingredient repository.</summary>
public partial class AddIngredientViewModel : ViewModelBase
{
    private readonly IIngredientRepository _ingredientRepository;
    private readonly IInventoryRepository _inventoryRepository;
    private readonly INavigationService? _navigationService;

    public AddIngredientViewModel(
        IIngredientRepository ingredientRepository,
        IInventoryRepository inventoryRepository,
        INavigationService? navigationService = null)
    {
        _ingredientRepository = ingredientRepository;
        _inventoryRepository = inventoryRepository;
        _navigationService = navigationService;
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

    /// <summary>Text shown only after a successful save.</summary>
    public string SuccessMessage => IsSaved ? "Saved to pantry." : string.Empty;

    /// <summary>Returns the user to the pantry list when they are ready.</summary>
    [RelayCommand]
    private void GoBack()
    {
        _navigationService?.GoBack();
    }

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
            var existingIngredient = await _ingredientRepository.GetByNameAsync(trimmedName);

            // Older saved items may exist in the ingredients table without a matching
            // inventory row. Those legacy records should be repaired so they show up in
            // the pantry list instead of being treated as a permanent duplicate.
            if (existingIngredient is not null)
            {
                var existingInventoryRows = await _inventoryRepository.GetByIngredientIdAsync(existingIngredient.Id);
                if (existingInventoryRows.Count > 0)
                {
                    ErrorMessage = "An ingredient with this name already exists.";
                    return;
                }

                await _inventoryRepository.AddAsync(new InventoryItemEntity
                {
                    IngredientId = existingIngredient.Id,
                    Quantity = 0,
                    Unit = DefaultUnit,
                    StorageLocation = StorageLocation.Pantry,
                    Store = null,
                    ExpirationDate = null,
                    PurchaseDate = null
                });

                IsSaved = true;
                return;
            }

            var ingredient = await _ingredientRepository.AddAsync(new IngredientEntity
            {
                Name = trimmedName,
                Category = string.IsNullOrWhiteSpace(Category) ? null : Category.Trim(),
                DefaultUnit = DefaultUnit
            });

            // PAN-08 / PAN-10 read the inventory table, not the ingredient table.
            // Creating a new ingredient should also create a visible pantry row so the
            // newly added item appears in the inventory list immediately.
            await _inventoryRepository.AddAsync(new InventoryItemEntity
            {
                IngredientId = ingredient.Id,
                Quantity = 0,
                Unit = DefaultUnit,
                StorageLocation = StorageLocation.Pantry,
                Store = null,
                ExpirationDate = null,
                PurchaseDate = null
            });

            IsSaved = true;

            // A successful save should confirm the result before leaving the page.
            // The user can explicitly choose to go back to the pantry when ready.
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