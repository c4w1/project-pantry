using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class InventoryPage : Page
{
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