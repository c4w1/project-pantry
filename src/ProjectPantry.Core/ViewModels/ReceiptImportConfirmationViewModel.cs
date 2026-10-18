using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

public sealed record ReceiptImportConfirmation(
    int InventoryItemsAdded,
    int HistoryOnlyItems);

public sealed class ReceiptImportConfirmationViewModel
    : ViewModelBase, INavigationAware
{
    public int InventoryItemsAdded { get; private set; }

    public int HistoryOnlyItems { get; private set; }

    public string SummaryMessage =>
        $"{InventoryItemsAdded} item{(InventoryItemsAdded == 1 ? "" : "s")} added to your pantry.";

    public string HistoryMessage =>
        HistoryOnlyItems == 0
            ? "No items were skipped from inventory."
            : $"{HistoryOnlyItems} item{(HistoryOnlyItems == 1 ? "" : "s")} were kept in purchase history only.";

    public ReceiptImportConfirmationViewModel()
    {
        Title = "Import Complete";
    }

    public void OnNavigatedTo(object? parameter)
    {
        if (parameter is not ReceiptImportConfirmation confirmation)
        {
            InventoryItemsAdded = 0;
            HistoryOnlyItems = 0;
            return;
        }

        InventoryItemsAdded = confirmation.InventoryItemsAdded;
        HistoryOnlyItems = confirmation.HistoryOnlyItems;
    }
}