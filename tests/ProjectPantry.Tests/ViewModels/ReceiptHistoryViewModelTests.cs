using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;

namespace ProjectPantry.Tests.ViewModels;

public sealed class ReceiptHistoryViewModelTests
{
    [Fact]
    public async Task LoadAsync_GroupsPersistedItemsByReceipt_AndSelectionShowsThatReceiptsItems()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var firstReceiptId = Guid.NewGuid();
        var secondReceiptId = Guid.NewGuid();
        var firstImportId = Guid.NewGuid();
        var earlierDate = new DateOnly(2026, 10, 10);
        var laterDate = new DateOnly(2026, 10, 12);
        await repository.SaveImportAsync(
        [
            CreateRecord(firstReceiptId, "Oat milk", "Milk", earlierDate, "Target", 1m, "Liter", firstImportId, 2),
            CreateRecord(firstReceiptId, "Large eggs", "Eggs", earlierDate, "Target", 12m, "Count", firstImportId, 1)
        ]);
        await repository.SaveImportAsync(
        [
            CreateRecord(secondReceiptId, "Organic apples", "Apples", laterDate, "Walmart", 3m, "Count")
        ]);

        var viewModel = new ReceiptHistoryViewModel(repository);
        await viewModel.LoadAsync();

        Assert.Equal(2, viewModel.Receipts.Count);
        Assert.Equal(secondReceiptId, viewModel.SelectedReceipt!.ReceiptId);
        Assert.Single(viewModel.SelectedReceipt.Items);
        Assert.Equal("Organic apples", viewModel.SelectedReceipt.Items[0].ReceiptDescription);

        viewModel.SelectedReceipt = viewModel.Receipts.Single(receipt => receipt.ReceiptId == firstReceiptId);
        Assert.Equal(2, viewModel.SelectedReceipt.Items.Count);
        Assert.Equal("Large eggs", viewModel.SelectedReceipt.Items[0].ReceiptDescription);
        Assert.Equal("Oat milk", viewModel.SelectedReceipt.Items[1].ReceiptDescription);
        Assert.Equal("Target", viewModel.SelectedReceipt.RetailerDisplay);
    }

    [Fact]
    public async Task LoadAsync_DisplaysReceiptImportedIntoInventoryAndPurchaseHistory()
    {
        using var test = await TestDatabase.CreateAsync();
        var receiptId = Guid.NewGuid();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);
        var result = await importer.ImportAsync(new ReceiptInventoryImportRequest(
            Guid.NewGuid(),
            receiptId,
            [new ReceiptIngredientEntry(
                Guid.NewGuid(), "ORGANIC OAT MILK", ReceiptIngredientStatus.Classified,
                "Oat milk", Quantity: 2m, Unit: MeasurementUnit.Liter,
                OcrLineSequenceNumber: 3, IncludeInInventory: true)],
            new DateOnly(2026, 10, 26),
            new RetailerIdentificationResult(RetailerIdentificationStatus.Identified, "Walmart")));

        Assert.Equal(ReceiptInventoryImportStatus.Imported, result.Status);

        var viewModel = new ReceiptHistoryViewModel(new PurchaseHistoryRepository(test.Factory));
        await viewModel.LoadAsync();

        var receipt = Assert.Single(viewModel.Receipts);
        var item = Assert.Single(receipt.Items);
        Assert.Equal(receiptId, receipt.ReceiptId);
        Assert.Equal("Walmart", receipt.RetailerDisplay);
        Assert.Equal("ORGANIC OAT MILK", item.ReceiptDescription);
        Assert.Equal("Oat milk", item.IngredientDisplay);
        Assert.Equal("2 Liter", item.QuantityDisplay);
        Assert.Equal(3, item.OcrLineSequenceNumber);
        Assert.Equal(result.PurchaseHistoryRecords.Single().InventoryItemId,
            (await new PurchaseHistoryRepository(test.Factory).GetAllAsync()).Single().InventoryItemId);
    }

    [Fact]
    public async Task LoadAsync_SeparatesImportsForOneReceipt_AndUsesKnownDateWhenSomeAreMissing()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var receiptId = Guid.NewGuid();
        var importId = Guid.NewGuid();
        var knownDate = new DateOnly(2026, 10, 12);
        await repository.SaveImportAsync(
        [
            CreateRecord(receiptId, "Known-date item", "Milk", knownDate, "Target", 1m, "Liter", importId),
            CreateRecord(receiptId, "Missing-date item", "Milk", null, "Target", 1m, "Liter", importId)
        ]);
        await repository.SaveImportAsync(
        [
            CreateRecord(receiptId, "Reimported item", "Milk", knownDate, "Target", 1m, "Liter")
        ]);

        var viewModel = new ReceiptHistoryViewModel(repository);
        await viewModel.LoadAsync();

        Assert.Equal(2, viewModel.Receipts.Count);
        var originalImport = Assert.Single(viewModel.Receipts, receipt => receipt.ImportId == importId);
        Assert.Equal(knownDate, originalImport.PurchaseDate);
        Assert.Contains(knownDate.ToString("D"), originalImport.PurchaseDateDisplay);
        Assert.Contains("some item dates unavailable", originalImport.PurchaseDateDisplay);
        Assert.Contains("Import", originalImport.ReceiptLabel);
        Assert.Equal(2, viewModel.Receipts.Select(receipt => receipt.ReceiptLabel).Distinct().Count());
    }

    [Fact]
    public async Task LoadAsync_WhenHistoryIsEmpty_ShowsEmptyState()
    {
        using var test = await TestDatabase.CreateAsync();
        var viewModel = new ReceiptHistoryViewModel(new PurchaseHistoryRepository(test.Factory));

        await viewModel.LoadAsync();

        Assert.Empty(viewModel.Receipts);
        Assert.True(viewModel.IsEmpty);
        Assert.False(viewModel.HasError);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task LoadAsync_HandlesMissingRetailerDateAndItemDetails()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var receiptId = Guid.NewGuid();
        await repository.SaveImportAsync(
        [
            CreateRecord(receiptId, "Mystery item", null, null, null, null, null)
        ]);
        var viewModel = new ReceiptHistoryViewModel(repository);

        await viewModel.LoadAsync();

        var receipt = Assert.Single(viewModel.Receipts);
        var item = Assert.Single(receipt.Items);
        Assert.Equal("Unknown retailer", receipt.RetailerDisplay);
        Assert.Equal("Date unavailable", receipt.PurchaseDateDisplay);
        Assert.Equal("Ingredient not identified", item.IngredientDisplay);
        Assert.Equal("Quantity unavailable", item.QuantityDisplay);
    }

    [Fact]
    public async Task LoadAsync_WhenRepositoryFails_ShowsErrorWithoutShowingEmptyState()
    {
        var viewModel = new ReceiptHistoryViewModel(new FailingPurchaseHistoryRepository());

        await viewModel.LoadAsync();

        Assert.True(viewModel.HasError);
        Assert.False(viewModel.IsEmpty);
        Assert.False(viewModel.IsBusy);
        Assert.Equal("Receipt history could not be loaded. Please try again.", viewModel.ErrorMessage);
    }

    private static PurchaseHistoryRecord CreateRecord(
        Guid receiptId,
        string description,
        string? ingredientName,
        DateOnly? date,
        string? retailer,
        decimal? quantity,
        string? unit,
        Guid? importId = null,
        int? lineSequence = null)
        => new(
            importId ?? Guid.NewGuid(),
            receiptId,
            Guid.NewGuid(),
            description,
            ingredientName,
            ingredientName is null ? ReceiptIngredientStatus.Unresolved : ReceiptIngredientStatus.Classified,
            null,
            quantity,
            unit is null ? null : Enum.Parse<ProjectPantry.Core.Models.MeasurementUnit>(unit),
            date,
            retailer,
            OcrLineSequenceNumber: lineSequence);

    private sealed class FailingPurchaseHistoryRepository : IPurchaseHistoryRepository
    {
        public Task<bool> StageImportAsync(ProjectPantry.Core.Data.PantryDbContext context, IReadOnlyList<PurchaseHistoryRecord> records, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> SaveImportAsync(IReadOnlyList<PurchaseHistoryRecord> records, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<PurchaseHistoryRecord>> GetAllAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Storage unavailable.");

        public Task<IReadOnlyList<PurchaseHistoryRecord>> GetByImportIdAsync(Guid importId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<PurchaseHistoryRecord>> GetByReceiptIdAsync(Guid receiptId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<PurchaseHistoryRecord>> GetByIngredientIdAsync(int ingredientId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<PurchaseHistoryRecord>> GetByRetailerNameAsync(string retailerName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> GetRetailerNamesAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<string?> GetMostRecentRetailerForIngredientAsync(int ingredientId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}