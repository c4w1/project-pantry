using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Atomically imports reviewed receipt entries into inventory and purchase history.
///
/// ImportId protects retries of the same logical import.
/// Fingerprint protects against importing the same receipt contents more than once.
///
/// Matching pantry stock is consolidated by ingredient, measurement unit,
/// and storage location.
/// </summary>
public sealed class ReceiptInventoryImporter(
    IDbContextFactory<PantryDbContext> contextFactory)
    : IReceiptInventoryImporter
{
    public async Task<ReceiptInventoryImportResult> ImportAsync(
        ReceiptInventoryImportRequest request,
        CancellationToken cancellationToken = default)
    {
        var validationErrors =
            ReceiptContractValidation.ValidateImportRequest(
                request);

        if (validationErrors.Count > 0)
        {
            return new ReceiptInventoryImportResult(
                ReceiptInventoryImportStatus.ValidationFailed,
                [],
                [],
                validationErrors
                    .Select(error =>
                        new ReceiptImportIssue(
                            ReceiptImportIssueCode.InvalidRequest,
                            error))
                    .ToList());
        }

        var fingerprint =
            CreateReceiptFingerprint(
                request);

        await using var db =
            await contextFactory.CreateDbContextAsync(
                cancellationToken);

        var existingImport =
            await db.ReceiptImportLedger
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    entry =>
                        entry.ImportId ==
                        request.ImportId,
                    cancellationToken);

        if (existingImport is not null)
        {
            if (existingImport.Fingerprint ==
                fingerprint)
            {
                return AlreadyImported();
            }

            return IdempotencyConflict();
        }

        var duplicateReceipt =
            await db.ReceiptImportLedger
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    entry =>
                        entry.Fingerprint ==
                        fingerprint,
                    cancellationToken);

        if (duplicateReceipt is not null)
        {
            return AlreadyImported();
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                cancellationToken);

        try
        {
            existingImport =
                await db.ReceiptImportLedger
                    .FirstOrDefaultAsync(
                        entry =>
                            entry.ImportId ==
                            request.ImportId,
                        cancellationToken);

            if (existingImport is not null)
            {
                await transaction.RollbackAsync(
                    cancellationToken);

                if (existingImport.Fingerprint ==
                    fingerprint)
                {
                    return AlreadyImported();
                }

                return IdempotencyConflict();
            }

            duplicateReceipt =
                await db.ReceiptImportLedger
                    .FirstOrDefaultAsync(
                        entry =>
                            entry.Fingerprint ==
                            fingerprint,
                    cancellationToken);

            if (duplicateReceipt is not null)
            {
                await transaction.RollbackAsync(
                    cancellationToken);

                return AlreadyImported();
            }

            var inventoryChanges =
                new List<InventoryImportChange>();

            var purchaseHistoryRecords =
                new List<PurchaseHistoryRecord>();

            var retailerName =
                request.Retailer?.Status ==
                RetailerIdentificationStatus.Identified
                    ? request.Retailer
                        .NormalizedName?
                        .Trim()
                    : null;

            foreach (var entry in request.Entries)
            {
                cancellationToken
                    .ThrowIfCancellationRequested();

                var normalizedIngredientName =
                    entry.Status is
                        ReceiptIngredientStatus.Classified
                        or
                        ReceiptIngredientStatus.UserCorrected
                            ? entry.IngredientName?.Trim()
                            : null;

                IngredientEntity? ingredient =
                    null;

                InventoryItemEntity? inventoryItem =
                    null;

                var action =
                    InventoryImportAction
                        .PurchaseHistoryOnlyUnresolvedOrNonFood;

                if (entry.Status is
                    ReceiptIngredientStatus.Uncertain
                    or
                    ReceiptIngredientStatus.Unresolved
                    or
                    ReceiptIngredientStatus.NonFood)
                {
                    action =
                        InventoryImportAction
                            .PurchaseHistoryOnlyUnresolvedOrNonFood;
                }
                else if (!entry.IncludeInInventory)
                {
                    action =
                        InventoryImportAction
                            .PurchaseHistoryOnlyNotSelected;
                }
                else if (!entry.Quantity.HasValue ||
                         !entry.Unit.HasValue)
                {
                    action =
                        InventoryImportAction
                            .PurchaseHistoryOnlyMissingQuantity;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(
                            normalizedIngredientName))
                    {
                        throw new InvalidOperationException(
                            $"Entry {entry.EntryId} has no normalized ingredient name.");
                    }

                    ingredient =
                        await db.Ingredients
                            .FirstOrDefaultAsync(
                                existing =>
                                    existing.Name ==
                                    normalizedIngredientName,
                                cancellationToken);

                    if (ingredient is null)
                    {
                        ingredient =
                            new IngredientEntity
                            {
                                Name =
                                    normalizedIngredientName,

                                DefaultUnit =
                                    entry.Unit.Value
                            };

                        db.Ingredients.Add(
                            ingredient);

                        await db.SaveChangesAsync(
                            cancellationToken);
                    }

                    var quantity =
                        ConvertQuantity(
                            entry.Quantity.Value);

                    inventoryItem =
                        await db.InventoryItems
                            .FirstOrDefaultAsync(
                                existing =>
                                    existing.IngredientId ==
                                    ingredient.Id
                                    &&
                                    existing.Unit ==
                                    entry.Unit.Value
                                    &&
                                    existing.StorageLocation ==
                                    StorageLocation.Pantry,
                                cancellationToken);

                    if (inventoryItem is null)
                    {
                        inventoryItem =
                            new InventoryItemEntity
                            {
                                IngredientId =
                                    ingredient.Id,

                                Quantity =
                                    quantity,

                                Unit =
                                    entry.Unit.Value,

                                PurchaseDate =
                                    request.PurchaseDate,

                                Store =
                                    retailerName,

                                StorageLocation =
                                    StorageLocation.Pantry
                            };

                        db.InventoryItems.Add(
                            inventoryItem);

                        await db.SaveChangesAsync(
                            cancellationToken);

                        action =
                            InventoryImportAction
                                .InventoryRowCreated;
                    }
                    else
                    {
                        inventoryItem.Quantity +=
                            quantity;

                        if (request.PurchaseDate.HasValue)
                        {
                            if (!inventoryItem
                                    .PurchaseDate
                                    .HasValue
                                ||
                                request.PurchaseDate.Value >
                                inventoryItem
                                    .PurchaseDate.Value)
                            {
                                inventoryItem.PurchaseDate =
                                    request.PurchaseDate;
                            }
                        }

                        if (string.IsNullOrWhiteSpace(
                                inventoryItem.Store))
                        {
                            inventoryItem.Store =
                                retailerName;
                        }
                        else if (
                            !string.IsNullOrWhiteSpace(
                                retailerName)
                            &&
                            !string.Equals(
                                inventoryItem.Store,
                                retailerName,
                                StringComparison
                                    .OrdinalIgnoreCase))
                        {
                            inventoryItem.Store =
                                null;
                        }

                        await db.SaveChangesAsync(
                            cancellationToken);

                        action =
                            InventoryImportAction
                                .InventoryRowUpdated;
                    }
                }

                var historyRecord =
                    new PurchaseHistoryRecord(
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
                        ingredient?.Id,
                        inventoryItem?.Id,
                        entry.OcrLineSequenceNumber);

                purchaseHistoryRecords.Add(
                    historyRecord);

                db.PurchaseHistory.Add(
                    new PurchaseHistoryEntity
                    {
                        ImportId =
                            historyRecord.ImportId,

                        ReceiptId =
                            historyRecord.ReceiptId,

                        EntryId =
                            historyRecord.EntryId,

                        ReceiptDescription =
                            historyRecord.ReceiptDescription,

                        IngredientName =
                            historyRecord.IngredientName,

                        ClassificationStatus =
                            historyRecord.ClassificationStatus,

                        ProductIdentifier =
                            historyRecord.ProductIdentifier,

                        Quantity =
                            historyRecord.Quantity,

                        Unit =
                            historyRecord.Unit,

                        PurchaseDate =
                            historyRecord.PurchaseDate,

                        RetailerName =
                            historyRecord.RetailerName,

                        IngredientId =
                            historyRecord.IngredientId,

                        InventoryItemId =
                            historyRecord.InventoryItemId,

                        OcrLineSequenceNumber =
                            historyRecord
                                .OcrLineSequenceNumber
                    });

                inventoryChanges.Add(
                    new InventoryImportChange(
                        entry.EntryId,
                        normalizedIngredientName,
                        action,
                        entry.Quantity,
                        entry.Unit,
                        inventoryItem?.Id));
            }

            db.ReceiptImportLedger.Add(
                new ReceiptImportLedgerEntity
                {
                    ImportId =
                        request.ImportId,

                    ReceiptId =
                        request.ReceiptId,

                    Fingerprint =
                        fingerprint,

                    ImportedAt =
                        DateTime.UtcNow
                });

            await db.SaveChangesAsync(
                cancellationToken);

            await transaction.CommitAsync(
                cancellationToken);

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
        catch (DbUpdateException ex)
        {
            await transaction.RollbackAsync(
                CancellationToken.None);

            return new ReceiptInventoryImportResult(
                ReceiptInventoryImportStatus.Failed,
                [],
                [],
                [
                    new ReceiptImportIssue(
                        ReceiptImportIssueCode.PersistenceError,
                        GetDatabaseErrorMessage(ex))
                ]);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(
                CancellationToken.None);

            return new ReceiptInventoryImportResult(
                ReceiptInventoryImportStatus.Failed,
                [],
                [],
                [
                    new ReceiptImportIssue(
                        ReceiptImportIssueCode.PersistenceError,
                        $"Receipt import failed: {ex.Message}")
                ]);
        }
    }

    private static ReceiptInventoryImportResult
        AlreadyImported()
    {
        return new ReceiptInventoryImportResult(
            ReceiptInventoryImportStatus.AlreadyImported,
            [],
            [],
            []);
    }

    private static ReceiptInventoryImportResult
        IdempotencyConflict()
    {
        return new ReceiptInventoryImportResult(
            ReceiptInventoryImportStatus.IdempotencyConflict,
            [],
            [],
            [
                new ReceiptImportIssue(
                    ReceiptImportIssueCode.IdempotencyConflict,
                    "This ImportId was already used for different receipt data.")
            ]);
    }

    private static string GetDatabaseErrorMessage(
        DbUpdateException exception)
    {
        var current =
            exception.InnerException;

        while (current?.InnerException is not null)
        {
            current =
                current.InnerException;
        }

        var detail =
            current?.Message
            ??
            exception.InnerException?.Message
            ??
            exception.Message;

        return
            $"Database error while importing receipt: {detail}";
    }

    private static double ConvertQuantity(
        decimal quantity)
    {
        if (quantity <= 0)
        {
            throw new InvalidOperationException(
                "Inventory quantity must be greater than zero.");
        }

        var converted =
            (double)quantity;

        if (double.IsInfinity(converted) ||
            double.IsNaN(converted))
        {
            throw new InvalidOperationException(
                "Inventory quantity could not be represented safely.");
        }

        return converted;
    }

    private static string CreateReceiptFingerprint(
        ReceiptInventoryImportRequest request)
    {
        var canonicalEntries =
            request.Entries
                .Select(entry =>
                    new
                    {
                        ReceiptDescription =
                            NormalizeFingerprintText(
                                entry.ReceiptDescription),

                        IngredientName =
                            NormalizeFingerprintText(
                                entry.IngredientName),

                        ProductIdentifier =
                            NormalizeFingerprintText(
                                entry.ProductIdentifier),

                        entry.Status,
                        entry.Quantity,
                        entry.Unit,
                        entry.IncludeInInventory
                    })
                .OrderBy(entry =>
                    entry.ReceiptDescription)
                .ThenBy(entry =>
                    entry.ProductIdentifier)
                .ThenBy(entry =>
                    entry.IngredientName)
                .ThenBy(entry =>
                    entry.Quantity)
                .ThenBy(entry =>
                    entry.Unit)
                .ToArray();

        var canonicalRequest =
            new
            {
                Retailer =
                    request.Retailer?.Status ==
                    RetailerIdentificationStatus.Identified
                        ? NormalizeFingerprintText(
                            request.Retailer
                                .NormalizedName)
                        : null,

                Entries =
                    canonicalEntries
            };

        var json =
            JsonSerializer.Serialize(
                canonicalRequest);

        var bytes =
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    json));

        return Convert.ToHexString(
            bytes);
    }

    private static string? NormalizeFingerprintText(
        string? value)
    {
        if (string.IsNullOrWhiteSpace(
                value))
        {
            return null;
        }

        var words =
            value
                .Trim()
                .ToLowerInvariant()
                .Split(
                    [' ', '\t', '\r', '\n'],
                    StringSplitOptions
                        .RemoveEmptyEntries);

        return string.Join(
            ' ',
            words);
    }
}