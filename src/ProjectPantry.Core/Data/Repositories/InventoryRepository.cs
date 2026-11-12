using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="IInventoryRepository"/>
public sealed class InventoryRepository(
    IDbContextFactory<PantryDbContext> contextFactory)
    : IInventoryRepository
{
    public async Task<IReadOnlyList<InventoryItemEntity>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await ConsolidateDuplicatesAsync(
            cancellationToken);

        await using var db =
            await contextFactory.CreateDbContextAsync(
                cancellationToken);

        return await db.InventoryItems
            .AsNoTracking()
            .Include(x => x.Ingredient)
            .OrderBy(x => x.Ingredient!.Name)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<InventoryItemEntity?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        await using var db =
            await contextFactory.CreateDbContextAsync(
                cancellationToken);

        return await db.InventoryItems
            .AsNoTracking()
            .Include(x => x.Ingredient)
            .FirstOrDefaultAsync(
                x => x.Id == id,
                cancellationToken);
    }

    public async Task<IReadOnlyList<InventoryItemEntity>>
        GetByIngredientIdAsync(
            int ingredientId,
            CancellationToken cancellationToken = default)
    {
        await using var db =
            await contextFactory.CreateDbContextAsync(
                cancellationToken);

        return await db.InventoryItems
            .AsNoTracking()
            .Include(x => x.Ingredient)
            .Where(x =>
                x.IngredientId == ingredientId)
            .OrderBy(x =>
                x.ExpirationDate == null)
            .ThenBy(x =>
                x.ExpirationDate)
            .ThenBy(x =>
                x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<InventoryItemEntity>>
        GetExpiringAsync(
            DateOnly onOrBefore,
            CancellationToken cancellationToken = default)
    {
        await using var db =
            await contextFactory.CreateDbContextAsync(
                cancellationToken);

        return await db.InventoryItems
            .AsNoTracking()
            .Include(x => x.Ingredient)
            .Where(x =>
                x.ExpirationDate != null &&
                x.ExpirationDate <= onOrBefore)
            .OrderBy(x =>
                x.ExpirationDate)
            .ThenBy(x =>
                x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<InventoryItemEntity> AddAsync(
        InventoryItemEntity item,
        CancellationToken cancellationToken = default)
    {
        await SaveRowOnlyAsync(
            item,
            EntityState.Added,
            cancellationToken);

        return item;
    }

    public async Task UpdateAsync(
        InventoryItemEntity item,
        CancellationToken cancellationToken = default)
    {
        await SaveRowOnlyAsync(
            item,
            EntityState.Modified,
            cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        await using var db =
            await contextFactory.CreateDbContextAsync(
                cancellationToken);

        var deleted =
            await db.InventoryItems
                .Where(x => x.Id == id)
                .ExecuteDeleteAsync(
                    cancellationToken);

        return deleted > 0;
    }

    /// <summary>
    /// Collapses inventory rows that represent the same current stock:
    /// same ingredient, same measurement unit, and same storage location.
    ///
    /// Purchase history remains separate. Any history rows pointing at a
    /// duplicate inventory row are repointed to the surviving row.
    /// </summary>
    private async Task ConsolidateDuplicatesAsync(
        CancellationToken cancellationToken)
    {
        await using var db =
            await contextFactory.CreateDbContextAsync(
                cancellationToken);

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                cancellationToken);

        var items =
            await db.InventoryItems
                .OrderBy(x => x.Id)
                .ToListAsync(
                    cancellationToken);

        var duplicateGroups =
            items
                .GroupBy(item => new
                {
                    item.IngredientId,
                    item.Unit,
                    item.StorageLocation
                })
                .Where(group =>
                    group.Count() > 1)
                .ToList();

        if (duplicateGroups.Count == 0)
        {
            await transaction.CommitAsync(
                cancellationToken);

            return;
        }

        foreach (var group in duplicateGroups)
        {
            cancellationToken
                .ThrowIfCancellationRequested();

            var rows =
                group
                    .OrderBy(item =>
                        item.Id)
                    .ToList();

            var survivor =
                rows[0];

            var duplicates =
                rows
                    .Skip(1)
                    .ToList();

            survivor.Quantity =
                rows.Sum(item =>
                    item.Quantity);

            var expirationDates =
                rows
                    .Where(item =>
                        item.ExpirationDate.HasValue)
                    .Select(item =>
                        item.ExpirationDate!.Value)
                    .ToList();

            survivor.ExpirationDate =
                expirationDates.Count > 0
                    ? expirationDates.Min()
                    : null;

            var purchaseDates =
                rows
                    .Where(item =>
                        item.PurchaseDate.HasValue)
                    .Select(item =>
                        item.PurchaseDate!.Value)
                    .ToList();

            survivor.PurchaseDate =
                purchaseDates.Count > 0
                    ? purchaseDates.Max()
                    : null;

            var stores =
                rows
                    .Select(item =>
                        item.Store?.Trim())
                    .Where(store =>
                        !string.IsNullOrWhiteSpace(
                            store))
                    .Distinct(
                        StringComparer.OrdinalIgnoreCase)
                    .ToList();

            survivor.Store =
                stores.Count == 1
                    ? stores[0]
                    : null;

            var duplicateIds =
                duplicates
                    .Select(item =>
                        item.Id)
                    .ToList();

            var linkedHistory =
                await db.PurchaseHistory
                    .Where(history =>
                        history.InventoryItemId.HasValue &&
                        duplicateIds.Contains(
                            history.InventoryItemId.Value))
                    .ToListAsync(
                        cancellationToken);

            foreach (var history in linkedHistory)
            {
                history.InventoryItemId =
                    survivor.Id;
            }

            db.InventoryItems.RemoveRange(
                duplicates);
        }

        await db.SaveChangesAsync(
            cancellationToken);

        await transaction.CommitAsync(
            cancellationToken);
    }

    /// <summary>
    /// Saves just this row. The Ingredient navigation is detached while
    /// saving so EF never tries to insert or update the ingredient with it.
    /// </summary>
    private async Task SaveRowOnlyAsync(
        InventoryItemEntity item,
        EntityState state,
        CancellationToken cancellationToken)
    {
        var ingredient =
            item.Ingredient;

        item.Ingredient =
            null;

        try
        {
            await using var db =
                await contextFactory.CreateDbContextAsync(
                    cancellationToken);

            db.Entry(item).State =
                state;

            await db.SaveChangesAsync(
                cancellationToken);
        }
        finally
        {
            item.Ingredient =
                ingredient;
        }
    }
}