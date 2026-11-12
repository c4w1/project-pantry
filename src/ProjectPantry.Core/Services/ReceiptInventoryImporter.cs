using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Atomically imports reviewed receipt entries into inventory and purchase history, and learns
/// the names the user decided (<see cref="IngredientClassificationPolicy.IsUserNameDecision"/>)
/// as aliases for that store. All of it commits or rolls back together.
/// ImportId provides retry/idempotency protection; a ReceiptId already in the ledger
/// is never imported a second time, whatever ImportId it arrives with. Neither is a receipt
/// with the same retailer, purchase date and lines as one already imported, which is how the
/// same paper receipt scanned twice arrives.
///
/// Stock is consolidated: a purchase is added to an existing pantry row with the same
/// ingredient, unit, storage location and expiration date, and gets a row of its own otherwise.
/// </summary>
public sealed class ReceiptInventoryImporter(
    IDbContextFactory<PantryDbContext> contextFactory,
    ILogger<ReceiptInventoryImporter> logger,
    IAliasRepository? aliases = null)
    : IReceiptInventoryImporter
{
    private readonly IAliasRepository _aliases = aliases ?? new AliasRepository(contextFactory);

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

            // Same-name matching only: nobody reviews a name after this point.
            var knownNames =
                await db.Ingredients
                    .AsNoTracking()
                    .Select(x => x.Name)
                    .ToListAsync(cancellationToken);

            var learnedItems =
                new List<ConfirmedReceiptItem>();

            foreach (var entry in request.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var normalizedIngredientName =
                    entry.Status is
                        ReceiptIngredientStatus.Classified or
                        ReceiptIngredientStatus.UserCorrected
                        ? ReuseKnownName(entry.IngredientName, knownNames)
                        : null;

                var aliasKey =
                    ProductNameNormalizer.AliasKey(entry.ReceiptDescription);

                if (aliasKey.Length > 0 &&
                    IngredientClassificationPolicy.IsUserNameDecision(entry))
                {
                    learnedItems.Add(
                        new ConfirmedReceiptItem(
                            aliasKey,
                            normalizedIngredientName!));
                }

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

                // Matching stock is consolidated. The expiration date is part of the match:
                // two purchases that expire on different days can't share one row without
                // losing one of the dates.
                var inventoryItem =
                    await db.InventoryItems
                        .FirstOrDefaultAsync(
                            existing =>
                                existing.IngredientId == ingredient.Id &&
                                existing.Unit == entry.Unit.Value &&
                                existing.StorageLocation == StorageLocation.Pantry &&
                                existing.ExpirationDate == entry.ExpirationDate,
                            cancellationToken);

                InventoryImportAction action;

                if (inventoryItem is null)
                {
                    inventoryItem =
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
                    action = InventoryImportAction.InventoryRowCreated;
                }
                else
                {
                    inventoryItem.Quantity += quantity;

                    // The row now holds more than one purchase: keep the latest purchase date,
                    // and only keep a store when every purchase came from it.
                    if (request.PurchaseDate.HasValue &&
                        (!inventoryItem.PurchaseDate.HasValue ||
                         request.PurchaseDate.Value > inventoryItem.PurchaseDate.Value))
                    {
                        inventoryItem.PurchaseDate = request.PurchaseDate;
                    }

                    if (string.IsNullOrWhiteSpace(inventoryItem.Store))
                    {
                        inventoryItem.Store = retailerName;
                    }
                    else if (!string.IsNullOrWhiteSpace(retailerName) &&
                             !string.Equals(inventoryItem.Store, retailerName, StringComparison.OrdinalIgnoreCase))
                    {
                        inventoryItem.Store = null;
                    }

                    action = InventoryImportAction.InventoryRowUpdated;
                }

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
                        action,
                        entry.Quantity,
                        entry.Unit,
                        inventoryItem.Id));
            }

            await _aliases.StageUpsertAsync(
                db,
                learnedItems,
                retailerName,
                cancellationToken);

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

        // The same scan under a new ImportId, or the same paper receipt scanned again under new IDs.
        var receiptAlreadyImported =
            await db.ReceiptImportLedger
                .AsNoTracking()
                .AnyAsync(
                    x => x.ReceiptId == request.ReceiptId || x.Fingerprint == fingerprint,
                    cancellationToken);

        return receiptAlreadyImported ? AlreadyImportedResult() : null;
    }

    private static ReceiptInventoryImportResult AlreadyImportedResult() =>
        new(ReceiptInventoryImportStatus.AlreadyImported, [], [], []);

    /// <summary>
    /// The stored spelling of this name, so "chicken breasts" lands on "Chicken Breast". A name seen
    /// for the first time joins the list, so two spellings on one receipt become one ingredient.
    /// </summary>
    private static string? ReuseKnownName(string? name, List<string> knownNames)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return trimmed;
        }

        var known = IngredientNameMatcher.MatchSameName(trimmed, knownNames);
        if (known is not null)
        {
            return known;
        }

        knownNames.Add(trimmed);
        return trimmed;
    }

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

    /// <summary>
    /// Identifies what was bought, not this particular scan: the retailer, the purchase date and
    /// the lines, with no IDs. Two scans of one paper receipt get the same fingerprint, and so do
    /// retries of one import. The purchase date is included so that buying the same things again
    /// on another day is a new receipt, not a duplicate.
    /// </summary>
    private static string CreateFingerprint(
        ReceiptInventoryImportRequest request)
    {
        var canonicalEntries =
            request.Entries
                .Select(entry => new
                {
                    ReceiptDescription = NormalizeFingerprintText(entry.ReceiptDescription),
                    IngredientName = NormalizeFingerprintText(entry.IngredientName),
                    ProductIdentifier = NormalizeFingerprintText(entry.ProductIdentifier),
                    entry.Status,
                    entry.Quantity,
                    entry.Unit,
                    entry.IncludeInInventory
                })
                .OrderBy(entry => entry.ReceiptDescription)
                .ThenBy(entry => entry.ProductIdentifier)
                .ThenBy(entry => entry.IngredientName)
                .ThenBy(entry => entry.Quantity)
                .ThenBy(entry => entry.Unit)
                .ToArray();

        var canonicalRequest = new
        {
            Retailer =
                request.Retailer?.Status == RetailerIdentificationStatus.Identified
                    ? NormalizeFingerprintText(request.Retailer.NormalizedName)
                    : null,
            request.PurchaseDate,
            Entries = canonicalEntries
        };

        var json =
            JsonSerializer.Serialize(canonicalRequest);

        var bytes =
            SHA256.HashData(
                Encoding.UTF8.GetBytes(json));

        return Convert.ToHexString(bytes);
    }

    private static string? NormalizeFingerprintText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var words =
            value
                .Trim()
                .ToLowerInvariant()
                .Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        return string.Join(' ', words);
    }
}