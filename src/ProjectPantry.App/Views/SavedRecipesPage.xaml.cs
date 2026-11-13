using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class SavedRecipesPage : Page
{
    public SavedRecipesViewModel ViewModel { get; }

    public SavedRecipesPage()
    {
        NavigationCacheMode = NavigationCacheMode.Required;
        ViewModel = App.GetService<SavedRecipesViewModel>();
        DataContext = ViewModel;
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.OnNavigatedTo(e.Parameter);
    }

    private void SavedRecipeCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SavedRecipeItemViewModel recipe })
            ViewModel.OpenRecipeCommand.Execute(recipe);
    }
}
