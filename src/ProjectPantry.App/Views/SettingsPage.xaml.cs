using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class SettingsPage : Page
{
    private readonly SettingsViewModel _viewModel;

    public SettingsPage()
    {
        InitializeComponent();

        _viewModel = App.GetService<SettingsViewModel>();
        DataContext = _viewModel;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        await _viewModel.LoadAsync();

        ApiKeyPasswordBox.Password = _viewModel.ApiKey;
    }

    private void AiProviderComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.LoadApiKeyForSelectedProvider();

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
}