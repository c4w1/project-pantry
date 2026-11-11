using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class ReceiptImportReviewPage : Page
{
    public ReceiptImportReviewViewModel ViewModel { get; }

    public ReceiptImportReviewPage()
    {
        ViewModel =
            App.GetService<ReceiptImportReviewViewModel>();

        InitializeComponent();
    }

    protected override void OnNavigatedTo(
        NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        ViewModel.OnNavigatedTo(e.Parameter);
    }

    private void BackButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        App.GetService<INavigationService>().GoBack();
    }
}