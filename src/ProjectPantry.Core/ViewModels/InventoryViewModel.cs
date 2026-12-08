using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// ViewModel for the pantry landing page. This is the entry point for the
/// inventory list and the add-ingredient action.
/// </summary>
/// <remarks>
/// Search, category filtering and sorting (SRCH-01..04) run in memory over the rows loaded
/// by <see cref="LoadAsync"/>. <see cref="InventoryItems"/> is the visible, filtered view;
/// the full pantry is kept separately so changing a filter never re-queries the database.
/// </remarks>
public partial class InventoryViewModel : ViewModelBase, INavigationAware
{
    /// <summary>Category picker entry that turns category filtering off.</summary>
    public const string AllCategories = "All categories";

    /// <summary>Category picker entry for ingredients saved without a category.</summary>
    public const string Uncategorized = "Uncategorized";

    private const string EmptyPantryMessage = "Your pantry is empty. Use Add Ingredient to get started.";

    private readonly IInventoryRepository _inventoryRepository;
    private readonly INavigationService _navigation;
    private readonly List<InventoryItemEntity> _allItems = [];
    private bool _isRebuildingCategories;
    private bool _isRebuildingGroups;

    public InventoryViewModel(IInventoryRepository inventoryRepository, INavigationService navigation)
    {
        _inventoryRepository = inventoryRepository;
        _navigation = navigation;
        Title = "Pantry";
        // The view starts empty and fills itself from the database when the page is shown.
        InventoryItems = [];
        InventoryGroups = [];
        SelectedIngredientDetails = EmptyPantryMessage;
        SelectedGroupDetails = string.Empty;
    }

    [ObservableProperty]
    private ObservableCollection<InventoryItemEntity> inventoryItems;

    public ObservableCollection<InventoryGroupViewModel> InventoryGroups { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditIngredientCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditInventoryItemCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelectedInventoryItem))]
    private InventoryItemEntity? selectedInventoryItem;

    [ObservableProperty]
    private string selectedIngredientDetails;

    [ObservableProperty]
    private string selectedGroupDetails;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditIngredientCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditInventoryItemCommand))]
    private InventoryGroupViewModel? selectedInventoryGroup;

    [ObservableProperty]
    private string errorMessage = string.Empty;

    public bool HasSelectedInventoryItem => SelectedInventoryItem is not null;

    public bool HasInventoryItems => HasLoaded && !IsBusy && InventoryItems.Count > 0;

    public bool IsPantryEmpty =>
        HasLoaded && !IsBusy && string.IsNullOrEmpty(ErrorMessage) && _allItems.Count == 0;

    public bool HasNoSearchResults =>
        HasLoaded && !IsBusy && string.IsNullOrEmpty(ErrorMessage) &&
        _allItems.Count > 0 && InventoryItems.Count == 0;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool ShowErrorState => HasError && !HasInventoryItems;

    [ObservableProperty]
    private bool hasLoaded;

    /// <summary>SRCH-01/02: text typed in the search bar, matched against ingredient names.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearFiltersCommand))]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>SRCH-03: <see cref="AllCategories"/>, <see cref="Uncategorized"/>, then each category in the pantry.</summary>
    public ObservableCollection<string> AvailableCategories { get; } = [AllCategories];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearFiltersCommand))]
    public partial string? SelectedCategory { get; set; } = AllCategories;

    /// <summary>SRCH-04: the orderings offered by the sort picker.</summary>
    public IReadOnlyList<InventorySortOption> SortOptions => InventorySortOption.All;

    [ObservableProperty]
    public partial InventorySortOption? SelectedSortOption { get; set; } = InventorySortOption.All[0];

    /// <summary>"12 pantry items", or "Showing 3 of 12 pantry items" while a filter hides rows.</summary>
    public string ResultSummary
    {
        get
        {
            if (_allItems.Count == 0)
                return string.Empty;

            var totalGroups = CountGroups(_allItems);
            var visibleGroups = InventoryGroups.Count;
            var noun = totalGroups == 1 ? "item" : "items";
            return visibleGroups == totalGroups
                ? $"{totalGroups} pantry {noun}"
                : $"Showing {visibleGroups} of {totalGroups} pantry {noun}";
        }
    }

    /// <summary>
    /// Reads the complete pantry inventory from SQLite and refreshes the selected item.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        NotifyInventoryStateChanged();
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
            HasLoaded = true;
            NotifyInventoryStateChanged();
            NotifySelectionCommands();
        }
    }

    [RelayCommand]
    private Task RetryLoadAsync() => LoadAsync();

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
        NotifyInventoryStateChanged();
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
            NotifyInventoryStateChanged();
            NotifySelectionCommands();
        }
    }

    /// <summary>Resets the search text and category filter. The sort order is kept.</summary>
    [RelayCommand(CanExecute = nameof(HasActiveFilters))]
    private void ClearFilters()
    {
        SearchText = string.Empty;
        SelectedCategory = AllCategories;
    }

    private bool HasActiveFilters()
        => !string.IsNullOrWhiteSpace(SearchText) || SelectedCategory is not (null or AllCategories);

    partial void OnSearchTextChanged(string value) => ApplyFilters();

    partial void OnSelectedCategoryChanged(string? value)
    {
        if (_isRebuildingCategories)
            return;

        // A ComboBox bound TwoWay pushes null when its selected entry leaves the list; treat that as "no filter".
        if (value is null)
        {
            SelectedCategory = AllCategories;
            return;
        }

        ApplyFilters();
    }

    partial void OnSelectedSortOptionChanged(InventorySortOption? value) => ApplyFilters();

    private bool CanEditSelectedItem() => !IsBusy && SelectedInventoryItem is not null;

    private void NotifySelectionCommands()
    {
        EditIngredientCommand.NotifyCanExecuteChanged();
        EditInventoryItemCommand.NotifyCanExecuteChanged();
    }

    private async Task RefreshItemsAsync(CancellationToken cancellationToken)
    {
        var items = await _inventoryRepository.GetAllAsync(cancellationToken);
        _allItems.Clear();
        _allItems.AddRange(items);

        RebuildAvailableCategories();
        ApplyFilters();
    }

    /// <summary>
    /// Rebuilds <see cref="InventoryItems"/> from the full pantry using the current search text,
    /// category and sort order, keeping the selected row if it is still visible.
    /// </summary>
    private void ApplyFilters()
    {
        var selectedId = SelectedInventoryItem?.Id;
        IEnumerable<InventoryItemEntity> visible = _allItems;

        var search = SearchText.Trim();
        if (search.Length > 0)
        {
            visible = visible.Where(item =>
                (item.Ingredient?.Name ?? string.Empty).Contains(search, StringComparison.CurrentCultureIgnoreCase));
        }

        if (SelectedCategory is string category && category != AllCategories)
            visible = visible.Where(item => MatchesCategory(item, category));

        // OrderBy is stable, so equal quantities keep the repository's name order.
        visible = SelectedSortOption?.Order switch
        {
            InventorySortOrder.QuantityAscending => visible.OrderBy(item => item.Quantity),
            InventorySortOrder.QuantityDescending => visible.OrderByDescending(item => item.Quantity),
            _ => visible,
        };

        var visibleItems = visible.ToArray();
        InventoryItems.Clear();
        foreach (var item in visibleItems)
            InventoryItems.Add(item);

        var groups = GroupItems(visibleItems).ToArray();
        _isRebuildingGroups = true;
        try
        {
            InventoryGroups.Clear();
            foreach (var group in groups)
                InventoryGroups.Add(group);

            var selectedItem = selectedId is int id
                ? visibleItems.FirstOrDefault(item => item.Id == id)
                : null;
            SelectedInventoryGroup = selectedItem is null
                ? InventoryGroups.FirstOrDefault()
                : InventoryGroups.FirstOrDefault(group => group.Entries.Any(item => item.Id == selectedItem.Id));
            SelectedInventoryItem = selectedItem ?? SelectedInventoryGroup?.Entries.FirstOrDefault();
        }
        finally
        {
            _isRebuildingGroups = false;
        }

        RefreshSelectedIngredientDetails();
        OnPropertyChanged(nameof(ResultSummary));
        NotifyInventoryStateChanged();
    }

    partial void OnErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasError));
        NotifyInventoryStateChanged();
    }

    private void NotifyInventoryStateChanged()
    {
        OnPropertyChanged(nameof(HasInventoryItems));
        OnPropertyChanged(nameof(IsPantryEmpty));
        OnPropertyChanged(nameof(HasNoSearchResults));
        OnPropertyChanged(nameof(ShowErrorState));
    }

    private IEnumerable<InventoryGroupViewModel> GroupItems(IEnumerable<InventoryItemEntity> items)
    {
        var groups = items.GroupBy(item => new { item.IngredientId, item.Unit })
            .Select(group => new InventoryGroupViewModel(group))
            .ToArray();

        return SelectedSortOption?.Order switch
        {
            InventorySortOrder.QuantityAscending => groups
                .OrderBy(group => group.TotalQuantity)
                .ThenBy(group => group.IngredientName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(group => group.Unit),
            InventorySortOrder.QuantityDescending => groups
                .OrderByDescending(group => group.TotalQuantity)
                .ThenBy(group => group.IngredientName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(group => group.Unit),
            _ => groups
                .OrderBy(group => group.IngredientName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(group => group.Unit)
        };
    }

    private static int CountGroups(IEnumerable<InventoryItemEntity> items)
        => items.Select(item => (item.IngredientId, item.Unit)).Distinct().Count();

    private static bool MatchesCategory(InventoryItemEntity item, string category)
    {
        var itemCategory = item.Ingredient?.Category?.Trim();
        if (string.IsNullOrEmpty(itemCategory))
            return category == Uncategorized;

        return string.Equals(itemCategory, category, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>
    /// Categories are free text, so "dairy" and "Dairy" are listed once. Keeps the current
    /// choice if that category still exists, otherwise falls back to <see cref="AllCategories"/>.
    /// </summary>
    private void RebuildAvailableCategories()
    {
        var categories = _allItems
            .Select(item => item.Ingredient?.Category?.Trim())
            .OfType<string>()
            .Where(category => category.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var hasUncategorized = _allItems.Any(item => string.IsNullOrWhiteSpace(item.Ingredient?.Category));
        var previous = SelectedCategory;

        _isRebuildingCategories = true;
        try
        {
            AvailableCategories.Clear();
            AvailableCategories.Add(AllCategories);
            if (hasUncategorized && !categories.Contains(Uncategorized, StringComparer.CurrentCultureIgnoreCase))
                AvailableCategories.Add(Uncategorized);
            foreach (var category in categories)
                AvailableCategories.Add(category);

            SelectedCategory = AvailableCategories.FirstOrDefault(category =>
                string.Equals(category, previous, StringComparison.CurrentCultureIgnoreCase)) ?? AllCategories;
        }
        finally
        {
            _isRebuildingCategories = false;
        }
    }

    partial void OnSelectedInventoryItemChanged(InventoryItemEntity? value)
    {
        RefreshSelectedIngredientDetails();
        if (_isRebuildingGroups)
            return;

        // The details ListView can clear its TwoWay SelectedItem while its ItemsSource
        // is refreshed on return to this cached page. Keep a selected group actionable.
        if (value is null)
        {
            if (SelectedInventoryGroup is { Entries.Count: > 0 } group)
                SelectedInventoryItem = group.Entries[0];

            return;
        }

        SelectedInventoryGroup = InventoryGroups.FirstOrDefault(group =>
            group.Entries.Any(entry => entry.Id == value.Id));
    }

    partial void OnSelectedInventoryGroupChanged(InventoryGroupViewModel? value)
    {
        if (_isRebuildingGroups)
            return;

        var selectedId = SelectedInventoryItem?.Id;
        SelectedInventoryItem = value?.Entries.FirstOrDefault(item => item.Id == selectedId)
            ?? value?.Entries.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedGroupDetails));
    }

    /// <summary>
    /// Keeps the detail panel in sync with the currently selected inventory row.
    /// </summary>
    private void RefreshSelectedIngredientDetails()
    {
        SelectedGroupDetails = SelectedInventoryGroup is { } group
            ? $"{group.IngredientName}\nTotal: {group.TotalQuantityText}\n{group.EntryCountText} across {group.StorageSummary.ToLowerInvariant()}"
            : string.Empty;

        if (SelectedInventoryItem is null)
        {
            SelectedIngredientDetails = _allItems.Count == 0
                ? EmptyPantryMessage
                : InventoryItems.Count == 0
                    ? "No pantry items match your search or filters."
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