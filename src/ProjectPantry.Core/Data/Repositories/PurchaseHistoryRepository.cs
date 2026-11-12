using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="IPurchaseHistoryRepository"/>
public sealed class PurchaseHistoryRepository(IDbContextFactory<PantryDbContext> contextFactory) : IPurchaseHistoryRepository
{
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