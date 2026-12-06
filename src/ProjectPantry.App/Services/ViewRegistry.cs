using ProjectPantry.App.Views;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Services;

public static class ViewRegistry
{
    public static void RegisterViews(
        NavigationService navigation)
    {
        navigation.Register<DashboardViewModel, DashboardPage>();
        navigation.Register<InventoryViewModel, InventoryPage>();   // PAN-08 fills in the content
        navigation.Register<ReceiptHistoryViewModel, ReceiptHistoryPage>();
        navigation.Register<AddIngredientViewModel, AddIngredientPage>();
        navigation.Register<EditIngredientViewModel, EditIngredientPage>();
        navigation.Register<EditInventoryItemViewModel, EditInventoryItemPage>();
        navigation.Register<SettingsViewModel, SettingsPage>();     // SET-01 fills in the content
        navigation.Register<ReceiptUploadViewModel, ReceiptUploadPage>();
        navigation.Register<ReceiptImportReviewViewModel, ReceiptImportReviewPage>();
        navigation.Register<ReceiptImportConfirmationViewModel, ReceiptImportConfirmationPage>();
        navigation.Register<IngredientClassificationViewModel, IngredientClassificationPage>();   // UI-08
        navigation.Register<RecipeGenerationViewModel, RecipesPage>();
        navigation.Register<RecipeDetailViewModel, RecipeDetailPage>();
        navigation.Register<CookingModeViewModel, CookingModePage>();
        navigation.Register<SavedRecipesViewModel, SavedRecipesPage>();
    }
}
