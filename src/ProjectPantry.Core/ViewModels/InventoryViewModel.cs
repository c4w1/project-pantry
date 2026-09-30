using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// ViewModel for the pantry landing page. This is the entry point for the
/// inventory list and the add-ingredient action.
/// </summary>
public partial class InventoryViewModel : ViewModelBase, INavigationAware
{
    private readonly IInventoryRepository _inventoryRepository;
    private readonly INavigationService _navigation;

    public InventoryViewModel(IInventoryRepository inventoryRepository, INavigationService navigation)
    {
        _inventoryRepository = inventoryRepository;
        _navigation = navigation;
        Title = "Pantry";
        // The view starts empty and fills itself from the database when the page is shown.
        InventoryItems = [];
        SelectedIngredientDetails = "Your pantry is empty. Use Add Ingredient to get started.";
    }

    [ObservableProperty]
    private ObservableCollection<InventoryItemEntity> inventoryItems;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditIngredientCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditInventoryItemCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelectedInventoryItem))]
    private InventoryItemEntity? selectedInventoryItem;

    [ObservableProperty]
    private string selectedIngredientDetails;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    public bool HasSelectedInventoryItem => SelectedInventoryItem is not null;

    /// <summary>
    /// Reads the complete pantry inventory from SQLite and refreshes the selected item.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        NotifySelectionCommands();
        ErrorMessage = string.Empty;

        try
        {
            await RefreshItemsAsync(cancellationToken);
        }
        catch (Exception)
        {
            ErrorMessage = "The pantry could not be loaded. Please try again.";
        }
        finally
        {
            IsBusy = false;
            NotifySelectionCommands();
        }
    }

    /// <summary>
    /// The shell calls this whenever the pantry page is displayed again.
    /// </summary>
    public void OnNavigatedTo(object? parameter)
        => _ = LoadAsync();

    /// <summary>
    /// Opens the add-ingredient detail page from the pantry screen.
    /// </summary>
    [RelayCommand]
    private void AddIngredient()
    {
        _navigation.NavigateTo<AddIngredientViewModel>();
    }

    [RelayCommand(CanExecute = nameof(CanEditSelectedItem))]
    private void EditIngredient()
    {
        if (SelectedInventoryItem is { IngredientId: > 0 } item)
            _navigation.NavigateTo<EditIngredientViewModel>(item.IngredientId);
    }

    [RelayCommand(CanExecute = nameof(CanEditSelectedItem))]
    private void EditInventoryItem()
    {
        if (SelectedInventoryItem is { Id: > 0 } item)
            _navigation.NavigateTo<EditInventoryItemViewModel>(item.Id);
    }

    /// <summary>Deletes the exact row whose ID was confirmed by the user, then reloads the list.</summary>
    public async Task<bool> DeleteInventoryItemAsync(int inventoryItemId, CancellationToken cancellationToken = default)
    {
        if (inventoryItemId <= 0 || IsBusy)
            return false;

        IsBusy = true;
        NotifySelectionCommands();
        ErrorMessage = string.Empty;

        try
        {
            if (!await _inventoryRepository.DeleteAsync(inventoryItemId, cancellationToken))
            {
                ErrorMessage = "This pantry item was already removed.";
                await RefreshItemsAsync(cancellationToken);
                return false;
            }

            await RefreshItemsAsync(cancellationToken);
            return true;
        }
        catch (Exception)
        {
            ErrorMessage = "The pantry item could not be deleted. Please try again.";
            return false;
        }
        finally
        {
            IsBusy = false;
            NotifySelectionCommands();
        }
    }

    private bool CanEditSelectedItem() => !IsBusy && SelectedInventoryItem is not null;

    private void NotifySelectionCommands()
    {
        EditIngredientCommand.NotifyCanExecuteChanged();
        EditInventoryItemCommand.NotifyCanExecuteChanged();
    }

    private async Task RefreshItemsAsync(CancellationToken cancellationToken)
    {
        var selectedId = SelectedInventoryItem?.Id;
        var items = await _inventoryRepository.GetAllAsync(cancellationToken);
        InventoryItems.Clear();

        foreach (var item in items)
            InventoryItems.Add(item);

        // Preserve a still-existing selection by ID; repository refreshes return new object instances.
        SelectedInventoryItem = selectedId is int id
            ? InventoryItems.FirstOrDefault(item => item.Id == id) ?? InventoryItems.FirstOrDefault()
            : InventoryItems.FirstOrDefault();

        RefreshSelectedIngredientDetails();
    }

    partial void OnSelectedInventoryItemChanged(InventoryItemEntity? value)
        => RefreshSelectedIngredientDetails();

    /// <summary>
    /// Keeps the detail panel in sync with the currently selected inventory row.
    /// </summary>
    private void RefreshSelectedIngredientDetails()
    {
        if (SelectedInventoryItem is null)
        {
            SelectedIngredientDetails = InventoryItems.Count == 0
                ? "Your pantry is empty. Use Add Ingredient to get started."
                : "Select a pantry item to view its details.";
            return;
        }

        var item = SelectedInventoryItem;
        var ingredientName = item.Ingredient?.Name ?? "Unknown ingredient";
        var quantityText = $"{item.Quantity:0.##} {item.Unit}";
        var expirationText = item.ExpirationDate is DateOnly expiration
            ? expiration.ToString("d")
            : "No expiration date";
        var storeText = string.IsNullOrWhiteSpace(item.Store) ? "Unknown store" : item.Store;

        SelectedIngredientDetails = $"{ingredientName}\n" +
            $"Quantity: {quantityText}\n" +
            $"Storage: {item.StorageLocation}\n" +
            $"Store: {storeText}\n" +
            $"Expires: {expirationText}";
    }
}