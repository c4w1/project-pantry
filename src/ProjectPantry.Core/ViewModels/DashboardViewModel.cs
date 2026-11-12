// src/ProjectPantry.Core/ViewModels/DashboardViewModel.cs
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// UI-01. The landing destination. Shows an at-a-glance pantry summary and
/// routes into the other destinations.
///
/// No Microsoft.UI.* here: this type must keep compiling under
/// `dotnet build src/ProjectPantry.Core` on any OS, and must be constructable in a
/// unit test with fakes.
///
/// All three counts are distinct ingredients, so they can be compared with each other,
/// and they come from one read of the inventory, so they can't disagree.
/// </summary>
public partial class DashboardViewModel
    : ViewModelBase, INavigationAware
{
    private readonly INavigationService _navigation;
    private readonly IInventoryRepository _inventory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<DashboardViewModel> _logger;

    public DashboardViewModel(
        INavigationService navigation,
        IInventoryRepository inventory,
        TimeProvider timeProvider,
        ILogger<DashboardViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        _navigation = navigation;
        _inventory = inventory;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    // ---- Summary state -----------------------------------------------------

    /// <summary>Distinct ingredients with a quantity above zero.</summary>
    [ObservableProperty]
    public partial int TotalIngredients { get; set; }

    /// <summary>
    /// Ingredients with inventory rows whose total quantity is zero. The page labels this
    /// "Out of stock". The schema has no low-stock threshold, and showing out-of-stock needs no
    /// migration or settings UI, unlike a per-ingredient threshold. Add/Edit now require a
    /// quantity above zero, so until a "use up" flow exists this only counts rows saved before
    /// that rule; deleting an ingredient's last row takes it off this count.
    /// </summary>
    [ObservableProperty]
    public partial int ItemsLowInStock { get; set; }

    /// <summary>
    /// In-stock ingredients expiring today or within <see cref="RecipePromptBuilder.ExpiringSoonDays"/>
    /// days, the same window the recipe prompt marks "use soon". Items already past their date are
    /// not included: the prompt marks those "expired" rather than "use soon".
    /// </summary>
    [ObservableProperty]
    public partial int ItemsExpiringSoon { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(IsPantryEmpty))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasError => ErrorMessage.Length > 0;

    /// <summary>
    /// Drives the empty-state block in the XAML. UI-05 owns richer empty states for
    /// the feature pages; this is the one-line version Home needs to not look broken
    /// on first run, which is the state a demo opens on. A load in progress or a failed
    /// load is not an empty pantry, so neither shows it.
    /// </summary>
    public bool IsPantryEmpty => !IsBusy && !HasError && TotalIngredients == 0;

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

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(IsBusy))
            OnPropertyChanged(nameof(IsPantryEmpty));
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

    [RelayCommand]
    private void GoToRecipes() => _navigation.NavigateTo<RecipeGenerationViewModel>();

    // ---- Refresh -----------------------------------------------------------

    /// <summary>
    /// Called by the page on every navigation to Home (via INavigationAware), so
    /// returning from Pantry after adding an item shows updated counts rather than
    /// stale ones. ViewModels are transient, but the back stack can re-show an
    /// existing instance, so refresh-on-navigate is the correct hook, not the ctor.
    /// </summary>
    public void OnNavigatedTo(object? parameter) => _ = RefreshCommand.ExecuteAsync(null);

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        ErrorMessage = string.Empty;

        try
        {
            var rows = await _inventory.GetAllAsync();
            var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            var inStock = rows.Where(row => row.Quantity > 0).ToList();

            TotalIngredients = inStock.Select(row => row.IngredientId).Distinct().Count();
            ItemsExpiringSoon = inStock
                .Where(row => row.ExpirationDate is { } expires
                    && expires >= today
                    && expires.DayNumber - today.DayNumber <= RecipePromptBuilder.ExpiringSoonDays)
                .Select(row => row.IngredientId)
                .Distinct()
                .Count();
            ItemsLowInStock = rows
                .GroupBy(row => row.IngredientId)
                .Count(ingredient => ingredient.Sum(row => row.Quantity) <= 0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The Home pantry summary could not be loaded");
            ErrorMessage = "Your pantry summary could not be loaded. Please try again.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}