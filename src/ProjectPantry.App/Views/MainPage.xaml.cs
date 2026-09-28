using Microsoft.UI.Xaml.Controls;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class MainPage : Page
{
    /// <summary>
    /// The ViewModel this View binds to. Created directly for now; once dependency
    /// injection is set up (APP-05) it should be resolved from the service provider.
    /// </summary>
    public MainViewModel ViewModel { get; } = new();

    public MainPage()
    {
        InitializeComponent();
    }
}
