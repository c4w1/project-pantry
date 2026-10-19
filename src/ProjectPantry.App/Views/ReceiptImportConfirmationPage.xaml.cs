using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class ReceiptImportConfirmationPage : Page
{
    public ReceiptImportConfirmationViewModel ViewModel { get; }

    public ReceiptImportConfirmationPage()
    {
        ViewModel =
            App.GetService<ReceiptImportConfirmationViewModel>();

        InitializeComponent();

        DataContext = ViewModel;
    }

    protected override void OnNavigatedTo(
        NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        ViewModel.OnNavigatedTo(e.Parameter);
    }

    private void BackToPantryButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        App.GetService<INavigationService>()
            .NavigateTo<InventoryViewModel>();
    }

    private void ImportAnotherButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        App.GetService<INavigationService>()
            .NavigateTo<ReceiptImportReviewViewModel>();
    }
}