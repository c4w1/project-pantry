using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

public partial class ReceiptImportReviewViewModel : ViewModelBase, INavigationAware
{
    private const string AlreadyImportedMessage =
        "This receipt has already been imported. Check Receipt History or return to the Pantry to see the saved items.";

    private readonly IReceiptInventoryImporter _inventoryImporter;
    private readonly INavigationService _navigationService;
    private readonly ILogger<ReceiptImportReviewViewModel> _logger;

    private readonly Guid _importId = Guid.NewGuid();
    private Guid _receiptId;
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
        Items.CollectionChanged += OnItemsCollectionChanged;
    }

    private const string UnrecognizedRetailer = "Unrecognized retailer";

    public ObservableCollection<ReceiptImportReviewItem> Items { get; } = [];

    /// <summary>The store the receipt came from, as shown above the items.</summary>
    [ObservableProperty]
    public partial string RetailerDisplayName { get; set; } = UnrecognizedRetailer;

    public int SelectedItemCount => Items.Count(item => item.IncludeInInventory);

    public string ReviewSummary =>
        $"{Items.Count} {(Items.Count == 1 ? "item" : "items")} found • {SelectedItemCount} selected for pantry";

    [ObservableProperty]
    public partial string ConfirmationMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsApproved { get; set; }

    /// <summary>The receipt is already in the import ledger, so approving again would do nothing.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApproveImportCommand))]
    public partial bool IsAlreadyImported { get; set; }

    /// <summary>Starts as today. Cleared means unknown, which the import contract allows.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? PurchaseDate { get; set; }

    public void OnNavigatedTo(object? parameter)
    {
        Items.Clear();
        ConfirmationMessage = string.Empty;
        IsApproved = false;
        IsAlreadyImported = false;
        PurchaseDate = new DateTimeOffset(DateTime.Today);
        _retailer = null;
        RetailerDisplayName = UnrecognizedRetailer;

        if (parameter is not ClassifiedReceipt receipt || receipt.ReceiptId == Guid.Empty || receipt.Entries.Count == 0)
        {
            _receiptId = Guid.Empty;
            ConfirmationMessage = "There are no classified receipt items to review. Scan a receipt first.";
            return;
        }

        _receiptId = receipt.ReceiptId;
        _retailer = receipt.Retailer;
        if (_retailer?.Status == RetailerIdentificationStatus.Identified
            && !string.IsNullOrWhiteSpace(_retailer.NormalizedName))
        {
            RetailerDisplayName = _retailer.NormalizedName;
        }

        foreach (var entry in receipt.Entries)
            Items.Add(new ReceiptImportReviewItem(entry));

        _ = CheckAlreadyImportedAsync();
    }

    /// <summary>
    /// Going Back from the confirmation page recreates this page for the same receipt, so
    /// look the receipt up as soon as it opens rather than waiting for Approve to be refused.
    /// </summary>
    public async Task CheckAlreadyImportedAsync(CancellationToken cancellationToken = default)
    {
        var receiptId = _receiptId;
        if (receiptId == Guid.Empty)
        {
            return;
        }

        try
        {
            if (await _inventoryImporter.IsReceiptImportedAsync(receiptId, cancellationToken)
                && receiptId == _receiptId)
            {
                ShowAlreadyImported();
            }
        }
        catch (Exception ex)
        {
            // Approve stays available: the importer repeats this check inside its transaction.
            _logger.LogWarning(ex, "Could not check whether receipt {ReceiptId} was already imported", receiptId);
        }
    }

    private void ShowAlreadyImported()
    {
        IsAlreadyImported = true;
        ConfirmationMessage = AlreadyImportedMessage;
    }

    private bool CanApproveImport() => !IsAlreadyImported;

    [RelayCommand(CanExecute = nameof(CanApproveImport))]
    private async Task ApproveImportAsync()
    {
        if (IsBusy || IsAlreadyImported)
        {
            return;
        }

        if (_receiptId == Guid.Empty || Items.Count == 0)
        {
            IsApproved = false;
            ConfirmationMessage = "There are no classified receipt items to review. Scan a receipt first.";
            return;
        }

        var selectedItems = Items
            .Where(item => item.IncludeInInventory)
            .ToList();

        if (selectedItems.Any(item =>
                string.IsNullOrWhiteSpace(item.IngredientName)))
        {
            IsApproved = false;

            ConfirmationMessage =
                "Every selected item must have an ingredient name.";

            return;
        }

        if (Items.Any(item => item.HasQuantityError))
        {
            IsApproved = false;
            ConfirmationMessage = "Enter a positive quantity and a unit, or clear both fields.";
            return;
        }

        var purchaseDate = PurchaseDate is DateTimeOffset purchase
            ? DateOnly.FromDateTime(purchase.DateTime)
            : (DateOnly?)null;

        if (purchaseDate > DateOnly.FromDateTime(DateTime.Today))
        {
            IsApproved = false;
            ConfirmationMessage = "The purchase date can't be in the future.";
            return;
        }

        var entries = Items.Select(item => item.ToContract()).ToList();

        var expiredBeforePurchase = entries.FirstOrDefault(entry => entry.ExpirationDate < purchaseDate);
        if (expiredBeforePurchase is not null)
        {
            IsApproved = false;
            ConfirmationMessage =
                $"The expiration date for {expiredBeforePurchase.IngredientName} is before the purchase date.";
            return;
        }

        var validationErrors = entries
            .SelectMany(ReceiptContractValidation.ValidateIngredient)
            .ToArray();
        if (validationErrors.Length > 0)
        {
            IsApproved = false;
            ConfirmationMessage = "Some receipt items are invalid. Review the ingredient names and selections.";
            return;
        }

        if (selectedItems.Any(item => item.Quantity <= 0))
        {
            IsApproved = false;

            ConfirmationMessage =
                "Every selected item must have a quantity greater than zero.";

            return;
        }

        try
        {
            IsBusy = true;
            IsApproved = false;

            ConfirmationMessage =
                "Importing ingredients...";

            var request =
                new ReceiptInventoryImportRequest(
                    ImportId: _importId,
                    ReceiptId: _receiptId,
                    Entries: entries,
                    PurchaseDate: purchaseDate,
                    Retailer: _retailer);

            var result =
                await _inventoryImporter.ImportAsync(request);

            if (result.Status ==
                ReceiptInventoryImportStatus.Imported)
            {
                // A purchase added to an existing pantry row reached the pantry just as a new row did.
                var createdCount =
                    result.InventoryChanges.Count(change =>
                        change.Action is InventoryImportAction.InventoryRowCreated
                            or InventoryImportAction.InventoryRowUpdated);

                var historyOnlyCount =
                    result.InventoryChanges.Count - createdCount;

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
                ShowAlreadyImported();

                return;
            }

            if (result.Status ==
                ReceiptInventoryImportStatus.ValidationFailed)
            {
                LogRefusedImport(result);

                ConfirmationMessage =
                    "The receipt could not be imported because some information is invalid. Review the items and try again.";

                return;
            }

            if (result.Status ==
                ReceiptInventoryImportStatus.IdempotencyConflict)
            {
                LogRefusedImport(result);

                ConfirmationMessage =
                    "This import conflicts with an earlier import. Scan the receipt again to start a new import.";

                return;
            }

            ConfirmationMessage =
                BuildIssueMessage(
                    "The receipt import failed.",
                    result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import of receipt {ReceiptId} failed", _receiptId);

            IsApproved = false;
            ConfirmationMessage =
                "The receipt import didn't complete. Your reviewed items are still here; check them and select Approve Import to try again.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Validation and conflict issues are written for developers and quote entry IDs, so they go
    /// to the log. The checks above catch what a user can fix before the importer is called.
    /// </summary>
    private void LogRefusedImport(ReceiptInventoryImportResult result)
    {
        _logger.LogWarning(
            "Import of receipt {ReceiptId} was refused with {Status}: {Issues}",
            _receiptId,
            result.Status,
            string.Join(" ", result.Issues.Select(issue => issue.Message)));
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
                result.Issues.Select(issue =>
                    issue.Message));

        return $"{heading} {issueText}";
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (ReceiptImportReviewItem item in e.OldItems)
                item.PropertyChanged -= OnReviewItemPropertyChanged;
        }

        if (e.NewItems is not null)
        {
            foreach (ReceiptImportReviewItem item in e.NewItems)
                item.PropertyChanged += OnReviewItemPropertyChanged;
        }

        NotifyReviewSummaryChanged();
    }

    private void OnReviewItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReceiptImportReviewItem.IncludeInInventory))
            NotifyReviewSummaryChanged();
    }

    private void NotifyReviewSummaryChanged()
    {
        OnPropertyChanged(nameof(SelectedItemCount));
        OnPropertyChanged(nameof(ReviewSummary));
    }
}

public partial class ReceiptImportReviewItem : ObservableObject
{
    private static readonly IReadOnlyList<UnitOption> AllUnitOptions =
    [
        new UnitOption(null, "No unit"),
        .. Enum.GetValues<MeasurementUnit>().Select(unit =>
            new UnitOption(unit, Regex.Replace(unit.ToString(), "(?<=[a-z])(?=[A-Z])", " ")))
    ];

    private readonly ReceiptIngredientEntry _entry;
    private readonly string? _originalIngredientName;

    public ReceiptImportReviewItem(ReceiptIngredientEntry entry)
    {
        _entry = entry;
        _originalIngredientName = entry.IngredientName;
        ReceiptDescription = entry.ReceiptDescription;
        IngredientName = entry.IngredientName ?? entry.SuggestedIngredientName ?? string.Empty;
        Quantity = entry.Quantity is decimal quantity ? (double)quantity : double.NaN;
        SelectedUnit = AllUnitOptions.Single(option => option.Unit == entry.Unit);
        IncludeInInventory = entry.IncludeInInventory;
        // Local midnight, so time-zone conversion in the date picker can't shift the calendar day.
        ExpirationDate = entry.ExpirationDate is DateOnly expiration
            ? new DateTimeOffset(expiration.ToDateTime(TimeOnly.MinValue))
            : null;
    }

    public Guid EntryId => _entry.EntryId;

    public string ReceiptDescription { get; }

    public IReadOnlyList<UnitOption> UnitOptions => AllUnitOptions;

    public bool CanIncludeInInventory => _entry.Status is ReceiptIngredientStatus.Classified or ReceiptIngredientStatus.UserCorrected;

    public bool HasQuantityError
    {
        get
        {
            var hasQuantity = !double.IsNaN(Quantity);
            if (hasQuantity && (!double.IsFinite(Quantity) || Quantity <= 0 || Quantity > 1_000_000))
                return true;

            return hasQuantity != (SelectedUnit?.Unit is not null);
        }
    }

    [ObservableProperty]
    public partial string IngredientName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuantityError))]
    public partial double Quantity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuantityError))]
    public partial UnitOption SelectedUnit { get; set; }

    [ObservableProperty]
    public partial bool IncludeInInventory { get; set; }

    /// <summary>Optional, and empty to start with: receipts don't print one.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? ExpirationDate { get; set; }

    public ReceiptIngredientEntry ToContract()
    {
        var normalizedName = IngredientName.Trim();
        var quantity = double.IsFinite(Quantity) && Quantity > 0 && Quantity <= 1_000_000
            ? (decimal?)Quantity
            : null;
        var unit = quantity.HasValue ? SelectedUnit?.Unit : null;
        var wasEdited = !string.Equals(normalizedName, _originalIngredientName, StringComparison.OrdinalIgnoreCase)
            || quantity != _entry.Quantity
            || unit != _entry.Unit;
        var status = wasEdited && _entry.Status is ReceiptIngredientStatus.Classified or ReceiptIngredientStatus.UserCorrected
            ? ReceiptIngredientStatus.UserCorrected
            : _entry.Status;

        return _entry with
        {
            Status = status,
            IngredientName = normalizedName.Length == 0 ? null : normalizedName,
            Quantity = quantity,
            Unit = unit,
            IncludeInInventory = IncludeInInventory,
            // Only pantry rows have an expiration date. Setting one doesn't correct the
            // classification, so it deliberately doesn't count towards wasEdited.
            ExpirationDate = IncludeInInventory && ExpirationDate is DateTimeOffset expiration
                ? DateOnly.FromDateTime(expiration.DateTime)
                : null
        };
    }
}