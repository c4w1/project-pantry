using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Atomically imports reviewed receipt entries into inventory and purchase history.
/// ImportId provides retry/idempotency protection; a ReceiptId already in the ledger
/// is never imported a second time, whatever ImportId it arrives with.
/// </summary>
public sealed class ReceiptInventoryImporter(
    IDbContextFactory<PantryDbContext> contextFactory,
    ILogger<ReceiptInventoryImporter> logger)
    : IReceiptInventoryImporter
{
    public async Task<bool> IsReceiptImportedAsync(
        Guid receiptId,
        CancellationToken cancellationToken = default)
    {
        await using var db =
            await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.ReceiptImportLedger
            .AsNoTracking()
            .AnyAsync(x => x.ReceiptId == receiptId, cancellationToken);
    }

    public async Task<ReceiptInventoryImportResult> ImportAsync(
        ReceiptInventoryImportRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationErrors =
            ReceiptContractValidation.ValidateImportRequest(request);

        if (validationErrors.Count > 0)
        {
            return new ReceiptInventoryImportResult(
                ReceiptInventoryImportStatus.ValidationFailed,
                [],
                [],
                validationErrors
                    .Select(error => new ReceiptImportIssue(
                        ReceiptImportIssueCode.InvalidRequest,
                        error))
                    .ToList());
        }

        var fingerprint = CreateFingerprint(request);

        await using var db =
            await contextFactory.CreateDbContextAsync(cancellationToken);

        var duplicate =
            await FindDuplicateImportAsync(db, request, fingerprint, cancellationToken);

        if (duplicate is not null)
        {
            return duplicate;
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            // Check again after opening the transaction in case another
            // import completed between the first read and this transaction.
            duplicate =
                await FindDuplicateImportAsync(db, request, fingerprint, cancellationToken);

            if (duplicate is not null)
            {
                await transaction.RollbackAsync(cancellationToken);

                return duplicate;
            }

            var inventoryChanges =
                new List<InventoryImportChange>();

            var purchaseHistoryRecords =
                new List<PurchaseHistoryRecord>();

            var retailerName =
                request.Retailer?.Status ==
                    RetailerIdentificationStatus.Identified
                    ? request.Retailer.NormalizedName?.Trim()
                    : null;

            foreach (var entry in request.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var normalizedIngredientName =
                    entry.Status is
                        ReceiptIngredientStatus.Classified or
                        ReceiptIngredientStatus.UserCorrected
                        ? entry.IngredientName?.Trim()
                        : null;

                var historyRecord = new PurchaseHistoryRecord(
                    request.ImportId,
                    request.ReceiptId,
                    entry.EntryId,
                    entry.ReceiptDescription,
                    normalizedIngredientName,
                    entry.Status,
                    entry.ProductIdentifier,
                    entry.Quantity,
                    entry.Unit,
                    request.PurchaseDate,
                    retailerName,
                    OcrLineSequenceNumber: entry.OcrLineSequenceNumber);

                purchaseHistoryRecords.Add(historyRecord);

                db.PurchaseHistory.Add(
                    new PurchaseHistoryEntity
                    {
                        ImportId = historyRecord.ImportId,
                        ReceiptId = historyRecord.ReceiptId,
                        EntryId = historyRecord.EntryId,
                        ReceiptDescription =
                            historyRecord.ReceiptDescription,
                        IngredientName =
                            historyRecord.IngredientName,
                        ClassificationStatus =
                            historyRecord.ClassificationStatus,
                        ProductIdentifier =
                            historyRecord.ProductIdentifier,
                        Quantity = historyRecord.Quantity,
                        Unit = historyRecord.Unit,
                        PurchaseDate = historyRecord.PurchaseDate,
                            RetailerName = historyRecord.RetailerName,
                            OcrLineSequenceNumber = historyRecord.OcrLineSequenceNumber
                    });

                if (entry.Status is
                    ReceiptIngredientStatus.Uncertain or
                    ReceiptIngredientStatus.Unresolved or
                    ReceiptIngredientStatus.NonFood)
                {
                    inventoryChanges.Add(
                        new InventoryImportChange(
                            entry.EntryId,
                            normalizedIngredientName,
                            InventoryImportAction
                                .PurchaseHistoryOnlyUnresolvedOrNonFood,
                            entry.Quantity,
                            entry.Unit));

                    continue;
                }

                if (!entry.IncludeInInventory)
                {
                    inventoryChanges.Add(
                        new InventoryImportChange(
                            entry.EntryId,
                            normalizedIngredientName,
                            InventoryImportAction
                                .PurchaseHistoryOnlyNotSelected,
                            entry.Quantity,
                            entry.Unit));

                    continue;
                }

                if (!entry.Quantity.HasValue ||
                    !entry.Unit.HasValue)
                {
                    inventoryChanges.Add(
                        new InventoryImportChange(
                            entry.EntryId,
                            normalizedIngredientName,
                            InventoryImportAction
                                .PurchaseHistoryOnlyMissingQuantity,
                            entry.Quantity,
                            entry.Unit));

                    continue;
                }

                if (string.IsNullOrWhiteSpace(
                        normalizedIngredientName))
                {
                    throw new InvalidOperationException(
                        $"Entry {entry.EntryId} has no normalized ingredient name.");
                }

                var ingredient =
                    await db.Ingredients
                        .FirstOrDefaultAsync(
                            x => x.Name ==
                                normalizedIngredientName,
                            cancellationToken);

                if (ingredient is null)
                {
                    ingredient = new IngredientEntity
                    {
                        Name = normalizedIngredientName,
                        DefaultUnit = entry.Unit.Value
                    };

                    db.Ingredients.Add(ingredient);

                    // Save here so the generated ingredient ID is available
                    // for the inventory row. This is still inside the same
                    // transaction and will roll back if anything later fails.
                    await db.SaveChangesAsync(cancellationToken);
                }

                var quantity =
                    ConvertQuantity(entry.Quantity.Value);

                var inventoryItem =
                    new InventoryItemEntity
                    {
                        IngredientId = ingredient.Id,
                        Quantity = quantity,
                        Unit = entry.Unit.Value,
                        PurchaseDate = request.PurchaseDate,
                        ExpirationDate = entry.ExpirationDate,
                        Store = retailerName,
                        StorageLocation = StorageLocation.Pantry
                    };

                db.InventoryItems.Add(inventoryItem);

                // Generate the inventory row ID for the result contract.
                await db.SaveChangesAsync(cancellationToken);

                var historyEntity = await db.PurchaseHistory
                    .SingleAsync(record => record.ImportId == request.ImportId && record.EntryId == entry.EntryId,
                        cancellationToken);
                historyEntity.IngredientId = ingredient.Id;
                historyEntity.InventoryItemId = inventoryItem.Id;

                var historyIndex = purchaseHistoryRecords.FindIndex(record => record.EntryId == entry.EntryId);
                purchaseHistoryRecords[historyIndex] = historyRecord with
                {
                    IngredientId = ingredient.Id,
                    InventoryItemId = inventoryItem.Id,
                    OcrLineSequenceNumber = entry.OcrLineSequenceNumber
                };

                inventoryChanges.Add(
                    new InventoryImportChange(
                        entry.EntryId,
                        normalizedIngredientName,
                        InventoryImportAction.InventoryRowCreated,
                        entry.Quantity,
                        entry.Unit,
                        inventoryItem.Id));
            }

            db.ReceiptImportLedger.Add(
                new ReceiptImportLedgerEntity
                {
                    ImportId = request.ImportId,
                    ReceiptId = request.ReceiptId,
                    Fingerprint = fingerprint,
                    ImportedAt = DateTime.UtcNow
                });

            await db.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return new ReceiptInventoryImportResult(
                ReceiptInventoryImportStatus.Imported,
                inventoryChanges,
                purchaseHistoryRecords,
                []);
        }
        catch (OperationCanceledException)
        {
            await transaction.RollbackAsync(
                CancellationToken.None);

            throw;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(
                CancellationToken.None);

            logger.LogError(
                ex,
                "Receipt {ReceiptId} import {ImportId} failed and was rolled back",
                request.ReceiptId,
                request.ImportId);

            // Issues reach the review page, so the exception text stays in the log.
            return new ReceiptInventoryImportResult(
                ReceiptInventoryImportStatus.Failed,
                [],
                [],
                [
                    new ReceiptImportIssue(
                        ReceiptImportIssueCode.PersistenceError,
                        "Nothing was added to your pantry. Please try again.")
                ]);
        }
    }

    /// <summary>
    /// The result to return without writing anything, or null if this import is new. The ImportId
    /// checks come first so reusing an ImportId with different data is still reported as a conflict.
    /// </summary>
    private static async Task<ReceiptInventoryImportResult?> FindDuplicateImportAsync(
        PantryDbContext db,
        ReceiptInventoryImportRequest request,
        string fingerprint,
        CancellationToken cancellationToken)
    {
        var existingImport =
            await db.ReceiptImportLedger
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.ImportId == request.ImportId,
                    cancellationToken);

        if (existingImport is not null)
        {
            return existingImport.Fingerprint == fingerprint
                ? AlreadyImportedResult()
                : new ReceiptInventoryImportResult(
                    ReceiptInventoryImportStatus.IdempotencyConflict,
                    [],
                    [],
                    [
                        new ReceiptImportIssue(
                            ReceiptImportIssueCode.IdempotencyConflict,
                            "This ImportId was already used for different receipt data.")
                    ]);
        }

        var receiptAlreadyImported =
            await db.ReceiptImportLedger
                .AsNoTracking()
                .AnyAsync(
                    x => x.ReceiptId == request.ReceiptId,
                    cancellationToken);

        return receiptAlreadyImported ? AlreadyImportedResult() : null;
    }

    private static ReceiptInventoryImportResult AlreadyImportedResult() =>
        new(ReceiptInventoryImportStatus.AlreadyImported, [], [], []);

    private static double ConvertQuantity(decimal quantity)
    {
        if (quantity <= 0)
        {
            throw new InvalidOperationException(
                "Inventory quantity must be greater than zero.");
        }

        var converted = (double)quantity;

        if (double.IsInfinity(converted) ||
            double.IsNaN(converted))
        {
            throw new InvalidOperationException(
                "Inventory quantity could not be represented safely.");
        }

        return converted;
    }

    private static string CreateFingerprint(
        ReceiptInventoryImportRequest request)
    {
        var canonicalRequest = new
        {
            request.ReceiptId,
            request.PurchaseDate,
            Retailer = request.Retailer,
            Entries = request.Entries
                .OrderBy(entry => entry.EntryId)
                .ToArray()
        };

        var json =
            JsonSerializer.Serialize(canonicalRequest);

        var bytes =
            SHA256.HashData(
                Encoding.UTF8.GetBytes(json));

        return Convert.ToHexString(bytes);
    }
}