using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Tests.Data;

public sealed class PurchaseHistoryRepositoryTests
{
    [Fact]
    public async Task SaveImportAsync_SavesAndRetrievesMultipleReceiptLines()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var date = new DateOnly(2026, 10, 12);
        var records = new[]
        {
            CreateRecord("Organic Pineapple Chunks, 20 oz", "Pineapple", date, "Walmart", MeasurementUnit.Ounce, 20m) with { OcrLineSequenceNumber = 1 },
            CreateRecord("Whole Milk, 1 gal", "Milk", date, "Walmart", MeasurementUnit.Gallon, 1m) with { OcrLineSequenceNumber = 2 }
        };

        Assert.True(await repository.SaveImportAsync(records));

        var loaded = await repository.GetByReceiptIdAsync(records[0].ReceiptId);
        Assert.Equal(2, loaded.Count);
        var pineapple = Assert.Single(loaded, record => record.EntryId == records[0].EntryId);
        Assert.Equal("Organic Pineapple Chunks, 20 oz", pineapple.ReceiptDescription);
        Assert.Equal("Pineapple", pineapple.IngredientName);
        Assert.Equal(ReceiptIngredientStatus.Classified, pineapple.ClassificationStatus);
        Assert.Equal(date, pineapple.PurchaseDate);
        Assert.Equal("Walmart", pineapple.RetailerName);
        Assert.Equal(20m, pineapple.Quantity);
        Assert.Equal(MeasurementUnit.Ounce, pineapple.Unit);
        Assert.Equal(1, pineapple.OcrLineSequenceNumber);
        Assert.Contains(loaded, record => record.ReceiptDescription == "Whole Milk, 1 gal");
        Assert.Equal(records[0].ImportId, (await repository.GetByImportIdAsync(records[0].ImportId))[0].ImportId);
    }

    [Fact]
    public async Task SaveImportAsync_PreservesUnknownRetailerAndMissingPurchaseDate()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var record = CreateRecord("Local apples", null, null, null, null, null);

        await repository.SaveImportAsync([record]);

        var loaded = Assert.Single(await repository.GetAllAsync());
        Assert.Null(loaded.IngredientName);
        Assert.Null(loaded.PurchaseDate);
        Assert.Null(loaded.RetailerName);
        Assert.Null(loaded.Quantity);
        Assert.Null(loaded.Unit);
    }

    [Fact]
    public async Task SaveImportAsync_LinksHistoryToIngredientAndInventoryItem()
    {
        using var test = await TestDatabase.CreateAsync();
        var ingredient = await new IngredientRepository(test.Factory).AddAsync(new IngredientEntity { Name = "Milk" });
        var inventoryItem = await new InventoryRepository(test.Factory).AddAsync(new InventoryItemEntity
        {
            IngredientId = ingredient.Id,
            Quantity = 2,
            Unit = MeasurementUnit.Liter
        });
        var repository = new PurchaseHistoryRepository(test.Factory);
        var record = CreateRecord("2% Milk", "Milk", null, null, MeasurementUnit.Liter, 2m) with
        {
            IngredientId = ingredient.Id,
            InventoryItemId = inventoryItem.Id
        };

        await repository.SaveImportAsync([record]);

        var byIngredient = Assert.Single(await repository.GetByIngredientIdAsync(ingredient.Id));
        Assert.Equal(inventoryItem.Id, byIngredient.InventoryItemId);
        Assert.Equal(ingredient.Id, byIngredient.IngredientId);
    }

    [Fact]
    public async Task GetByRetailerNameAsync_FindsRecognizedRetailerIgnoringCaseAndWhitespace()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var ingredient = await new IngredientRepository(test.Factory).AddAsync(new IngredientEntity { Name = "Pineapple" });
        var record = CreateRecord("Pineapple", "Pineapple", new DateOnly(2026, 10, 12), "Walmart", null, null) with
        {
            IngredientId = ingredient.Id
        };
        await repository.SaveImportAsync([record]);

        var purchases = await repository.GetByRetailerNameAsync("  wALmArt  ");
        var knownRetailers = await repository.GetRetailerNamesAsync();

        Assert.Single(purchases);
        Assert.Equal(record.EntryId, purchases[0].EntryId);
        Assert.Equal(["Walmart"], knownRetailers);
    }

    [Fact]
    public async Task GetByRetailerNameAsync_ExcludesUnknownRetailerAndNullRetailerIsPreserved()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var unknown = CreateRecord("Local market apples", null, null, null, null, null);
        await repository.SaveImportAsync([unknown]);

        Assert.Empty(await repository.GetByRetailerNameAsync("Local Market"));
        Assert.Empty(await repository.GetRetailerNamesAsync());
        Assert.Null(await repository.GetMostRecentRetailerForIngredientAsync(999));
    }

    [Fact]
    public async Task GetMostRecentRetailerForIngredientAsync_ReturnsLatestAmongMultipleRetailers()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var ingredient = await new IngredientRepository(test.Factory).AddAsync(new IngredientEntity { Name = "Milk" });
        var earlier = CreateRecord("Milk", "Milk", new DateOnly(2026, 10, 1), "Target", null, null) with
        {
            ImportId = Guid.NewGuid(),
            ReceiptId = Guid.NewGuid(),
            IngredientId = ingredient.Id
        };
        var later = CreateRecord("Milk", "Milk", new DateOnly(2026, 10, 12), "Walmart", null, null) with
        {
            ImportId = Guid.NewGuid(),
            ReceiptId = Guid.NewGuid(),
            IngredientId = ingredient.Id
        };
        await repository.SaveImportAsync([earlier]);
        await repository.SaveImportAsync([later]);

        Assert.Equal("Walmart", await repository.GetMostRecentRetailerForIngredientAsync(ingredient.Id));

        await using var db = test.Factory.CreateDbContext();
        db.PurchaseHistory.Add(new PurchaseHistoryEntity
        {
            ImportId = Guid.NewGuid(),
            ReceiptId = Guid.NewGuid(),
            EntryId = Guid.NewGuid(),
            ReceiptDescription = "Milk",
            IngredientName = "Milk",
            ClassificationStatus = ReceiptIngredientStatus.Classified,
            PurchaseDate = new DateOnly(2026, 10, 13),
            IngredientId = ingredient.Id
        });
        await db.SaveChangesAsync();
        Assert.Null(await repository.GetMostRecentRetailerForIngredientAsync(ingredient.Id));
    }

    [Fact]
    public async Task SaveImportAsync_IsIdempotentAndRejectsDifferentReplay()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var record = CreateRecord("Milk", "Milk", null, null, MeasurementUnit.Count, 1m);

        Assert.True(await repository.SaveImportAsync([record]));
        Assert.False(await repository.SaveImportAsync([record]));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.SaveImportAsync([record with { ReceiptDescription = "Different milk" }]));

        Assert.Single(await repository.GetByImportIdAsync(record.ImportId));
    }

    [Fact]
    public async Task StageImportAsync_UsesTheCallersTransaction()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var record = CreateRecord("Milk", "Milk", null, null, null, null);

        await using (var db = test.Factory.CreateDbContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            Assert.True(await repository.StageImportAsync(db, [record]));
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        Assert.Single(await repository.GetByImportIdAsync(record.ImportId));
    }

    [Fact]
    public async Task SaveImportAsync_RejectsUnknownLinkedIngredient()
    {
        using var test = await TestDatabase.CreateAsync();
        var repository = new PurchaseHistoryRepository(test.Factory);
        var record = CreateRecord("Milk", "Milk", null, null, null, null) with { IngredientId = 999 };

        await Assert.ThrowsAsync<ArgumentException>(() => repository.SaveImportAsync([record]));
        Assert.Empty(await repository.GetAllAsync());
    }

    private static PurchaseHistoryRecord CreateRecord(
        string description,
        string? ingredientName,
        DateOnly? purchaseDate,
        string? retailerName,
        MeasurementUnit? unit,
        decimal? quantity)
    {
        var importId = TestIds.ImportId;
        var receiptId = TestIds.ReceiptId;
        return new PurchaseHistoryRecord(
            importId,
            receiptId,
            Guid.NewGuid(),
            description,
            ingredientName,
            ingredientName is null ? ReceiptIngredientStatus.Unresolved : ReceiptIngredientStatus.Classified,
            null,
            quantity,
            unit,
            purchaseDate,
            retailerName);
    }

    private static class TestIds
    {
        public static Guid ImportId { get; } = Guid.NewGuid();
        public static Guid ReceiptId { get; } = Guid.NewGuid();
    }
}