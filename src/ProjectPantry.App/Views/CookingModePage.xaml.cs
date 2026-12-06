using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class CookingModePage : Page
{
    private bool _finishDialogOpen;

    public CookingModeViewModel ViewModel { get; }

    public CookingModePage()
    {
        ViewModel = App.GetService<CookingModeViewModel>();
        InitializeComponent();

        ViewModel.ExitRequested += OnExitRequested;
        ViewModel.FinishDialogRequested += OnFinishDialogRequested;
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
        ViewModel.FinishDialogRequested -= OnFinishDialogRequested;
        ViewModel.Detach();
    }

    private void OnExitRequested(object? sender, EventArgs e)
    {
        if (Frame.CanGoBack)
        {
            Frame.GoBack();
        }
    }

    private async void OnFinishDialogRequested(object? sender, EventArgs e)
    {
        // A second ContentDialog.ShowAsync while one is open throws.
        if (_finishDialogOpen)
        {
            return;
        }

        _finishDialogOpen = true;

        try
        {
            FinishDialog.XamlRoot = XamlRoot;   // required for a dialog declared in a page in WinUI 3

            var result = await FinishDialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                ViewModel.CompleteFinishing();
            }
        }
        finally
        {
            _finishDialogOpen = false;
        }
    }

    private async void OnFinishDialogPrimaryClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // The deferral keeps the dialog open while the pantry is written. If the write fails the
        // dialog stays up with its own error bar and the user's amounts intact.
        var deferral = args.GetDeferral();

        try
        {
            args.Cancel = !await ViewModel.Finish.ApplyAsync();
        }
        finally
        {
            deferral.Complete();
        }
    }
}