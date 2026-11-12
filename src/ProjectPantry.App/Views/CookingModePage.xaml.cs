using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class CookingModePage : Page
{
    public CookingModeViewModel ViewModel { get; }

    public CookingModePage()
    {
        ViewModel = App.GetService<CookingModeViewModel>();
        InitializeComponent();

        ViewModel.ExitRequested += OnExitRequested;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.OnNavigatedTo(e.Parameter);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        // Releases the display request and unhooks the store event. INavigationAware has no
        // OnNavigatedFrom, so this is page-side plumbing, like the file picker in REC-02.
        ViewModel.ExitRequested -= OnExitRequested;
        ViewModel.Detach();
    }

    private void OnExitRequested(object? sender, EventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }
}