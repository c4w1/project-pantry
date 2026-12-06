using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class AddRecipeDialog : ContentDialog
{
    public AddRecipeViewModel ViewModel { get; }

    public AddRecipeDialog()
    {
        ViewModel = App.GetService<AddRecipeViewModel>();   // must come first
        InitializeComponent();
    }

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            if (!await ViewModel.TryBuildAsync())
            {
                args.Cancel = true;
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnRemoveIngredientClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ManualIngredientViewModel item)
        {
            ViewModel.RemoveIngredientCommand.Execute(item);
        }
    }

    private void OnRemoveStepClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ManualStepViewModel item)
        {
            ViewModel.RemoveStepCommand.Execute(item);
        }
    }

    private void OnUnitGotFocus(object sender, RoutedEventArgs e)
    {
        // Show the full list of units as soon as the user clicks into the box
        if (sender is AutoSuggestBox box && box.DataContext is ManualIngredientViewModel item)
        {
            box.ItemsSource = item.SuggestedUnits;
            box.IsSuggestionListOpen = true;
        }
    }

    private void OnUnitTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // Filter the dropdown list as the user types
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput && sender.DataContext is ManualIngredientViewModel item)
        {
            var input = sender.Text.Trim();
            
            if (string.IsNullOrEmpty(input))
            {
                sender.ItemsSource = item.SuggestedUnits;
            }
            else
            {
                sender.ItemsSource = item.SuggestedUnits
                    .Where(u => u.Contains(input, StringComparison.CurrentCultureIgnoreCase))
                    .ToList();
            }
        }
    }
}