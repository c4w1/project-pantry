using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

public partial class ReceiptImportReviewViewModel
    : ViewModelBase, INavigationAware
{
    private readonly IReceiptInventoryImporter _inventoryImporter;
    private readonly INavigationService _navigationService;
    private readonly ILogger<ReceiptImportReviewViewModel> _logger;

    private Guid _receiptId;
    private Guid _importId;

    private RetailerIdentificationResult? _retailer;

    public ReceiptImportReviewViewModel(
        IReceiptInventoryImporter inventoryImporter,
        INavigationService navigationService,
        ILogger<ReceiptImportReviewViewModel> logger)
    {
        _inventoryImporter = inventoryImporter;
        _navigationService = navigationService;
        _logger = logger;

        Title = "Review Receipt Import";

        AvailableUnits =
            Enum.GetValues<MeasurementUnit>();

        Items.CollectionChanged +=
            OnItemsCollectionChanged;
    }

    public IReadOnlyList<MeasurementUnit> AvailableUnits { get; }

    public ObservableCollection<ReceiptImportReviewItem> Items { get; } = [];

    [ObservableProperty]
    public partial string ConfirmationMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsApproved { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RetailerDisplayName { get; set; } = "Unrecognized retailer";

    public bool HasError =>
        !string.IsNullOrWhiteSpace(
            ErrorMessage);

    public int SelectedItemCount =>
        Items.Count(item =>
            item.IncludeInInventory);

    public string ReviewSummary
    {
        get
        {
            var itemWord =
                Items.Count == 1
                    ? "item"
                    : "items";

            return
                $"{Items.Count} {itemWord} found • {SelectedItemCount} selected for pantry";
        }
    }

    public void OnNavigatedTo(
        object? parameter)
    {
        Items.Clear();

        ErrorMessage =
            string.Empty;

        ConfirmationMessage =
            string.Empty;

        IsApproved =
            false;

        _retailer =
            null;

        RetailerDisplayName =
            "Unrecognized retailer";

        if (parameter is not
            ClassifiedReceipt receipt)
        {
            ErrorMessage =
                "There is no classified receipt to review. Start a new receipt import first.";

            return;
        }

        _receiptId =
            receipt.ReceiptId;

        _importId =
            Guid.NewGuid();

        _retailer =
            receipt.Retailer;

        if (_retailer?.Status ==
                RetailerIdentificationStatus.Identified &&
            !string.IsNullOrWhiteSpace(
                _retailer.NormalizedName))
        {
            RetailerDisplayName =
                _retailer.NormalizedName;
        }

        foreach (var entry
                 in receipt.Entries)
        {
            Items.Add(
                new ReceiptImportReviewItem(
                    entry));
        }

        if (Items.Count == 0)
        {
            ErrorMessage =
                "No receipt items were available for import.";
        }

        NotifyReviewSummaryChanged();
    }

    [RelayCommand]
    private async Task ApproveImportAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage =
            string.Empty;

        ConfirmationMessage =
            string.Empty;

        if (_receiptId ==
            Guid.Empty)
        {
            ErrorMessage =
                "The receipt information is missing. Start the receipt import again.";

            return;
        }

        var selectedItems =
            Items
                .Where(item =>
                    item.IncludeInInventory)
                .ToList();

        if (selectedItems.Count == 0)
        {
            ErrorMessage =
                "Select at least one ingredient before approving the import.";

            return;
        }

        if (selectedItems.Any(item =>
                string.IsNullOrWhiteSpace(
                    item.IngredientName)))
        {
            ErrorMessage =
                "Every selected item must have an ingredient name.";

            return;
        }

        if (selectedItems.Any(item =>
                item.Quantity <= 0))
        {
            ErrorMessage =
                "Every selected item must have a quantity greater than zero.";

            return;
        }

        if (selectedItems.Any(item =>
                item.Unit is null))
        {
            ErrorMessage =
                "Every selected item must have a measurement unit.";

            return;
        }

        try
        {
            IsBusy = true;
            IsApproved = false;

            ConfirmationMessage =
                "Importing ingredients...";

            var entries =
                Items
                    .Select(item =>
                        item.ToContract())
                    .ToList();

            var request =
                new ReceiptInventoryImportRequest(
                    ImportId: _importId,
                    ReceiptId: _receiptId,
                    Entries: entries,
                    PurchaseDate:
                        DateOnly.FromDateTime(
                            DateTime.Today),
                    Retailer: _retailer);

            var result =
                await _inventoryImporter
                    .ImportAsync(request);

            if (result.Status ==
                ReceiptInventoryImportStatus.Imported)
            {
                var createdCount =
                    result.InventoryChanges.Count(
                        change =>
                            change.Action is
                                InventoryImportAction.InventoryRowCreated
                                or
                                InventoryImportAction.InventoryRowUpdated);

                var historyOnlyCount =
                    result.InventoryChanges.Count(
                        change =>
                            change.Action !=
                                InventoryImportAction.InventoryRowCreated
                            &&
                            change.Action !=
                                InventoryImportAction.InventoryRowUpdated);

                IsApproved = true;

                _navigationService.NavigateTo<
                    ReceiptImportConfirmationViewModel>(
                    new ReceiptImportConfirmation(
                        createdCount,
                        historyOnlyCount));

                return;
            }

            if (result.Status ==
                ReceiptInventoryImportStatus.AlreadyImported)
            {
                ErrorMessage =
                    "This receipt has already been imported. Check Receipt History or return to the Pantry to see the saved items.";

                return;
            }

            if (result.Status ==
                ReceiptInventoryImportStatus.ValidationFailed)
            {
                ErrorMessage =
                    BuildIssueMessage(
                        "The receipt could not be imported because some information is invalid.",
                        result);

                return;
            }

            if (result.Status ==
                ReceiptInventoryImportStatus.IdempotencyConflict)
            {
                ErrorMessage =
                    BuildIssueMessage(
                        "This import conflicts with an earlier import.",
                        result);

                return;
            }

            ErrorMessage =
                BuildIssueMessage(
                    "The receipt import failed.",
                    result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Receipt import failed for receipt {ReceiptId}", _receiptId);
            IsApproved =
                false;

            ErrorMessage =
                "The receipt import didn't complete. Your reviewed items are still here; check them and select Approve Import to try again.";
        }
        finally
        {
            IsBusy =
                false;
        }
    }

    private void OnItemsCollectionChanged(
        object? sender,
        NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (
                ReceiptImportReviewItem item
                in e.OldItems)
            {
                item.PropertyChanged -=
                    OnReviewItemPropertyChanged;
            }
        }

        if (e.NewItems is not null)
        {
            foreach (
                ReceiptImportReviewItem item
                in e.NewItems)
            {
                item.PropertyChanged +=
                    OnReviewItemPropertyChanged;
            }
        }

        NotifyReviewSummaryChanged();
    }

    private void OnReviewItemPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName ==
            nameof(
                ReceiptImportReviewItem
                    .IncludeInInventory))
        {
            NotifyReviewSummaryChanged();
        }
    }

    private void NotifyReviewSummaryChanged()
    {
        OnPropertyChanged(
            nameof(SelectedItemCount));

        OnPropertyChanged(
            nameof(ReviewSummary));
    }

    private static string BuildIssueMessage(
        string heading,
        ReceiptInventoryImportResult result)
    {
        if (result.Issues.Count == 0)
        {
            return heading;
        }

        var issueText =
            string.Join(
                " ",
                result.Issues.Select(
                    issue =>
                        issue.Message));

        return $"{heading} {issueText}";
    }
}

public partial class ReceiptImportReviewItem
    : ObservableObject
{
    private readonly ReceiptIngredientEntry _originalEntry;
    private readonly string _originalIngredientName;

    public ReceiptImportReviewItem(
        ReceiptIngredientEntry entry)
    {
        _originalEntry =
            entry;

        EntryId =
            entry.EntryId;

        ReceiptDescription =
            entry.ReceiptDescription;

        IngredientName =
            entry.IngredientName ??
            string.Empty;

        _originalIngredientName =
            IngredientName;

        Quantity =
            entry.Quantity.HasValue
                ? (double)entry.Quantity.Value
                : 0;

        Unit =
            entry.Unit;

        IncludeInInventory =
            entry.IncludeInInventory;
    }

    public Guid EntryId { get; }

    public string ReceiptDescription { get; }

    [ObservableProperty]
    public partial string IngredientName { get; set; }

    [ObservableProperty]
    public partial double Quantity { get; set; }

    [ObservableProperty]
    public partial MeasurementUnit? Unit { get; set; }

    [ObservableProperty]
    public partial bool IncludeInInventory { get; set; }

    public ReceiptIngredientEntry ToContract()
    {
        var normalizedName =
            string.IsNullOrWhiteSpace(
                IngredientName)
                ? null
                : IngredientName.Trim();

        var status =
            _originalEntry.Status;

        if (!string.Equals(
                normalizedName,
                _originalIngredientName,
                StringComparison.OrdinalIgnoreCase))
        {
            status =
                string.IsNullOrWhiteSpace(
                    normalizedName)
                    ? ReceiptIngredientStatus.Unresolved
                    : ReceiptIngredientStatus.UserCorrected;
        }

        decimal? quantity =
            Quantity > 0
                ? (decimal)Quantity
                : null;

        MeasurementUnit? unit =
            quantity.HasValue
                ? Unit
                : null;

        return _originalEntry with
        {
            Status =
                status,

            IngredientName =
                normalizedName,

            Quantity =
                quantity,

            Unit =
                unit,

            IncludeInInventory =
                IncludeInInventory
        };
    }
}