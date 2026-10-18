using ProjectPantry.App.Views;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Services;

public static class ViewRegistry
{
    public static void RegisterViews(
        NavigationService navigation)
    {
        navigation.Register<
            DashboardViewModel,
            DashboardPage>();

        navigation.Register<
            InventoryViewModel,
            InventoryPage>();

        navigation.Register<
            AddIngredientViewModel,
            AddIngredientPage>();

        navigation.Register<
            EditIngredientViewModel,
            EditIngredientPage>();

        navigation.Register<
            EditInventoryItemViewModel,
            EditInventoryItemPage>();

        navigation.Register<
            SettingsViewModel,
            SettingsPage>();

        navigation.Register<
            ReceiptImportReviewViewModel,
            ReceiptImportReviewPage>();

        navigation.Register<
            ReceiptImportConfirmationViewModel,
            ReceiptImportConfirmationPage>();
    }
}