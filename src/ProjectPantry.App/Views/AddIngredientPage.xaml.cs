using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class AddIngredientPage : Page
{
    public AddIngredientViewModel ViewModel { get; }

    public AddIngredientPage()
    {
        // Resolve BEFORE InitializeComponent(): x:Bind evaluates during initialization.
        ViewModel = App.GetService<AddIngredientViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        (ViewModel as INavigationAware)?.OnNavigatedTo(e.Parameter);
    }

    private void AddAnotherIngredientButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ResetForAnotherIngredient();

        FormScrollViewer.ChangeView(
            horizontalOffset: null,
            verticalOffset: 0,
            zoomFactor: null,
            disableAnimation: false);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        // A detail page should return cleanly to the pantry list without creating a
        // duplicate entry in the shell back stack.
        App.GetService<INavigationService>().GoBack();
    }
}