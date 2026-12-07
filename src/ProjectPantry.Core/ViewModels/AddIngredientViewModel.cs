using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// Creates a catalog ingredient with its first pantry entry, or adds another entry for an existing
/// ingredient. Either way the entry needs a quantity above zero: PantrySnapshotBuilder skips zero
/// rows, so stock saved at zero would never reach recipe generation.
/// </summary>
public partial class AddIngredientViewModel : ViewModelBase
{
    private static readonly TimeSpan IngredientLookupDelay = TimeSpan.FromMilliseconds(250);
    private readonly IIngredientRepository _ingredientRepository;
    private readonly IInventoryRepository _inventoryRepository;
    private readonly INavigationService? _navigationService;
    private CancellationTokenSource? _lookupCancellation;
    private int? _existingIngredientId;
    private MeasurementUnit? _existingDefaultUnit;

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
    public IReadOnlyList<StorageLocation> AvailableStorageLocations { get; } = Enum.GetValues<StorageLocation>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial string Category { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial MeasurementUnit DefaultUnit { get; set; } = MeasurementUnit.Count;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial double Quantity { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    [NotifyPropertyChangedFor(nameof(UnitChangeWarning))]
    public partial MeasurementUnit Unit { get; set; } = MeasurementUnit.Count;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial StorageLocation StorageLocation { get; set; } = StorageLocation.Pantry;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial string Store { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial bool HasExpirationDate { get; set; }

    partial void OnHasExpirationDateChanged(bool value)
    {
        if (value && ExpirationDate is null)
            ExpirationDate = new DateTimeOffset(DateTime.Today.AddDays(1));
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial DateTimeOffset? ExpirationDate { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial bool HasPurchaseDate { get; set; }

    partial void OnHasPurchaseDateChanged(bool value)
    {
        if (value && PurchaseDate is null)
            PurchaseDate = new DateTimeOffset(DateTime.Today);
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial DateTimeOffset? PurchaseDate { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SuccessMessage))]
    public partial bool IsSaved { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ShowNewIngredientFields))]
    [NotifyPropertyChangedFor(nameof(ShowExistingPantryEntryFields))]
    [NotifyPropertyChangedFor(nameof(CanAddAnotherPantryEntry))]
    [NotifyPropertyChangedFor(nameof(SuccessMessage))]
    [NotifyPropertyChangedFor(nameof(UnitChangeWarning))]
    private bool isExistingIngredient;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAnotherPantryEntryCommand))]
    [NotifyPropertyChangedFor(nameof(ShowNewIngredientFields))]
    [NotifyPropertyChangedFor(nameof(ShowExistingPantryEntryFields))]
    [NotifyPropertyChangedFor(nameof(LookupStatusMessage))]
    private bool isCheckingIngredient;

    [ObservableProperty]
    public partial string ExistingIngredientMessage { get; set; } = string.Empty;

    public bool ShowNewIngredientFields => !IsExistingIngredient && !IsCheckingIngredient;
    public bool ShowExistingPantryEntryFields => IsExistingIngredient && !IsCheckingIngredient;
    public bool CanAddAnotherPantryEntry => IsExistingIngredient && !IsBusy && !IsSaved && string.IsNullOrEmpty(ValidationMessage);
    public string LookupStatusMessage => IsCheckingIngredient ? "Checking the ingredient catalog..." : string.Empty;
    public string UnitChangeWarning => IsExistingIngredient && _existingDefaultUnit is MeasurementUnit defaultUnit && Unit != defaultUnit
        ? "Changing the unit does not convert the quantity. Adjust the quantity if needed."
        : string.Empty;
    public string SuccessMessage => IsSaved
        ? IsExistingIngredient ? "Pantry entry added." : "Ingredient added to pantry."
        : string.Empty;

    /// <summary>Returns the user to the pantry list when they are ready.</summary>
    [RelayCommand]
    private void GoBack()
    {
        _navigationService?.GoBack();
    }

    /// <summary>Clears the completed form so another ingredient can be added.</summary>
    public void ResetForAnotherIngredient()
    {
        _lookupCancellation?.Cancel();
        _lookupCancellation?.Dispose();
        _lookupCancellation = null;

        _existingIngredientId = null;
        _existingDefaultUnit = null;

        IsCheckingIngredient = false;
        IsExistingIngredient = false;
        IsSaved = false;
        IsBusy = false;

        ExistingIngredientMessage = string.Empty;
        ErrorMessage = string.Empty;

        Title = "Add Ingredient";
        Category = string.Empty;
        DefaultUnit = MeasurementUnit.Count;
        Quantity = 0;
        Unit = MeasurementUnit.Count;
        StorageLocation = StorageLocation.Pantry;
        Store = string.Empty;

        HasExpirationDate = false;
        ExpirationDate = null;

        HasPurchaseDate = false;
        PurchaseDate = null;

        // Set Name last because changing it also resets the ingredient lookup state.
        Name = string.Empty;

        SaveCommand.NotifyCanExecuteChanged();
        AddAnotherPantryEntryCommand.NotifyCanExecuteChanged();

        OnPropertyChanged(nameof(ValidationMessage));
        OnPropertyChanged(nameof(SuccessMessage));
        OnPropertyChanged(nameof(ShowNewIngredientFields));
        OnPropertyChanged(nameof(ShowExistingPantryEntryFields));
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

            if (!IsExistingIngredient)
            {
                if (!string.IsNullOrWhiteSpace(Category) && Category.Trim().Length > 50)
                    return "Category must be 50 characters or fewer.";
                if (!Enum.IsDefined(DefaultUnit))
                    return "Select a valid default unit.";
            }

            if (!double.IsFinite(Quantity) || Quantity <= 0)
                return "Quantity must be greater than zero.";
            if (IsExistingIngredient && !Enum.IsDefined(Unit))
                return "Select a valid unit.";
            if (!Enum.IsDefined(StorageLocation))
                return "Select a valid storage location.";
            if (Store.Trim().Length > 100)
                return "Store name must be 100 characters or fewer.";
            if (HasExpirationDate && ExpirationDate is null)
                return "Select an expiration date or turn off the expiration date option.";
            if (HasPurchaseDate && PurchaseDate is null)
                return "Select a purchase date or turn off the purchase date option.";
            if (HasExpirationDate && HasPurchaseDate && PurchaseDate!.Value.Date > ExpirationDate!.Value.Date)
                return "Purchase date cannot be after the expiration date.";

            return string.Empty;
        }
    }

    partial void OnNameChanged(string value)
    {
        IsSaved = false;
        ErrorMessage = string.Empty;
        Title = "Add Ingredient";
        _existingIngredientId = null;
        IsExistingIngredient = false;
        ExistingIngredientMessage = string.Empty;

        _lookupCancellation?.Cancel();
        if (string.IsNullOrWhiteSpace(value))
        {
            IsCheckingIngredient = false;
            return;
        }

        // Debounce typing and cancel older requests so a slow match cannot replace newer input state.
        _ = LookupExistingIngredientAsync(value, delay: true);
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ErrorMessage = string.Empty;
        ExistingIngredientMessage = string.Empty;
        _existingIngredientId = null;
        IsExistingIngredient = false;
        IsSaved = false;
        IsBusy = true;
        SaveCommand.NotifyCanExecuteChanged();

        var trimmedName = Name.Trim();
        try
        {
            var existingIngredient = await _ingredientRepository.GetByNameAsync(trimmedName);
            if (existingIngredient is not null)
            {
                // Covers a catalog match created after the live name lookup began.
                ApplyExistingIngredient(existingIngredient);
                return;
            }

            // PAN-08 / PAN-10 read the inventory table, not the ingredient table, so a new
            // ingredient always gets its first pantry row, saved together with it.
            await _ingredientRepository.AddWithFirstInventoryItemAsync(
                new IngredientEntity
                {
                    Name = trimmedName,
                    Category = string.IsNullOrWhiteSpace(Category) ? null : Category.Trim(),
                    DefaultUnit = DefaultUnit
                },
                BuildPantryEntry(DefaultUnit));

            IsSaved = true;

            // A successful save should confirm the result before leaving the page.
            // The user can explicitly choose to go back to the pantry when ready.
        }
        catch (DbUpdateException)
        {
            ErrorMessage = "The ingredient could not be saved. Please check whether it already exists and try again.";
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

    [RelayCommand(CanExecute = nameof(CanAddAnotherPantryEntry))]
    private async Task AddAnotherPantryEntryAsync()
    {
        if (_existingIngredientId is not int ingredientId)
            return;

        IsBusy = true;
        ErrorMessage = string.Empty;
        IsSaved = false;
        AddAnotherPantryEntryCommand.NotifyCanExecuteChanged();

        try
        {
            var ingredient = await _ingredientRepository.GetByIdAsync(ingredientId);
            if (ingredient is null)
            {
                ErrorMessage = "This ingredient could not be found. It may have been deleted.";
                IsExistingIngredient = false;
                return;
            }

            var entry = BuildPantryEntry(Unit);
            entry.IngredientId = ingredient.Id;
            await _inventoryRepository.AddAsync(entry);

            IsSaved = true;
        }
        catch (Exception)
        {
            ErrorMessage = "Another pantry entry could not be added. Please try again.";
        }
        finally
        {
            IsBusy = false;
            AddAnotherPantryEntryCommand.NotifyCanExecuteChanged();
        }
    }

    private InventoryItemEntity BuildPantryEntry(MeasurementUnit unit) => new()
    {
        Quantity = Quantity,
        Unit = unit,
        StorageLocation = StorageLocation,
        Store = string.IsNullOrWhiteSpace(Store) ? null : Store.Trim(),
        ExpirationDate = HasExpirationDate && ExpirationDate is DateTimeOffset expiration
            ? DateOnly.FromDateTime(expiration.DateTime)
            : null,
        PurchaseDate = HasPurchaseDate && PurchaseDate is DateTimeOffset purchase
            ? DateOnly.FromDateTime(purchase.DateTime)
            : null
    };

    /// <summary>Runs the catalog lookup immediately, primarily after a user finishes entering the name.</summary>
    public async Task CheckExistingIngredientAsync(CancellationToken cancellationToken = default)
    {
        _lookupCancellation?.Cancel();
        _existingIngredientId = null;
        IsExistingIngredient = false;
        ExistingIngredientMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(Name))
        {
            IsCheckingIngredient = false;
            return;
        }

        await LookupExistingIngredientAsync(Name, delay: false, cancellationToken);
    }

    private async Task LookupExistingIngredientAsync(string name, bool delay, CancellationToken cancellationToken = default)
    {
        var normalizedName = name.Trim();
        if (string.IsNullOrWhiteSpace(normalizedName))
            return;

        var lookupCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _lookupCancellation?.Cancel();
        _lookupCancellation = lookupCancellation;
        IsCheckingIngredient = true;

        try
        {
            if (delay)
                await Task.Delay(IngredientLookupDelay, lookupCancellation.Token);

            var ingredient = await _ingredientRepository.GetByNameAsync(normalizedName, lookupCancellation.Token);
            if (lookupCancellation.IsCancellationRequested ||
                !string.Equals(Name.Trim(), normalizedName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (ingredient is not null)
                ApplyExistingIngredient(ingredient);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!lookupCancellation.IsCancellationRequested)
                ErrorMessage = "The ingredient catalog could not be checked. You can retry by editing the name.";
        }
        finally
        {
            if (ReferenceEquals(_lookupCancellation, lookupCancellation))
            {
                _lookupCancellation = null;
                IsCheckingIngredient = false;
            }

            lookupCancellation.Dispose();
        }
    }

    private void ApplyExistingIngredient(IngredientEntity ingredient)
    {
        _existingIngredientId = ingredient.Id;
        _existingDefaultUnit = ingredient.DefaultUnit;
        Title = "Add Pantry Entry";
        IsExistingIngredient = true;
        Unit = ingredient.DefaultUnit;
        ExistingIngredientMessage = $"{ingredient.Name} is already in your catalog. Its saved default unit ({ingredient.DefaultUnit}) is preselected; adjust this entry's unit below if needed.";
        AddAnotherPantryEntryCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    private bool CanSave() => !IsBusy && !IsCheckingIngredient && !IsExistingIngredient && string.IsNullOrEmpty(ValidationMessage);
}