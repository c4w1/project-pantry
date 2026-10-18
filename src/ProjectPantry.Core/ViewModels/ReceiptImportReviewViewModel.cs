using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

public partial class ReceiptImportReviewViewModel : ViewModelBase
{
    private readonly IReceiptInventoryImporter _inventoryImporter;
    private readonly INavigationService _navigationService;

    private readonly Guid _importId = Guid.NewGuid();
    private readonly Guid _receiptId = Guid.NewGuid();

    public ReceiptImportReviewViewModel(
        IReceiptInventoryImporter inventoryImporter,
        INavigationService navigationService)
    {
        _inventoryImporter = inventoryImporter;
        _navigationService = navigationService;

        Title = "Review Receipt Import";

        AvailableUnits = Enum.GetValues<MeasurementUnit>();

        LoadFakeIngredients();
    }

    public IReadOnlyList<MeasurementUnit> AvailableUnits { get; }

    public ObservableCollection<ReceiptImportReviewItem> Items { get; } = [];

    [ObservableProperty]
    public partial string ConfirmationMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsApproved { get; set; }

    private void LoadFakeIngredients()
    {
        Items.Clear();

        Items.Add(new ReceiptImportReviewItem(
            Guid.NewGuid(),
            "MOZZARELLA CHEESE",
            "Cheese",
            1,
            MeasurementUnit.Count,
            true));

        Items.Add(new ReceiptImportReviewItem(
            Guid.NewGuid(),
            "PINEAPPLE CHUNKS",
            "Pineapple",
            1,
            MeasurementUnit.Count,
            true));

        Items.Add(new ReceiptImportReviewItem(
            Guid.NewGuid(),
            "WHOLE MILK",
            "Milk",
            1,
            MeasurementUnit.Gallon,
            true));
    }

    [RelayCommand]
    private async Task ApproveImportAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var selectedItems = Items
            .Where(item => item.IncludeInInventory)
            .ToList();

        if (selectedItems.Count == 0)
        {
            IsApproved = false;

            ConfirmationMessage =
                "Select at least one ingredient before approving the import.";

            return;
        }

        if (selectedItems.Any(item =>
                string.IsNullOrWhiteSpace(item.IngredientName)))
        {
            IsApproved = false;

            ConfirmationMessage =
                "Every selected item must have an ingredient name.";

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

            var entries = Items
                .Select(item => item.ToContract())
                .ToList();

            var request =
                new ReceiptInventoryImportRequest(
                    ImportId: _importId,
                    ReceiptId: _receiptId,
                    Entries: entries,
                    PurchaseDate:
                        DateOnly.FromDateTime(DateTime.Today));

            var result =
                await _inventoryImporter.ImportAsync(request);

            if (result.Status ==
                ReceiptInventoryImportStatus.Imported)
            {
                var createdCount =
                    result.InventoryChanges.Count(change =>
                        change.Action ==
                        InventoryImportAction.InventoryRowCreated);

                var historyOnlyCount =
                    result.InventoryChanges.Count(change =>
                        change.Action !=
                        InventoryImportAction.InventoryRowCreated);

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
                ConfirmationMessage =
                    "This receipt has already been imported.";

                return;
            }

            if (result.Status ==
                ReceiptInventoryImportStatus.ValidationFailed)
            {
                ConfirmationMessage =
                    BuildIssueMessage(
                        "The receipt could not be imported because some information is invalid.",
                        result);

                return;
            }

            if (result.Status ==
                ReceiptInventoryImportStatus.IdempotencyConflict)
            {
                ConfirmationMessage =
                    BuildIssueMessage(
                        "This import conflicts with an earlier import.",
                        result);

                return;
            }

            ConfirmationMessage =
                BuildIssueMessage(
                    "The receipt import failed.",
                    result);
        }
        catch (Exception ex)
        {
            IsApproved = false;

            ConfirmationMessage =
                $"The receipt import failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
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
}

public partial class ReceiptImportReviewItem : ObservableObject
{
    private readonly string _originalIngredientName;

    public ReceiptImportReviewItem(
        Guid entryId,
        string receiptDescription,
        string ingredientName,
        double quantity,
        MeasurementUnit unit,
        bool includeInInventory)
    {
        EntryId = entryId;
        ReceiptDescription = receiptDescription;
        IngredientName = ingredientName;
        _originalIngredientName = ingredientName;
        Quantity = quantity;
        Unit = unit;
        IncludeInInventory = includeInInventory;
    }

    public Guid EntryId { get; }

    public string ReceiptDescription { get; }

    [ObservableProperty]
    public partial string IngredientName { get; set; }

    [ObservableProperty]
    public partial double Quantity { get; set; }

    [ObservableProperty]
    public partial MeasurementUnit Unit { get; set; }

    [ObservableProperty]
    public partial bool IncludeInInventory { get; set; }

    public ReceiptIngredientEntry ToContract()
    {
        var normalizedName =
            IngredientName.Trim();

        var status =
            string.Equals(
                normalizedName,
                _originalIngredientName,
                StringComparison.OrdinalIgnoreCase)
                ? ReceiptIngredientStatus.Classified
                : ReceiptIngredientStatus.UserCorrected;

        return new ReceiptIngredientEntry(
            EntryId: EntryId,
            ReceiptDescription: ReceiptDescription,
            Status: status,
            IngredientName: normalizedName,
            Quantity: (decimal)Quantity,
            Unit: Unit,
            IncludeInInventory: IncludeInInventory);
    }
}