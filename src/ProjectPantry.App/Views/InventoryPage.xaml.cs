using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class InventoryPage : Page
{
    private const double WideLayoutBreakpoint = 1000;
    private bool _isDeleteDialogOpen;

    public InventoryViewModel ViewModel { get; }

    public InventoryPage()
    {
        // Keep the transient ViewModel with this page so its selected row survives editor navigation.
        NavigationCacheMode = NavigationCacheMode.Required;

        // Resolve BEFORE InitializeComponent(): x:Bind evaluates during initialization.
        ViewModel = App.GetService<InventoryViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    private void LayoutRoot_SizeChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        var isWide = e.NewSize.Width >= WideLayoutBreakpoint;

        InventoryColumn.Width = new GridLength(isWide ? 2 : 1, GridUnitType.Star);
        DetailsColumn.Width = isWide
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(0);
        InventoryRow.Height = GridLength.Auto;
        DetailsRow.Height = GridLength.Auto;

        Grid.SetColumnSpan(HeaderPanel, isWide ? 1 : 2);
        Grid.SetRow(ActionsPanel, isWide ? 0 : 1);
        Grid.SetColumn(ActionsPanel, isWide ? 1 : 0);
        Grid.SetColumnSpan(ActionsPanel, isWide ? 1 : 2);
        ActionsPanel.HorizontalAlignment = isWide
            ? Microsoft.UI.Xaml.HorizontalAlignment.Right
            : Microsoft.UI.Xaml.HorizontalAlignment.Left;

        Grid.SetRow(FiltersPanel, isWide ? 1 : 2);
        Grid.SetColumnSpan(FiltersPanel, 2);

        Grid.SetRow(InventoryCard, isWide ? 2 : 3);
        Grid.SetColumnSpan(InventoryCard, isWide ? 1 : 2);
        Grid.SetRow(DetailsCard, isWide ? 2 : 4);
        Grid.SetColumn(DetailsCard, isWide ? 1 : 0);
        Grid.SetColumnSpan(DetailsCard, isWide ? 1 : 2);

        FilterRowOne.Height = GridLength.Auto;
        FilterRowTwo.Height = isWide ? new GridLength(0) : GridLength.Auto;
        FilterRowThree.Height = isWide ? new GridLength(0) : GridLength.Auto;
        FilterColumnOne.Width = new GridLength(1, GridUnitType.Star);
        FilterColumnTwo.Width = isWide
            ? GridLength.Auto
            : new GridLength(1, GridUnitType.Star);
        FilterColumnThree.Width = isWide ? GridLength.Auto : new GridLength(0);
        FilterColumnFour.Width = isWide ? GridLength.Auto : new GridLength(0);
        FilterColumnFive.Width = isWide ? GridLength.Auto : new GridLength(0);

        Grid.SetRow(SearchBox, 0);
        Grid.SetColumn(SearchBox, 0);
        Grid.SetColumnSpan(SearchBox, isWide ? 1 : 2);
        Grid.SetRow(CategoryFilter, isWide ? 0 : 1);
        Grid.SetColumn(CategoryFilter, isWide ? 1 : 0);
        Grid.SetRow(SortFilter, isWide ? 0 : 1);
        Grid.SetColumn(SortFilter, isWide ? 2 : 1);
        Grid.SetRow(ClearFiltersButton, isWide ? 0 : 2);
        Grid.SetColumn(ClearFiltersButton, isWide ? 3 : 0);
        Grid.SetRow(ResultSummaryText, isWide ? 0 : 2);
        Grid.SetColumn(ResultSummaryText, isWide ? 4 : 1);
        CategoryFilter.MinWidth = isWide ? 160 : 0;
        SortFilter.MinWidth = isWide ? 190 : 0;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        (ViewModel as INavigationAware)?.OnNavigatedTo(e.Parameter);
    }

    private void InventoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (InventoryList.SelectedItem is InventoryItemEntity selected)
        {
            ViewModel.SelectedInventoryItem = selected;
        }
    }

    private void ImportReceiptButton_Click(
        object sender,
        Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        App.GetService<INavigationService>()
            .NavigateTo<ReceiptUploadViewModel>();
    }

    private async void DeleteButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        var item = ViewModel.SelectedInventoryItem;
        if (item is null || ViewModel.IsBusy || _isDeleteDialogOpen)
            return;

        // Capture the selected row before showing the dialog so a later selection change
        // cannot cause confirmation for one item to delete another.
        var itemId = item.Id;
        var ingredientName = item.Ingredient?.Name ?? "this ingredient";
        _isDeleteDialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = $"Remove {ingredientName} from pantry?",
                Content = "This removes only this pantry entry. The ingredient remains in the catalog.",
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                await ViewModel.DeleteInventoryItemAsync(itemId);
        }
        catch (Exception ex)
        {
            App.GetService<ILogger<InventoryPage>>().LogError(ex, "The delete confirmation failed");
            ViewModel.ErrorMessage = "The delete confirmation could not be opened. Please try again.";
        }
        finally
        {
            _isDeleteDialogOpen = false;
        }
    }
}