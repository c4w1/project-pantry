using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Tests.ViewModels;

public sealed class ReceiptImportReviewViewModelTests
{
    [Fact]
    public void Confirmation_navigation_updates_bound_counts_and_summary()
    {
        var viewModel = new ReceiptImportConfirmationViewModel();
        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.OnNavigatedTo(new ReceiptImportConfirmation(3, 2));

        Assert.Equal(3, viewModel.InventoryItemsAdded);
        Assert.Equal(2, viewModel.HistoryOnlyItems);
        Assert.Equal("3 items added to your pantry.", viewModel.SummaryMessage);
        Assert.Equal("2 items were kept in purchase history only.", viewModel.HistoryMessage);
        Assert.Contains(nameof(ReceiptImportConfirmationViewModel.SummaryMessage), changedProperties);
        Assert.Contains(nameof(ReceiptImportConfirmationViewModel.HistoryMessage), changedProperties);
    }

    [Fact]
    public async Task Navigating_with_classified_receipt_preserves_reviewed_entries_for_import()
    {
        var receiptId = Guid.NewGuid();
        var entry = new ReceiptIngredientEntry(
            Guid.NewGuid(), "ORGANIC OAT MILK", ReceiptIngredientStatus.Classified,
            "Oat milk", "Milk", 2m, MeasurementUnit.Liter, "12345", 4, 0.92m, true);
        var retailer = new RetailerIdentificationResult(
            RetailerIdentificationStatus.Identified, "Walmart", "WALMART SUPERCENTER");
        var importer = new FakeImporter();
        var navigation = new FakeNavigationService();
        var viewModel = new ReceiptImportReviewViewModel(importer, navigation);

        viewModel.OnNavigatedTo(new ClassifiedReceipt(receiptId, [entry], retailer));
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        var request = Assert.IsType<ReceiptInventoryImportRequest>(importer.LastRequest);
        Assert.Equal(receiptId, request.ReceiptId);
        Assert.Equal(retailer, request.Retailer);
        var imported = Assert.Single(request.Entries);
        Assert.Equal(entry.EntryId, imported.EntryId);
        Assert.Equal(entry.ReceiptDescription, imported.ReceiptDescription);
        Assert.Equal(entry.IngredientName, imported.IngredientName);
        Assert.Equal(entry.SuggestedIngredientName, imported.SuggestedIngredientName);
        Assert.Equal(entry.ProductIdentifier, imported.ProductIdentifier);
        Assert.Equal(entry.OcrLineSequenceNumber, imported.OcrLineSequenceNumber);
        Assert.Equal(entry.ClassificationConfidence, imported.ClassificationConfidence);
        Assert.Equal(entry.Quantity, imported.Quantity);
        Assert.Equal(entry.Unit, imported.Unit);
        Assert.Equal(entry.Status, imported.Status);
        Assert.True(imported.IncludeInInventory);
        Assert.Equal(typeof(ReceiptImportConfirmationViewModel), navigation.LastTarget);
    }

    [Fact]
    public async Task Invalid_navigation_payload_does_not_import_sample_or_empty_data()
    {
        var importer = new FakeImporter();
        var viewModel = new ReceiptImportReviewViewModel(importer, new FakeNavigationService());

        viewModel.OnNavigatedTo(null);
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Items);
        Assert.Null(importer.LastRequest);
        Assert.Contains("Scan a receipt first", viewModel.ConfirmationMessage);
    }

    [Fact]
    public async Task History_only_receipt_can_be_imported_without_inventory_selection()
    {
        var entry = new ReceiptIngredientEntry(
            Guid.NewGuid(), "DISH SOAP", ReceiptIngredientStatus.NonFood,
            IncludeInInventory: false);
        var importer = new FakeImporter();
        var viewModel = new ReceiptImportReviewViewModel(importer, new FakeNavigationService());
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [entry]));

        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.NotNull(importer.LastRequest);
        Assert.False(importer.LastRequest!.Entries.Single().IncludeInInventory);
    }

    [Fact]
    public async Task Uncertain_item_cannot_be_enabled_for_inventory_on_import_review()
    {
        var entry = new ReceiptIngredientEntry(
            Guid.NewGuid(), "MYSTERY ITEM", ReceiptIngredientStatus.Uncertain,
            SuggestedIngredientName: "Apples", IncludeInInventory: false);
        var importer = new FakeImporter();
        var viewModel = new ReceiptImportReviewViewModel(importer, new FakeNavigationService());
        viewModel.OnNavigatedTo(new ClassifiedReceipt(Guid.NewGuid(), [entry]));

        Assert.False(viewModel.Items.Single().CanIncludeInInventory);
        await viewModel.ApproveImportCommand.ExecuteAsync(null);

        Assert.NotNull(importer.LastRequest);
        Assert.False(importer.LastRequest!.Entries.Single().IncludeInInventory);
        Assert.Equal(ReceiptIngredientStatus.Uncertain, importer.LastRequest.Entries.Single().Status);
    }

    private sealed class FakeImporter : IReceiptInventoryImporter
    {
        public ReceiptInventoryImportRequest? LastRequest { get; private set; }

        public Task<ReceiptInventoryImportResult> ImportAsync(
            ReceiptInventoryImportRequest request,
            CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            var changes = request.Entries.Select(entry => new InventoryImportChange(
                entry.EntryId,
                entry.IngredientName,
                entry.IncludeInInventory
                    ? InventoryImportAction.InventoryRowCreated
                    : InventoryImportAction.PurchaseHistoryOnlyUnresolvedOrNonFood,
                entry.Quantity,
                entry.Unit)).ToArray();
            return Task.FromResult(new ReceiptInventoryImportResult(
                ReceiptInventoryImportStatus.Imported, changes, [], []));
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public Type? LastTarget { get; private set; }
        public Type? CurrentViewModelType => LastTarget;
        public bool CanGoBack => false;
        public event EventHandler<Type>? Navigated;

        public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class
            => NavigateTo(typeof(TViewModel), parameter);

        public bool NavigateTo(Type viewModelType, object? parameter = null)
        {
            LastTarget = viewModelType;
            Navigated?.Invoke(this, viewModelType);
            return true;
        }

        public bool GoBack() => false;
    }
}