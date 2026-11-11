using CommunityToolkit.Mvvm.ComponentModel;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

public sealed record ReceiptImportConfirmation(
    int InventoryItemsAdded,
    int HistoryOnlyItems);

public partial class ReceiptImportConfirmationViewModel
    : ViewModelBase, INavigationAware
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryMessage))]
    public partial int InventoryItemsAdded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryMessage))]
    public partial int HistoryOnlyItems { get; set; }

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

        InventoryItemsAdded =
            confirmation.InventoryItemsAdded;

        HistoryOnlyItems =
            confirmation.HistoryOnlyItems;
    }
}