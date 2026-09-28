using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="IInventoryRepository"/>
public sealed class InventoryRepository(IDbContextFactory<PantryDbContext> contextFactory) : IInventoryRepository
{
    public async Task<IReadOnlyList<InventoryItemEntity>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.InventoryItems.AsNoTracking()
            .Include(x => x.Ingredient)
            .OrderBy(x => x.Ingredient!.Name).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<InventoryItemEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.InventoryItems.AsNoTracking()
            .Include(x => x.Ingredient)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<InventoryItemEntity>> GetByIngredientIdAsync(int ingredientId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.InventoryItems.AsNoTracking()
            .Include(x => x.Ingredient)
            .Where(x => x.IngredientId == ingredientId)
            .OrderBy(x => x.ExpirationDate == null).ThenBy(x => x.ExpirationDate).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<InventoryItemEntity>> GetExpiringAsync(DateOnly onOrBefore, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.InventoryItems.AsNoTracking()
            .Include(x => x.Ingredient)
            .Where(x => x.ExpirationDate != null && x.ExpirationDate <= onOrBefore)
            .OrderBy(x => x.ExpirationDate).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<InventoryItemEntity> AddAsync(InventoryItemEntity item, CancellationToken cancellationToken = default)
    {
        await SaveRowOnlyAsync(item, EntityState.Added, cancellationToken);
        return item;
    }

    public async Task UpdateAsync(InventoryItemEntity item, CancellationToken cancellationToken = default)
    {
        await SaveRowOnlyAsync(item, EntityState.Modified, cancellationToken);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var deleted = await db.InventoryItems.Where(x => x.Id == id).ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    /// <summary>
    /// Saves just this row. The Ingredient navigation is detached while saving so EF never
    /// tries to insert or update the ingredient along with it.
    /// </summary>
    private async Task SaveRowOnlyAsync(InventoryItemEntity item, EntityState state, CancellationToken cancellationToken)
    {
        var ingredient = item.Ingredient;
        item.Ingredient = null;
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            db.Entry(item).State = state;
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            item.Ingredient = ingredient;
        }
    }
}
