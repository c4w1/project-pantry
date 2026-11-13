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
        // Cached so the results survive opening a recipe and coming back. They cost the user money and
        // aren't saved anywhere else.
        NavigationCacheMode = NavigationCacheMode.Required;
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

    private async void AddRecipe_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddRecipeDialog { XamlRoot = XamlRoot };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && dialog.ViewModel.Result is { } recipe)
        {
            ViewModel.AddRecipe(recipe);
        }
    }
}
