using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="IPurchaseHistoryRepository"/>
public sealed class PurchaseHistoryRepository(IDbContextFactory<PantryDbContext> contextFactory) : IPurchaseHistoryRepository
{
    public async Task<bool> SaveImportAsync(
        IReadOnlyList<PurchaseHistoryRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);
        ValidateRecords(records);

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var added = await StageImportAsync(db, records, cancellationToken);
        if (added)
            await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return added;
    }

    public async Task<bool> StageImportAsync(
        PantryDbContext context,
        IReadOnlyList<PurchaseHistoryRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(records);
        if (context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Purchase history must be staged inside the import transaction.");
        ValidateRecords(records);

        var existing = await context.PurchaseHistory
            .Where(record => record.ImportId == records[0].ImportId)
            .ToListAsync(cancellationToken);
        if (existing.Count > 0)
        {
            var existingByEntry = existing.ToDictionary(record => record.EntryId);
            var isExactReplay = existing.Count == records.Count
                && records.All(record => existingByEntry.TryGetValue(record.EntryId, out var stored)
                    && Matches(stored, record));
            if (!isExactReplay)
                throw new InvalidOperationException("ImportId already contains different purchase history records.");

            return false;
        }

        await ValidateLinksAsync(context, records, cancellationToken);
        context.PurchaseHistory.AddRange(records.Select(ToEntity));
        return true;
    }

    public async Task<IReadOnlyList<PurchaseHistoryRecord>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.PurchaseHistory.AsNoTracking()
            .OrderByDescending(record => record.PurchaseDate).ThenBy(record => record.ReceiptId).ThenBy(record => record.EntryId)
            .Select(record => ToRecord(record))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PurchaseHistoryRecord>> GetByImportIdAsync(Guid importId, CancellationToken cancellationToken = default)
        => await GetMatchingAsync(record => record.ImportId == importId, cancellationToken);

    public async Task<IReadOnlyList<PurchaseHistoryRecord>> GetByReceiptIdAsync(Guid receiptId, CancellationToken cancellationToken = default)
        => await GetMatchingAsync(record => record.ReceiptId == receiptId, cancellationToken);

    public async Task<IReadOnlyList<PurchaseHistoryRecord>> GetByIngredientIdAsync(int ingredientId, CancellationToken cancellationToken = default)
        => await GetMatchingAsync(record => record.IngredientId == ingredientId, cancellationToken);

    public async Task<IReadOnlyList<PurchaseHistoryRecord>> GetByRetailerNameAsync(
        string retailerName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(retailerName);
        var normalizedName = retailerName.Trim();
        return await GetMatchingAsync(
            record => record.RetailerName != null
                && EF.Functions.Collate(record.RetailerName.Trim(), "NOCASE") == normalizedName,
            cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetRetailerNamesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var names = await db.PurchaseHistory.AsNoTracking()
            .Where(record => record.RetailerName != null)
            .Select(record => record.RetailerName!)
            .ToListAsync(cancellationToken);

        return names.Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<string?> GetMostRecentRetailerForIngredientAsync(
        int ingredientId,
        CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var retailerName = await db.PurchaseHistory.AsNoTracking()
            .Where(record => record.IngredientId == ingredientId)
            .OrderByDescending(record => record.PurchaseDate)
            .ThenByDescending(record => record.Id)
            .Select(record => record.RetailerName)
            .FirstOrDefaultAsync(cancellationToken);

        return string.IsNullOrWhiteSpace(retailerName) ? null : retailerName.Trim();
    }

    private async Task<IReadOnlyList<PurchaseHistoryRecord>> GetMatchingAsync(
        System.Linq.Expressions.Expression<Func<PurchaseHistoryEntity, bool>> predicate,
        CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.PurchaseHistory.AsNoTracking().Where(predicate)
            .OrderByDescending(record => record.PurchaseDate).ThenBy(record => record.EntryId)
            .Select(record => ToRecord(record))
            .ToListAsync(cancellationToken);
    }

    private static async Task ValidateLinksAsync(
        PantryDbContext db,
        IReadOnlyList<PurchaseHistoryRecord> records,
        CancellationToken cancellationToken)
    {
        var ingredientIds = records.Where(record => record.IngredientId.HasValue)
            .Select(record => record.IngredientId!.Value).Distinct().ToArray();
        var inventoryIds = records.Where(record => record.InventoryItemId.HasValue)
            .Select(record => record.InventoryItemId!.Value).Distinct().ToArray();
        var existingIngredientIds = await db.Ingredients.Where(ingredient => ingredientIds.Contains(ingredient.Id))
            .Select(ingredient => ingredient.Id).ToListAsync(cancellationToken);
        if (existingIngredientIds.Count != ingredientIds.Length)
            throw new ArgumentException("A purchase history record references an unknown ingredient.", nameof(records));

        var inventoryLinks = await db.InventoryItems.Where(item => inventoryIds.Contains(item.Id))
            .Select(item => new { item.Id, item.IngredientId }).ToListAsync(cancellationToken);
        if (inventoryLinks.Count != inventoryIds.Length)
            throw new ArgumentException("A purchase history record references an unknown inventory item.", nameof(records));

        foreach (var record in records.Where(record => record.InventoryItemId.HasValue && record.IngredientId.HasValue))
        {
            var inventory = inventoryLinks.Single(item => item.Id == record.InventoryItemId);
            if (inventory.IngredientId != record.IngredientId)
                throw new ArgumentException("The linked inventory item does not belong to the linked ingredient.", nameof(records));
        }
    }

    private static void ValidateRecords(IReadOnlyList<PurchaseHistoryRecord> records)
    {
        if (records.Count == 0)
            throw new ArgumentException("At least one purchase history record is required.", nameof(records));

        var first = records[0];
        if (first.ImportId == Guid.Empty || first.ReceiptId == Guid.Empty)
            throw new ArgumentException("ImportId and ReceiptId must not be empty.", nameof(records));
        if (records.Any(record => record.ImportId != first.ImportId || record.ReceiptId != first.ReceiptId))
            throw new ArgumentException("All purchase history records must belong to the same import and receipt.", nameof(records));
        if (records.Select(record => record.EntryId).Distinct().Count() != records.Count)
            throw new ArgumentException("EntryId values must be unique within an import.", nameof(records));
        if (records.Any(record => record.EntryId == Guid.Empty || string.IsNullOrWhiteSpace(record.ReceiptDescription)))
            throw new ArgumentException("Each purchase history record requires an EntryId and receipt description.", nameof(records));
        if (records.Any(record => record.Quantity is <= 0 || record.Quantity.HasValue != record.Unit.HasValue))
            throw new ArgumentException("Quantity and Unit must both be absent or both be present with a positive quantity.", nameof(records));
    }

    private static bool Matches(PurchaseHistoryEntity stored, PurchaseHistoryRecord record)
        => stored.ReceiptId == record.ReceiptId
            && stored.ReceiptDescription == record.ReceiptDescription
            && stored.IngredientName == record.IngredientName
            && stored.ClassificationStatus == record.ClassificationStatus
            && stored.ProductIdentifier == record.ProductIdentifier
            && stored.Quantity == record.Quantity
            && stored.Unit == record.Unit
            && stored.PurchaseDate == record.PurchaseDate
            && stored.RetailerName == record.RetailerName
            && stored.IngredientId == record.IngredientId
            && stored.InventoryItemId == record.InventoryItemId
            && stored.OcrLineSequenceNumber == record.OcrLineSequenceNumber;

    private static PurchaseHistoryEntity ToEntity(PurchaseHistoryRecord record)
        => new()
        {
            ImportId = record.ImportId,
            ReceiptId = record.ReceiptId,
            EntryId = record.EntryId,
            ReceiptDescription = record.ReceiptDescription,
            IngredientName = record.IngredientName,
            ClassificationStatus = record.ClassificationStatus,
            ProductIdentifier = record.ProductIdentifier,
            Quantity = record.Quantity,
            Unit = record.Unit,
            PurchaseDate = record.PurchaseDate,
            RetailerName = record.RetailerName,
            IngredientId = record.IngredientId,
            InventoryItemId = record.InventoryItemId,
            OcrLineSequenceNumber = record.OcrLineSequenceNumber
        };

    private static PurchaseHistoryRecord ToRecord(PurchaseHistoryEntity entity)
        => new(
            entity.ImportId,
            entity.ReceiptId,
            entity.EntryId,
            entity.ReceiptDescription,
            entity.IngredientName,
            entity.ClassificationStatus,
            entity.ProductIdentifier,
            entity.Quantity,
            entity.Unit,
            entity.PurchaseDate,
            entity.RetailerName,
            entity.IngredientId,
            entity.InventoryItemId,
            entity.OcrLineSequenceNumber);
}