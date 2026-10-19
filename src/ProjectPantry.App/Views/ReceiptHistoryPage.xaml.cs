using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class ReceiptHistoryPage : Page
{
    public ReceiptHistoryViewModel ViewModel { get; }

    public ReceiptHistoryPage()
    {
        NavigationCacheMode = NavigationCacheMode.Required;
        ViewModel = App.GetService<ReceiptHistoryViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.OnNavigatedTo(e.Parameter);
    }
}