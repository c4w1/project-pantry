using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Data;

namespace ProjectPantry.Tests.Services;

public sealed class ReceiptInventoryImporterTests
{
    [Fact]
    public async Task ImportAsync_CreatesIngredientAndInventoryRow()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory);

        var entryId = Guid.NewGuid();

        var request = new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: entryId,
                    ReceiptDescription: "WHOLE MILK",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Milk",
                    Quantity: 1m,
                    Unit: MeasurementUnit.Gallon,
                    IncludeInInventory: true)
            ],
            PurchaseDate: new DateOnly(2026, 10, 18));

        var result = await importer.ImportAsync(request);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            result.Status);

        Assert.Single(result.InventoryChanges);

        Assert.Equal(
            InventoryImportAction.InventoryRowCreated,
            result.InventoryChanges[0].Action);

        using var db = test.Factory.CreateDbContext();

        var ingredient =
            await db.Ingredients.SingleAsync();

        Assert.Equal("Milk", ingredient.Name);

        var inventoryItem =
            await db.InventoryItems
                .Include(item => item.Ingredient)
                .SingleAsync();

        Assert.Equal("Milk", inventoryItem.Ingredient!.Name);
        Assert.Equal(1, inventoryItem.Quantity);
        Assert.Equal(
            MeasurementUnit.Gallon,
            inventoryItem.Unit);
    }

    [Fact]
    public async Task ImportAsync_ReusesExistingIngredientCaseInsensitively()
    {
        using var test = await TestDatabase.CreateAsync();

        using (var db = test.Factory.CreateDbContext())
        {
            db.Ingredients.Add(
                new IngredientEntity
                {
                    Name = "Milk",
                    DefaultUnit = MeasurementUnit.Gallon
                });

            await db.SaveChangesAsync();
        }

        var importer = new ReceiptInventoryImporter(test.Factory);

        var request = new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "WHOLE MILK",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "milk",
                    Quantity: 1m,
                    Unit: MeasurementUnit.Gallon,
                    IncludeInInventory: true)
            ]);

        var result = await importer.ImportAsync(request);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            result.Status);

        using var verifyDb = test.Factory.CreateDbContext();

        Assert.Equal(
            1,
            await verifyDb.Ingredients.CountAsync());

        Assert.Equal(
            1,
            await verifyDb.InventoryItems.CountAsync());
    }

    [Fact]
    public async Task ImportAsync_SecondMatchingPurchaseUpdatesExistingInventoryRow()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory);

        var firstRequest = new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "MILK",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Milk",
                    Quantity: 1m,
                    Unit: MeasurementUnit.Gallon,
                    IncludeInInventory: true)
            ]);

        var secondRequest = new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "MILK",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Milk",
                    Quantity: 2m,
                    Unit: MeasurementUnit.Gallon,
                    IncludeInInventory: true)
            ]);

        var firstResult =
            await importer.ImportAsync(firstRequest);

        var secondResult =
            await importer.ImportAsync(secondRequest);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            firstResult.Status);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            secondResult.Status);

        Assert.Equal(
            InventoryImportAction.InventoryRowCreated,
            firstResult.InventoryChanges.Single().Action);

        Assert.Equal(
            InventoryImportAction.InventoryRowUpdated,
            secondResult.InventoryChanges.Single().Action);

        using var db = test.Factory.CreateDbContext();

        Assert.Equal(
            1,
            await db.Ingredients.CountAsync());

        var row =
            await db.InventoryItems.SingleAsync();

        Assert.Equal(
            3,
            row.Quantity);

        Assert.Equal(
            MeasurementUnit.Gallon,
            row.Unit);

        Assert.Equal(
            2,
            await db.PurchaseHistory.CountAsync());
    }

    [Fact]
    public async Task ImportAsync_DifferentUnitsRemainSeparateInventoryRows()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory);

        var firstRequest = new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "MILK",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Milk",
                    Quantity: 1m,
                    Unit: MeasurementUnit.Gallon,
                    IncludeInInventory: true)
            ]);

        var secondRequest = new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "MILK",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Milk",
                    Quantity: 2m,
                    Unit: MeasurementUnit.Liter,
                    IncludeInInventory: true)
            ]);

        await importer.ImportAsync(firstRequest);
        await importer.ImportAsync(secondRequest);

        using var db = test.Factory.CreateDbContext();

        var rows =
            await db.InventoryItems
                .OrderBy(item => item.Id)
                .ToListAsync();

        Assert.Equal(
            2,
            rows.Count);

        Assert.Contains(
            rows,
            row =>
                row.Unit ==
                    MeasurementUnit.Gallon &&
                row.Quantity == 1);

        Assert.Contains(
            rows,
            row =>
                row.Unit ==
                    MeasurementUnit.Liter &&
                row.Quantity == 2);
    }

    [Fact]
    public async Task ImportAsync_SameImportRetriedDoesNotDuplicateInventory()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory);

        var importId = Guid.NewGuid();
        var receiptId = Guid.NewGuid();
        var entryId = Guid.NewGuid();

        var request = new ReceiptInventoryImportRequest(
            ImportId: importId,
            ReceiptId: receiptId,
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: entryId,
                    ReceiptDescription: "PINEAPPLE CHUNKS",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Pineapple",
                    Quantity: 1m,
                    Unit: MeasurementUnit.Count,
                    IncludeInInventory: true)
            ]);

        var firstResult =
            await importer.ImportAsync(request);

        var secondResult =
            await importer.ImportAsync(request);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            firstResult.Status);

        Assert.Equal(
            ReceiptInventoryImportStatus.AlreadyImported,
            secondResult.Status);

        using var db = test.Factory.CreateDbContext();

        Assert.Equal(
            1,
            await db.InventoryItems.CountAsync());

        Assert.Equal(
            1,
            await db.ReceiptImportLedger.CountAsync());
    }

    [Fact]
    public async Task ImportAsync_MissingQuantityCreatesHistoryButNoInventory()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory);

        var request = new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "CHEDDAR CHEESE",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Cheese",
                    IncludeInInventory: true)
            ]);

        var result = await importer.ImportAsync(request);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            result.Status);

        Assert.Single(result.InventoryChanges);

        Assert.Equal(
            InventoryImportAction.PurchaseHistoryOnlyMissingQuantity,
            result.InventoryChanges[0].Action);

        using var db = test.Factory.CreateDbContext();

        Assert.Empty(
            await db.InventoryItems.ToListAsync());

        Assert.Single(
            await db.PurchaseHistory.ToListAsync());
    }

    [Fact]
    public async Task ImportAsync_UncheckedItemCreatesHistoryButNoInventory()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory);

        var request = new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "MOZZARELLA CHEESE",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Cheese",
                    Quantity: 1m,
                    Unit: MeasurementUnit.Count,
                    IncludeInInventory: false)
            ]);

        var result = await importer.ImportAsync(request);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            result.Status);

        Assert.Equal(
            InventoryImportAction.PurchaseHistoryOnlyNotSelected,
            result.InventoryChanges.Single().Action);

        using var db = test.Factory.CreateDbContext();

        Assert.Empty(
            await db.InventoryItems.ToListAsync());

        Assert.Single(
            await db.PurchaseHistory.ToListAsync());
    }

    [Fact]
    public async Task ImportAsync_SameImportIdWithDifferentDataReturnsConflict()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory);

        var importId = Guid.NewGuid();

        var firstRequest = new ReceiptInventoryImportRequest(
            ImportId: importId,
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "MILK",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Milk",
                    Quantity: 1m,
                    Unit: MeasurementUnit.Gallon,
                    IncludeInInventory: true)
            ]);

        var secondRequest = new ReceiptInventoryImportRequest(
            ImportId: importId,
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "BREAD",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Bread",
                    Quantity: 1m,
                    Unit: MeasurementUnit.Count,
                    IncludeInInventory: true)
            ]);

        var firstResult =
            await importer.ImportAsync(firstRequest);

        var secondResult =
            await importer.ImportAsync(secondRequest);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            firstResult.Status);

        Assert.Equal(
            ReceiptInventoryImportStatus.IdempotencyConflict,
            secondResult.Status);

        using var db = test.Factory.CreateDbContext();

        Assert.Single(
            await db.InventoryItems.ToListAsync());
    }
}