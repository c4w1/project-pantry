using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

/// <summary>
/// End-to-end receipt pipeline coverage.
///
/// These tests intentionally use the swappable fixture OCR processor instead
/// of Tesseract so they remain deterministic and do not depend on a locally
/// installed OCR engine.
///
/// Pipeline under test:
///
/// Fixture OCR
///     -> receipt parsing
///     -> ingredient classification
///     -> retailer identification
///     -> inventory import
///     -> SQLite inventory + purchase history
/// </summary>
public sealed class ReceiptPipelineEndToEndTests
{
    [Fact]
    public async Task TargetReceipt_FlowsFromOcrThroughInventoryAndPurchaseHistory()
    {
        using var testDatabase =
            await TestDatabase.CreateAsync();

        var receiptId =
            Guid.NewGuid();

        IReceiptOcrProcessor ocrProcessor =
            new FixtureReceiptOcrProcessor(
                ReceiptFixtures.TargetMixed);

        var parser =
            new ReceiptIngredientParser(
                new RuleBasedIngredientClassifier(),
                new AliasRepository(testDatabase.Factory),
                new IngredientRepository(testDatabase.Factory),
                NullLogger<ReceiptIngredientParser>.Instance);

        var retailerIdentifier =
            new RetailerIdentifier();

        var importer =
            new ReceiptInventoryImporter(
                testDatabase.Factory,
                NullLogger<ReceiptInventoryImporter>.Instance);

        //
        // OCR
        //
        var ocrResult =
            await ocrProcessor.ExtractAsync(
                new ReceiptImageInput(
                    receiptId,
                    Stream.Null,
                    "image/png"));

        Assert.Equal(
            receiptId,
            ocrResult.ReceiptId);

        Assert.NotEqual(
            ReceiptOcrStatus.Failed,
            ocrResult.Status);

        //
        // Parse + classify
        //
        var entries =
            await parser.ParseAsync(
                ocrResult);

        Assert.Equal(
            8,
            entries.Count);

        Assert.Contains(
            entries,
            entry =>
                entry.IngredientName ==
                "Spaghetti");

        Assert.Contains(
            entries,
            entry =>
                entry.IngredientName ==
                "Marinara Sauce");

        Assert.Contains(
            entries,
            entry =>
                entry.IngredientName ==
                "Spinach");

        Assert.Contains(
            entries,
            entry =>
                entry.IngredientName ==
                "Parmesan Cheese");

        Assert.Contains(
            entries,
            entry =>
                entry.IngredientName ==
                "Garlic");

        //
        // Retailer identification
        //
        var retailer =
            await retailerIdentifier
                .IdentifyAsync(
                    ocrResult);

        Assert.Equal(
            RetailerIdentificationStatus.Identified,
            retailer.Status);

        Assert.Equal(
            "Target",
            retailer.NormalizedName);

        //
        // Import
        //
        var request =
            new ReceiptInventoryImportRequest(
                ImportId: Guid.NewGuid(),
                ReceiptId: receiptId,
                Entries: entries,
                PurchaseDate:
                    new DateOnly(
                        2026,
                        10,
                        15),
                Retailer: retailer);

        var result =
            await importer.ImportAsync(
                request);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            result.Status);

        Assert.Empty(
            result.Issues);

        //
        // Five food products should enter inventory.
        //
        var inventoryChanges =
            result.InventoryChanges
                .Where(change =>
                    change.Action ==
                    InventoryImportAction
                        .InventoryRowCreated)
                .ToList();

        Assert.Equal(
            5,
            inventoryChanges.Count);

        //
        // All eight purchased lines, including non-food items,
        // should remain in purchase history.
        //
        Assert.Equal(
            8,
            result.PurchaseHistoryRecords.Count);

        //
        // Verify the real SQLite database state.
        //
        await using var db =
            testDatabase.Factory
                .CreateDbContext();

        var inventory =
            await db.InventoryItems
                .Include(item =>
                    item.Ingredient)
                .ToListAsync();

        Assert.Equal(
            5,
            inventory.Count);

        Assert.Contains(
            inventory,
            item =>
                item.Ingredient!.Name ==
                "Spaghetti");

        Assert.Contains(
            inventory,
            item =>
                item.Ingredient!.Name ==
                "Marinara Sauce");

        Assert.Contains(
            inventory,
            item =>
                item.Ingredient!.Name ==
                "Spinach");

        Assert.Contains(
            inventory,
            item =>
                item.Ingredient!.Name ==
                "Parmesan Cheese");

        Assert.Contains(
            inventory,
            item =>
                item.Ingredient!.Name ==
                "Garlic");

        Assert.All(
            inventory,
            item =>
                Assert.Equal(
                    "Target",
                    item.Store));

        var purchaseHistory =
            await db.PurchaseHistory
                .ToListAsync();

        Assert.Equal(
            8,
            purchaseHistory.Count);

        Assert.All(
            purchaseHistory,
            row =>
                Assert.Equal(
                    "Target",
                    row.RetailerName));

        Assert.Equal(
            3,
            purchaseHistory.Count(
                row =>
                    row.ClassificationStatus ==
                    ReceiptIngredientStatus.NonFood));

        Assert.Equal(
            1,
            await db.ReceiptImportLedger
                .CountAsync());
    }

    [Fact]
    public async Task SameReceiptUploadedAgain_WithNewIds_IsBlockedAsDuplicate()
    {
        using var testDatabase =
            await TestDatabase.CreateAsync();

        var parser =
            new ReceiptIngredientParser(
                new RuleBasedIngredientClassifier(),
                new AliasRepository(testDatabase.Factory),
                new IngredientRepository(testDatabase.Factory),
                NullLogger<ReceiptIngredientParser>.Instance);

        var retailerIdentifier =
            new RetailerIdentifier();

        var importer =
            new ReceiptInventoryImporter(
                testDatabase.Factory,
                NullLogger<ReceiptInventoryImporter>.Instance);

        //
        // Simulate the first upload.
        //
        var firstOcr =
            ReceiptFixtures.LoadOcr(
                ReceiptFixtures.TargetMixed,
                Guid.NewGuid());

        var firstEntries =
            await parser.ParseAsync(
                firstOcr);

        var firstRetailer =
            await retailerIdentifier
                .IdentifyAsync(
                    firstOcr);

        var firstRequest =
            new ReceiptInventoryImportRequest(
                ImportId:
                    Guid.NewGuid(),
                ReceiptId:
                    firstOcr.ReceiptId,
                Entries:
                    firstEntries,
                Retailer:
                    firstRetailer);

        var firstResult =
            await importer.ImportAsync(
                firstRequest);

        Assert.Equal(
            ReceiptInventoryImportStatus.Imported,
            firstResult.Status);

        //
        // Simulate uploading the exact same physical receipt again.
        //
        // Both ReceiptId and ImportId are deliberately new.
        //
        var secondOcr =
            ReceiptFixtures.LoadOcr(
                ReceiptFixtures.TargetMixed,
                Guid.NewGuid());

        var secondEntries =
            await parser.ParseAsync(
                secondOcr);

        var secondRetailer =
            await retailerIdentifier
                .IdentifyAsync(
                    secondOcr);

        var secondRequest =
            new ReceiptInventoryImportRequest(
                ImportId:
                    Guid.NewGuid(),
                ReceiptId:
                    secondOcr.ReceiptId,
                Entries:
                    secondEntries,
                Retailer:
                    secondRetailer);

        var secondResult =
            await importer.ImportAsync(
                secondRequest);

        Assert.Equal(
            ReceiptInventoryImportStatus.AlreadyImported,
            secondResult.Status);

        //
        // The second upload must have no database effects.
        //
        await using var db =
            testDatabase.Factory
                .CreateDbContext();

        Assert.Equal(
            5,
            await db.InventoryItems
                .CountAsync());

        Assert.Equal(
            8,
            await db.PurchaseHistory
                .CountAsync());

        Assert.Equal(
            1,
            await db.ReceiptImportLedger
                .CountAsync());
    }
}