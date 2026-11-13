using Microsoft.UI.Xaml.Controls;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class AddRecipeDialog : ContentDialog
{
    public AddRecipeViewModel ViewModel { get; }

    public AddRecipeDialog()
    {
        ViewModel = App.GetService<AddRecipeViewModel>();   // must come first, before InitializeComponent()
        InitializeComponent();
    }

    // Checks the form before the dialog closes. Cancelling keeps the dialog open with what the user typed.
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
}