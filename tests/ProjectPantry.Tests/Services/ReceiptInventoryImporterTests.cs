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
    public async Task ImportAsync_APurchaseThatExpiresOnAnotherDayGetsItsOwnRow()
    {
        // Stock is consolidated, but one row carries one expiration date.
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);
        var soon = new DateOnly(2026, 12, 1);
        var later = new DateOnly(2026, 12, 8);

        ReceiptInventoryImportRequest Milk(DateOnly boughtOn, DateOnly? expires) => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            [new ReceiptIngredientEntry(
                Guid.NewGuid(), "MILK", ReceiptIngredientStatus.Classified, "Milk",
                Quantity: 1m, Unit: MeasurementUnit.Gallon, IncludeInInventory: true, ExpirationDate: expires)],
            PurchaseDate: boughtOn);

        var first = await importer.ImportAsync(Milk(new DateOnly(2026, 11, 3), soon));
        var differentDate = await importer.ImportAsync(Milk(new DateOnly(2026, 11, 10), later));
        var sameDate = await importer.ImportAsync(Milk(new DateOnly(2026, 11, 11), later));

        Assert.Equal(InventoryImportAction.InventoryRowCreated, first.InventoryChanges.Single().Action);
        Assert.Equal(InventoryImportAction.InventoryRowCreated, differentDate.InventoryChanges.Single().Action);
        Assert.Equal(InventoryImportAction.InventoryRowUpdated, sameDate.InventoryChanges.Single().Action);

        using var db = test.Factory.CreateDbContext();
        var rows = await db.InventoryItems.ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(1, rows.Single(row => row.ExpirationDate == soon).Quantity);
        Assert.Equal(2, rows.Single(row => row.ExpirationDate == later).Quantity);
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
    public async Task ImportAsync_SecondMatchingPurchaseUpdatesExistingInventoryRow()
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
    public async Task ImportAsync_TheSameItemsBoughtOnAnotherDayAreImportedAgain()
    {
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

        Assert.Equal(ReceiptInventoryImportStatus.Imported, (await importer.ImportAsync(MilkReceipt(new DateOnly(2026, 11, 3)))).Status);
        Assert.Equal(ReceiptInventoryImportStatus.Imported, (await importer.ImportAsync(MilkReceipt(new DateOnly(2026, 11, 10)))).Status);

        using var db = test.Factory.CreateDbContext();
        Assert.Equal(2, await db.ReceiptImportLedger.CountAsync());
        Assert.Equal(2, await db.PurchaseHistory.CountAsync());
        Assert.Equal(2d, (await db.InventoryItems.SingleAsync()).Quantity);   // both gallons, in one pantry row
    }

    [Fact]
    public async Task ImportAsync_ASecondScanOfTheSameReceiptAddsNothing()
    {
        // New ImportId, new ReceiptId and new EntryIds, as a second photo of one paper receipt
        // produces. Same retailer, purchase date and lines, so it is the same receipt.
        using var test = await TestDatabase.CreateAsync();
        var importer = new ReceiptInventoryImporter(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);
        var boughtOn = new DateOnly(2026, 11, 3);

        Assert.Equal(ReceiptInventoryImportStatus.Imported, (await importer.ImportAsync(MilkReceipt(boughtOn))).Status);
        var second = await importer.ImportAsync(MilkReceipt(boughtOn));

        Assert.Equal(ReceiptInventoryImportStatus.AlreadyImported, second.Status);
        using var db = test.Factory.CreateDbContext();
        Assert.Equal(1, await db.ReceiptImportLedger.CountAsync());
        Assert.Equal(1, await db.PurchaseHistory.CountAsync());
        Assert.Equal(1d, (await db.InventoryItems.SingleAsync()).Quantity);
    }

    private static ReceiptInventoryImportRequest MilkReceipt(DateOnly purchaseDate) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        [new ReceiptIngredientEntry(
            Guid.NewGuid(), "MILK", ReceiptIngredientStatus.Classified, "Milk",
            Quantity: 1m, Unit: MeasurementUnit.Gallon, IncludeInInventory: true)],
        PurchaseDate: purchaseDate);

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

    [Fact]
    public async Task ImportAsync_StoresAPluralSpellingUnderTheExistingIngredient()
    {
        using var test = await TestDatabase.CreateAsync();
        await AddIngredientAsync(test, "Chicken Breast");

        var result = await Importer(test).ImportAsync(Request(
            Entry("BNLS CHKN", ReceiptIngredientStatus.UserCorrected, "chicken breasts", "Chicken")));

        Assert.Equal(ReceiptInventoryImportStatus.Imported, result.Status);
        Assert.Equal("Chicken Breast", Assert.Single(result.PurchaseHistoryRecords).IngredientName);
        Assert.Equal("Chicken Breast", Assert.Single(result.InventoryChanges).IngredientName);

        using var db = test.Factory.CreateDbContext();
        Assert.Equal("Chicken Breast", (await db.Ingredients.SingleAsync()).Name);
        Assert.Equal("Chicken Breast", (await db.PurchaseHistory.SingleAsync()).IngredientName);
        Assert.Equal(1, await db.InventoryItems.CountAsync());
    }

    [Fact]
    public async Task ImportAsync_MergesTwoSpellingsOnOneReceipt()
    {
        using var test = await TestDatabase.CreateAsync();

        await Importer(test).ImportAsync(Request(
            Entry("TOMATOES", ReceiptIngredientStatus.Classified, "Tomatoes"),
            Entry("ROMA TOMATO", ReceiptIngredientStatus.Classified, "tomato")));

        using var db = test.Factory.CreateDbContext();
        Assert.Equal("Tomatoes", (await db.Ingredients.SingleAsync()).Name);

        // One ingredient, one unit, no expiration date: both lines land in the same pantry row.
        Assert.Equal(2d, (await db.InventoryItems.SingleAsync()).Quantity);
    }

    [Theory]
    [InlineData("Custard", "Mustard")]
    [InlineData("Brocolli", "Broccoli")]
    public async Task ImportAsync_DoesNotMergeASimilarNameNobodyReviews(string imported, string existing)
    {
        using var test = await TestDatabase.CreateAsync();
        await AddIngredientAsync(test, existing);

        await Importer(test).ImportAsync(Request(Entry("SOMETHING", ReceiptIngredientStatus.Classified, imported)));

        using var db = test.Factory.CreateDbContext();
        Assert.Equal(new[] { existing, imported }.Order(), (await db.Ingredients.Select(x => x.Name).ToListAsync()).Order());
    }

    [Fact]
    public async Task ImportAsync_LearnsACorrectedNameForTheStore()
    {
        using var test = await TestDatabase.CreateAsync();

        await Importer(test).ImportAsync(Request(Walmart,
            Entry("4011 BANANAS", ReceiptIngredientStatus.UserCorrected, "Plantains", "Bananas", 0.95m, IngredientMatchKind.Exact)));

        var alias = Assert.Single(await AliasesAsync(test));
        Assert.Equal("BANANAS", alias.NormalizedKey);
        Assert.Equal("Plantains", alias.IngredientName);
        Assert.Equal("Walmart", alias.Store);
    }

    [Fact]
    public async Task ImportAsync_LearnsAConfirmedGuess()
    {
        using var test = await TestDatabase.CreateAsync();

        await Importer(test).ImportAsync(Request(Walmart,
            Entry("MlLK 2% GAL", ReceiptIngredientStatus.UserCorrected, "Milk", "Milk", 0.55m, IngredientMatchKind.Fuzzy)));

        var alias = Assert.Single(await AliasesAsync(test));
        Assert.Equal("MILK 2% GAL", alias.NormalizedKey);
        Assert.Equal("Milk", alias.IngredientName);
    }

    [Fact]
    public async Task ImportAsync_LearnsTheStoredSpellingOfTheName()
    {
        using var test = await TestDatabase.CreateAsync();
        await AddIngredientAsync(test, "Chicken Breast");

        await Importer(test).ImportAsync(Request(Walmart,
            Entry("BNLS CHKN", ReceiptIngredientStatus.UserCorrected, "chicken breasts", "Chicken", 0.95m, IngredientMatchKind.Phrase)));

        Assert.Equal("Chicken Breast", Assert.Single(await AliasesAsync(test)).IngredientName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(RetailerIdentificationStatus.Unrecognized)]
    public async Task ImportAsync_LearnsWithoutAStoreWhenTheRetailerIsUnknown(RetailerIdentificationStatus? status)
    {
        using var test = await TestDatabase.CreateAsync();
        var retailer = status is { } known ? new RetailerIdentificationResult(known) : null;

        await Importer(test).ImportAsync(Request(retailer,
            Entry("BANANAS", ReceiptIngredientStatus.UserCorrected, "Plantains", "Bananas", 0.95m, IngredientMatchKind.Exact)));

        Assert.Null(Assert.Single(await AliasesAsync(test)).Store);
    }

    [Fact]
    public async Task ImportAsync_LearnsANameEvenWhenTheLineAddsNoStock()
    {
        using var test = await TestDatabase.CreateAsync();

        await Importer(test).ImportAsync(Request(Walmart,
            Entry("BANANAS", ReceiptIngredientStatus.UserCorrected, "Plantains", "Bananas", 0.95m, IngredientMatchKind.Exact) with { IncludeInInventory = false },
            Entry("GV HONEY", ReceiptIngredientStatus.UserCorrected, "Clover Honey", "Honey", 0.95m, IngredientMatchKind.Exact) with { Quantity = null, Unit = null }));

        using var db = test.Factory.CreateDbContext();
        Assert.Equal(0, await db.InventoryItems.CountAsync());
        Assert.Equal(2, (await AliasesAsync(test)).Count);
    }

    [Fact]
    public async Task ImportAsync_ReplacesAnEarlierCorrectionAtTheSameStore()
    {
        using var test = await TestDatabase.CreateAsync();

        await Importer(test).ImportAsync(Request(Walmart,
            Entry("BANANAS", ReceiptIngredientStatus.UserCorrected, "Plantains", "Bananas", 0.95m, IngredientMatchKind.Exact)));
        await Importer(test).ImportAsync(Request(Walmart,
            Entry("BANANAS", ReceiptIngredientStatus.UserCorrected, "Cavendish Bananas", "Plantains", 1m, IngredientMatchKind.Learned)));

        Assert.Equal("Cavendish Bananas", Assert.Single(await AliasesAsync(test)).IngredientName);
    }

    [Fact]
    public async Task ImportAsync_LearnsNothingFromUntouchedLinesOrQuantityOnlyCorrections()
    {
        using var test = await TestDatabase.CreateAsync();

        await Importer(test).ImportAsync(Request(Walmart,
            Entry("BANANAS", ReceiptIngredientStatus.Classified, "Bananas", "Bananas", 0.95m, IngredientMatchKind.Exact),
            Entry("GV HONEY", ReceiptIngredientStatus.UserCorrected, "Honey", "Honey", 0.95m, IngredientMatchKind.Exact),
            Entry("MILK", ReceiptIngredientStatus.Uncertain, null, "Milk", 0.55m, IngredientMatchKind.Fuzzy) with { IncludeInInventory = false, Quantity = null, Unit = null }));

        Assert.Empty(await AliasesAsync(test));
    }

    [Fact]
    public async Task ImportAsync_LearnsNothingWhenTheLineHasNoLetters()
    {
        using var test = await TestDatabase.CreateAsync();

        var result = await Importer(test).ImportAsync(Request(Walmart,
            Entry("4011", ReceiptIngredientStatus.UserCorrected, "Bananas", "Plantains", 0.95m, IngredientMatchKind.Exact)));

        Assert.Equal(ReceiptInventoryImportStatus.Imported, result.Status);
        Assert.Empty(await AliasesAsync(test));
    }

    [Fact]
    public async Task ImportAsync_LearnsNothingWhenTheImportRollsBack()
    {
        using var test = await TestDatabase.CreateAsync();
        using (var db = test.Factory.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER FailLedgerInsert BEFORE INSERT ON ReceiptImportLedger BEGIN SELECT RAISE(ABORT, 'failed'); END;");
        }

        var result = await Importer(test).ImportAsync(Request(Walmart,
            Entry("BANANAS", ReceiptIngredientStatus.UserCorrected, "Plantains", "Bananas", 0.95m, IngredientMatchKind.Exact)));

        Assert.Equal(ReceiptInventoryImportStatus.Failed, result.Status);
        Assert.Empty(await AliasesAsync(test));
    }

    [Fact]
    public async Task ImportAsync_LearnsNothingWhenTheReceiptWasAlreadyImported()
    {
        using var test = await TestDatabase.CreateAsync();
        var receiptId = Guid.NewGuid();
        await Importer(test).ImportAsync(Request(Walmart, Entry("BANANAS", ReceiptIngredientStatus.Classified, "Bananas")) with { ReceiptId = receiptId });

        var second = await Importer(test).ImportAsync(Request(Walmart,
            Entry("BANANAS", ReceiptIngredientStatus.UserCorrected, "Plantains", "Bananas", 0.95m, IngredientMatchKind.Exact)) with { ReceiptId = receiptId });

        Assert.Equal(ReceiptInventoryImportStatus.AlreadyImported, second.Status);
        Assert.Empty(await AliasesAsync(test));
    }

    private static readonly RetailerIdentificationResult Walmart =
        new(RetailerIdentificationStatus.Identified, "Walmart", "WALMART SUPERCENTER");

    private static ReceiptInventoryImporter Importer(TestDatabase test)
        => new(test.Factory, NullLogger<ReceiptInventoryImporter>.Instance);

    private static ReceiptInventoryImportRequest Request(params ReceiptIngredientEntry[] entries)
        => new(Guid.NewGuid(), Guid.NewGuid(), entries);

    private static ReceiptInventoryImportRequest Request(RetailerIdentificationResult? retailer, params ReceiptIngredientEntry[] entries)
        => new(Guid.NewGuid(), Guid.NewGuid(), entries, Retailer: retailer);

    private static ReceiptIngredientEntry Entry(
        string description,
        ReceiptIngredientStatus status,
        string? name,
        string? suggestion = null,
        decimal? confidence = null,
        IngredientMatchKind? kind = null)
        => new(
            Guid.NewGuid(),
            description,
            status,
            name,
            suggestion ?? name,
            Quantity: 1m,
            Unit: MeasurementUnit.Count,
            ClassificationConfidence: confidence ?? 0.95m,
            MatchKind: kind,
            IncludeInInventory: status is ReceiptIngredientStatus.Classified or ReceiptIngredientStatus.UserCorrected);

    private static async Task AddIngredientAsync(TestDatabase test, string name)
    {
        using var db = test.Factory.CreateDbContext();
        db.Ingredients.Add(new IngredientEntity { Name = name, DefaultUnit = MeasurementUnit.Count });
        await db.SaveChangesAsync();
    }

    private static async Task<List<IngredientAliasEntity>> AliasesAsync(TestDatabase test)
    {
        using var db = test.Factory.CreateDbContext();
        return await db.IngredientAliases.AsNoTracking().ToListAsync();
    }
}