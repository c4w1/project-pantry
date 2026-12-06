using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class SettingsPage : Page
{
    private readonly SettingsViewModel _viewModel;
    private bool _isResultDialogOpen;

    public SettingsPage()
    {
        InitializeComponent();

        _viewModel = App.GetService<SettingsViewModel>();
        DataContext = _viewModel;
        _viewModel.ConnectionTested += ViewModel_ConnectionTested;
    }

    private async void ViewModel_ConnectionTested(object? sender, ConnectionTestFeedback feedback)
    {
        // WinUI allows one ContentDialog at a time; a second ShowAsync throws.
        if (_isResultDialogOpen || XamlRoot is null)
        {
            return;
        }

        _isResultDialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = feedback.Title,
                Content = new TextBlock
                {
                    Text = feedback.Message,
                    TextWrapping = TextWrapping.Wrap
                },
                CloseButtonText = "OK",
                DefaultButton = ContentDialogButton.Close
            };

            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            // The inline status text already shows the result.
            App.GetService<ILogger<SettingsPage>>().LogWarning(ex, "Could not show the connection test result");
        }
        finally
        {
            _isResultDialogOpen = false;
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        try
        {
            await _viewModel.LoadAsync();

            ApiKeyPasswordBox.Password = _viewModel.ApiKey;
        }
        catch (Exception ex)
        {
            // async void: an exception escaping from here would end the app.
            _viewModel.ReportLoadFailure(ex);
        }
    }

    private async void AiProviderComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        try
        {
            await _viewModel.LoadApiKeyForSelectedProviderAsync();
        }
        catch (Exception ex)
        {
            _viewModel.ReportLoadFailure(ex);
        }

        ApiKeyPasswordBox.Password = _viewModel.ApiKey;
    }

    private void ApiKeyPasswordBox_PasswordChanged(
        object sender,
        RoutedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.ApiKey = ApiKeyPasswordBox.Password;
    }

    private void ThemeComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedValue: string preference })
        {
            ((global::ProjectPantry.App.MainWindow)App.MainWindow).ApplyTheme(preference);
        }
    }
}
