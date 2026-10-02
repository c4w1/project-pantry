// src/ProjectPantry.App/Views/DashboardPage.xaml.cs
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class DashboardPage : Page
{
    public DashboardViewModel ViewModel { get; }

    public DashboardPage()
    {
        // Resolve BEFORE InitializeComponent(). x:Bind generates code that reads
        // ViewModel during initialization; resolving after produces a null-ref
        // inside generated code with an unhelpful stack, and — because this runs
        // under Frame.Navigate across the WinRT boundary — it surfaces as a stowed
        // exception (exit code 0xC000027B), not a readable managed error.
        ViewModel = App.GetService<DashboardViewModel>();
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // Forwards to the ViewModel so counts refresh when the user comes back from
        // Pantry. The ViewModel never sees NavigationEventArgs — it only implements
        // the Core-side INavigationAware, which keeps it testable.
        (ViewModel as INavigationAware)?.OnNavigatedTo(e.Parameter);
    }
}
