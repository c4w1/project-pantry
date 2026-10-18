// src/ProjectPantry.App/Services/ViewRegistry.cs
using ProjectPantry.App.Views;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Services;

/// <summary>
/// The one place ViewModel to Page pairs are declared.
///
/// ADDING A DESTINATION: add exactly one line to RegisterViews(). Do not use a
/// switch or if/else chain here — three lanes are adding destinations in parallel
/// on day 5 and adjacent one-line additions merge cleanly, branching logic does not.
/// </summary>
public static class ViewRegistry
{
    public static void RegisterViews(NavigationService navigation)
    {
        navigation.Register<DashboardViewModel, DashboardPage>();
        navigation.Register<InventoryViewModel, InventoryPage>();   // PAN-08 fills in the content
        navigation.Register<ReceiptHistoryViewModel, ReceiptHistoryPage>();
        navigation.Register<AddIngredientViewModel, AddIngredientPage>();
        navigation.Register<EditIngredientViewModel, EditIngredientPage>();
        navigation.Register<EditInventoryItemViewModel, EditInventoryItemPage>();
        navigation.Register<SettingsViewModel, SettingsPage>();     // SET-01 fills in the content
        navigation.Register<ReceiptUploadViewModel, ReceiptUploadPage>();
    }
}
