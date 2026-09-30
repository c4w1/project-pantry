using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>Edits the selected pantry row while leaving its ingredient catalog record unchanged.</summary>
public partial class EditInventoryItemViewModel : ViewModelBase, INavigationAware
{
    private readonly IInventoryRepository _inventoryRepository;
    private readonly INavigationService _navigation;
    private MeasurementUnit? _originalUnit;
    private InventoryItemEntity? _loadedItem;

    public EditInventoryItemViewModel(IInventoryRepository inventoryRepository, INavigationService navigation)
    {
        _inventoryRepository = inventoryRepository;
        _navigation = navigation;
        Title = "Edit Pantry Item";
    }

    public IReadOnlyList<MeasurementUnit> AvailableUnits { get; } = Enum.GetValues<MeasurementUnit>();
    public IReadOnlyList<StorageLocation> AvailableStorageLocations { get; } = Enum.GetValues<StorageLocation>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial int InventoryItemId { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial string IngredientName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial double Quantity { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    [NotifyPropertyChangedFor(nameof(UnitChangeWarning))]
    public partial MeasurementUnit Unit { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial StorageLocation StorageLocation { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial string Store { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial bool HasExpirationDate { get; set; }

    partial void OnHasExpirationDateChanged(bool value)
    {
        if (value && ExpirationDate is null)
            ExpirationDate = new DateTimeOffset(DateTime.Today.AddDays(1));
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial DateTimeOffset? ExpirationDate { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial bool HasPurchaseDate { get; set; }

    partial void OnHasPurchaseDateChanged(bool value)
    {
        if (value && PurchaseDate is null)
            PurchaseDate = new DateTimeOffset(DateTime.Today);
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(ValidationMessage))]
    public partial DateTimeOffset? PurchaseDate { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(UnitChangeWarning))]
    private bool isLoaded;

    public string UnitChangeWarning => IsLoaded && _originalUnit is MeasurementUnit originalUnit && Unit != originalUnit
        ? "Changing the unit does not convert the quantity. Adjust the quantity if needed."
        : string.Empty;

    public string ValidationMessage
    {
        get
        {
            if (InventoryItemId <= 0)
                return "Select a pantry item to edit.";
            if (!double.IsFinite(Quantity) || Quantity < 0)
                return "Quantity must be a non-negative number.";
            if (!Enum.IsDefined(Unit))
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

    public async Task LoadAsync(int inventoryItemId, CancellationToken cancellationToken = default)
    {
        _loadedItem = null;
        IsLoaded = false;
        InventoryItemId = inventoryItemId;
        IsBusy = true;
        SaveCommand.NotifyCanExecuteChanged();
        ErrorMessage = string.Empty;

        try
        {
            var item = await _inventoryRepository.GetByIdAsync(inventoryItemId, cancellationToken);
            if (item is null)
            {
                ErrorMessage = "This pantry item could not be found. It may have been deleted.";
                return;
            }

            _loadedItem = item;
            IngredientName = item.Ingredient?.Name ?? "Unknown ingredient";
            Quantity = item.Quantity;
            _originalUnit = item.Unit;
            Unit = item.Unit;
            StorageLocation = item.StorageLocation;
            Store = item.Store ?? string.Empty;
            // Use local midnight for DatePicker values so time-zone conversion cannot shift the calendar day.
            ExpirationDate = item.ExpirationDate is DateOnly expiration
                ? new DateTimeOffset(expiration.ToDateTime(TimeOnly.MinValue))
                : null;
            PurchaseDate = item.PurchaseDate is DateOnly purchase
                ? new DateTimeOffset(purchase.ToDateTime(TimeOnly.MinValue))
                : null;
            HasExpirationDate = ExpirationDate is not null;
            HasPurchaseDate = PurchaseDate is not null;
            IsLoaded = true;
        }
        catch (Exception)
        {
            ErrorMessage = "The pantry item could not be loaded. Please try again.";
        }
        finally
        {
            IsBusy = false;
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    public void OnNavigatedTo(object? parameter)
    {
        if (parameter is int inventoryItemId)
            _ = LoadAsync(inventoryItemId);
        else
            ErrorMessage = "This pantry item could not be opened. Return to the pantry and try again.";
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ErrorMessage = string.Empty;
        IsBusy = true;
        SaveCommand.NotifyCanExecuteChanged();

        try
        {
            var item = _loadedItem;
            if (item is null)
            {
                ErrorMessage = "This pantry item could not be found. It may have been deleted.";
                return;
            }

            item.Quantity = Quantity;
            item.Unit = Unit;
            item.StorageLocation = StorageLocation;
            item.Store = string.IsNullOrWhiteSpace(Store) ? null : Store.Trim();
            item.ExpirationDate = HasExpirationDate && ExpirationDate is DateTimeOffset expiration
                ? DateOnly.FromDateTime(expiration.DateTime)
                : null;
            item.PurchaseDate = HasPurchaseDate && PurchaseDate is DateTimeOffset purchase
                ? DateOnly.FromDateTime(purchase.DateTime)
                : null;
            await _inventoryRepository.UpdateAsync(item);
            _navigation.GoBack();
        }
        catch (DbUpdateConcurrencyException)
        {
            IsLoaded = false;
            ErrorMessage = "This pantry item changed or was removed while you were editing. Cancel and reopen it to get the latest version.";
        }
        catch (DbUpdateException)
        {
            ErrorMessage = "The pantry item could not be updated. Check the quantity and try again.";
        }
        catch (Exception)
        {
            ErrorMessage = "The pantry item could not be updated. Please try again.";
        }
        finally
        {
            IsBusy = false;
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanSave() => IsLoaded && !IsBusy && string.IsNullOrEmpty(ValidationMessage);
}