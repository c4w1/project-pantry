using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class ReceiptInventoryImporterTests
{
    [Fact]
    public async Task ImportAsync_CreatesIngredientAndInventoryRow()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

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
                    OcrLineSequenceNumber: 1,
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

        var history = await db.PurchaseHistory.SingleAsync();
        Assert.Equal(ingredient.Id, history.IngredientId);
        Assert.Equal(inventoryItem.Id, history.InventoryItemId);
        Assert.Equal(1, history.OcrLineSequenceNumber);
        Assert.Equal(ingredient.Id, result.PurchaseHistoryRecords.Single().IngredientId);
        Assert.Equal(inventoryItem.Id, result.PurchaseHistoryRecords.Single().InventoryItemId);
    }

    [Fact]
    public async Task ImportAsync_CarriesEachEntrysExpirationDateToItsInventoryRow()
    {
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);
        var expiry = new DateOnly(2026, 10, 25);

        var result = await importer.ImportAsync(new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    Guid.NewGuid(), "WHOLE MILK", ReceiptIngredientStatus.Classified, "Milk",
                    Quantity: 1m, Unit: MeasurementUnit.Gallon, IncludeInInventory: true, ExpirationDate: expiry),
                new ReceiptIngredientEntry(
                    Guid.NewGuid(), "WHITE RICE", ReceiptIngredientStatus.Classified, "Rice",
                    Quantity: 1m, Unit: MeasurementUnit.Pound, IncludeInInventory: true)
            ],
            PurchaseDate: new DateOnly(2026, 10, 18)));

        Assert.Equal(ReceiptInventoryImportStatus.Imported, result.Status);

        using var db = test.Factory.CreateDbContext();
        var rows = await db.InventoryItems.Include(item => item.Ingredient).ToListAsync();
        Assert.Equal(expiry, rows.Single(row => row.Ingredient!.Name == "Milk").ExpirationDate);
        Assert.Null(rows.Single(row => row.Ingredient!.Name == "Rice").ExpirationDate);
    }

    [Fact]
    public async Task ImportAsync_RejectsAnExpirationDateBeforeThePurchaseDateWithoutWriting()
    {
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

        var result = await importer.ImportAsync(new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    Guid.NewGuid(), "WHOLE MILK", ReceiptIngredientStatus.Classified, "Milk",
                    Quantity: 1m, Unit: MeasurementUnit.Gallon, IncludeInInventory: true,
                    ExpirationDate: new DateOnly(2026, 10, 17))
            ],
            PurchaseDate: new DateOnly(2026, 10, 18)));

        Assert.Equal(ReceiptInventoryImportStatus.ValidationFailed, result.Status);

        using var db = test.Factory.CreateDbContext();
        Assert.Equal(0, await db.InventoryItems.CountAsync());
        Assert.Equal(0, await db.PurchaseHistory.CountAsync());
    }

    [Fact]
    public async Task ImportAsync_LogsAStorageFailureAndKeepsItsTextOutOfTheIssue()
    {
        using var test = await TestDatabase.CreateAsync();
        const string rawText = "simulated storage failure 7f3a";
        using (var db = test.Factory.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                $"CREATE TRIGGER FailInventoryInsert BEFORE INSERT ON Inventory BEGIN SELECT RAISE(ABORT, '{rawText}'); END;");
        }

        var logger = new CapturingLogger<ReceiptInventoryImporter>();
        var importer = new ReceiptInventoryImporter(test.Factory, logger);

        var result = await importer.ImportAsync(new ReceiptInventoryImportRequest(
            ImportId: Guid.NewGuid(),
            ReceiptId: Guid.NewGuid(),
            Entries:
            [
                new ReceiptIngredientEntry(
                    Guid.NewGuid(), "WHOLE MILK", ReceiptIngredientStatus.Classified, "Milk",
                    Quantity: 1m, Unit: MeasurementUnit.Gallon, IncludeInInventory: true)
            ]));

        Assert.Equal(ReceiptInventoryImportStatus.Failed, result.Status);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(ReceiptImportIssueCode.PersistenceError, issue.Code);
        Assert.DoesNotContain(rawText, issue.Message);
        Assert.DoesNotContain("SQLite", issue.Message);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains(rawText, entry.Exception!.ToString());

        using var verify = test.Factory.CreateDbContext();
        Assert.Equal(0, await verify.Ingredients.CountAsync());
        Assert.Equal(0, await verify.PurchaseHistory.CountAsync());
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

        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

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
    public async Task ImportAsync_SecondPurchaseCreatesSecondInventoryRow()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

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

        await importer.ImportAsync(firstRequest);
        await importer.ImportAsync(secondRequest);

        using var db = test.Factory.CreateDbContext();

        Assert.Equal(
            1,
            await db.Ingredients.CountAsync());

        var rows =
            await db.InventoryItems
                .OrderBy(item => item.Id)
                .ToListAsync();

        Assert.Equal(2, rows.Count);

        Assert.Equal(1, rows[0].Quantity);
        Assert.Equal(2, rows[1].Quantity);
    }

    [Fact]
    public async Task ImportAsync_SameImportRetriedDoesNotDuplicateInventory()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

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
    public async Task ImportAsync_SameReceiptWithNewImportIdAddsNothing()
    {
        // Back from the confirmation page recreates the review ViewModel, so approving again
        // sends the same receipt under a brand-new ImportId.
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);
        var receiptId = Guid.NewGuid();

        ReceiptInventoryImportRequest NewRequest(decimal quantity) => new(
            ImportId: Guid.NewGuid(),
            ReceiptId: receiptId,
            Entries:
            [
                new ReceiptIngredientEntry(
                    EntryId: Guid.NewGuid(),
                    ReceiptDescription: "PINEAPPLE CHUNKS",
                    Status: ReceiptIngredientStatus.Classified,
                    IngredientName: "Pineapple",
                    Quantity: quantity,
                    Unit: MeasurementUnit.Count,
                    IncludeInInventory: true)
            ]);

        var firstResult = await importer.ImportAsync(NewRequest(1m));
        var secondResult = await importer.ImportAsync(NewRequest(2m));

        Assert.Equal(ReceiptInventoryImportStatus.Imported, firstResult.Status);
        Assert.Equal(ReceiptInventoryImportStatus.AlreadyImported, secondResult.Status);
        Assert.Empty(secondResult.InventoryChanges);
        Assert.Empty(secondResult.PurchaseHistoryRecords);

        using var db = test.Factory.CreateDbContext();
        Assert.Equal(1, (await db.InventoryItems.SingleAsync()).Quantity);
        Assert.Equal(1, await db.PurchaseHistory.CountAsync());
        Assert.Equal(1, await db.ReceiptImportLedger.CountAsync());
    }

    [Fact]
    public async Task ImportAsync_SameImportIdWithDifferentDataStillConflictsEvenForAnImportedReceipt()
    {
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);
        var importId = Guid.NewGuid();
        var receiptId = Guid.NewGuid();

        ReceiptInventoryImportRequest NewRequest(decimal quantity) => new(
            importId,
            receiptId,
            [new ReceiptIngredientEntry(
                Guid.NewGuid(), "MILK", ReceiptIngredientStatus.Classified, "Milk",
                Quantity: quantity, Unit: MeasurementUnit.Gallon, IncludeInInventory: true)]);

        await importer.ImportAsync(NewRequest(1m));
        var result = await importer.ImportAsync(NewRequest(2m));

        Assert.Equal(ReceiptInventoryImportStatus.IdempotencyConflict, result.Status);
    }

    [Fact]
    public async Task ImportAsync_DifferentReceiptsWithIdenticalItemsAreBothImported()
    {
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

        ReceiptInventoryImportRequest NewRequest() => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            [new ReceiptIngredientEntry(
                Guid.NewGuid(), "MILK", ReceiptIngredientStatus.Classified, "Milk",
                Quantity: 1m, Unit: MeasurementUnit.Gallon, IncludeInInventory: true)]);

        Assert.Equal(ReceiptInventoryImportStatus.Imported, (await importer.ImportAsync(NewRequest())).Status);
        Assert.Equal(ReceiptInventoryImportStatus.Imported, (await importer.ImportAsync(NewRequest())).Status);

        using var db = test.Factory.CreateDbContext();
        Assert.Equal(2, await db.InventoryItems.CountAsync());
    }

    [Fact]
    public async Task ImportAsync_MissingQuantityCreatesHistoryButNoInventory()
    {
        using var test = await TestDatabase.CreateAsync();

        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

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

        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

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

        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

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