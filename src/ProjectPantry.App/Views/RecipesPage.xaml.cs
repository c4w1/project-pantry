using Microsoft.UI.Xaml;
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

    private void RecipeCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RecipeItemViewModel recipe })
            ViewModel.OpenRecipeCommand.Execute(recipe);
    }
}
