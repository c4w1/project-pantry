using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// UI-01. The landing destination. Shows an at-a-glance pantry summary and
/// routes into the other destinations.
///
/// Pantry data is refreshed whenever the user navigates to the dashboard so
/// returning from Pantry or completing an import immediately updates the
/// dashboard state.
/// </summary>
public partial class DashboardViewModel
    : ViewModelBase, INavigationAware
{
    private readonly INavigationService _navigation;
    private readonly IInventoryRepository? _inventoryRepository;

    public DashboardViewModel(
        INavigationService navigation,
        IInventoryRepository? inventoryRepository = null)
    {
        ArgumentNullException.ThrowIfNull(
            navigation);

        _navigation =
            navigation;

        _inventoryRepository =
            inventoryRepository;
    }

    // ---- Summary state -----------------------------------------------------

    [ObservableProperty]
    public partial int TotalIngredients { get; set; }

    [ObservableProperty]
    public partial int ItemsLowInStock { get; set; }

    [ObservableProperty]
    public partial int ItemsExpiringSoon { get; set; }

    public bool IsPantryEmpty =>
        TotalIngredients == 0;

    public bool HasInventory =>
        TotalIngredients > 0;

    partial void OnTotalIngredientsChanged(
        int value)
    {
        OnPropertyChanged(
            nameof(IsPantryEmpty));

        OnPropertyChanged(
            nameof(HasInventory));
    }

    // ---- Navigation --------------------------------------------------------

    [RelayCommand]
    private void GoToPantry()
    {
        _navigation.NavigateTo<
            InventoryViewModel>();
    }

    [RelayCommand]
    private void GoToSettings()
    {
        _navigation.NavigateTo<
            SettingsViewModel>();
    }

    // ---- Refresh -----------------------------------------------------------

    public void OnNavigatedTo(
        object? parameter)
    {
        _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (_inventoryRepository is null)
        {
            return;
        }

        try
        {
            IsBusy = true;

            var items =
                await _inventoryRepository
                    .GetAllAsync();

            //
            // Count distinct ingredients rather than raw inventory rows.
            //
            // For example:
            //
            // Milk - 1 gallon
            // Milk - 2 liters
            //
            // still represents one tracked ingredient.
            //
            TotalIngredients =
                items
                    .Select(item =>
                        item.IngredientId)
                    .Distinct()
                    .Count();

            //
            // There is not yet a defined low-stock threshold that works
            // consistently across units such as grams, liters, and counts.
            // Leave this at zero until that policy is defined.
            //
            ItemsLowInStock =
                0;

            //
            // Count inventory rows with a known expiration date occurring
            // within the next seven days.
            //
            var today =
                DateOnly.FromDateTime(
                    DateTime.Today);

            var expirationCutoff =
                today.AddDays(7);

            ItemsExpiringSoon =
                items.Count(item =>
                    item.ExpirationDate.HasValue
                    &&
                    item.ExpirationDate.Value >=
                    today
                    &&
                    item.ExpirationDate.Value <=
                    expirationCutoff);
        }
        finally
        {
            IsBusy = false;
        }
    }
}