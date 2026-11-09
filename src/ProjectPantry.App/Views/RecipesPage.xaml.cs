using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class RecipesPage : Page
{
    public RecipeGenerationViewModel ViewModel { get; }

    public RecipesPage()
    {
        ViewModel = App.GetService<RecipeGenerationViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.OnNavigatedTo(e.Parameter);
    }
}
