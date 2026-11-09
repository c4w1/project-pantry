using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="IIngredientRepository"/>
public sealed class IngredientRepository(IDbContextFactory<PantryDbContext> contextFactory) : IIngredientRepository
{
    public async Task<IReadOnlyList<IngredientEntity>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Ingredients.AsNoTracking().OrderBy(i => i.Name).ToListAsync(cancellationToken);
    }

    public async Task<IngredientEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Ingredients.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
    }

    public async Task<IngredientEntity?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        var trimmed = name.Trim();
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        // Name column uses NOCASE collation, so this comparison is case-insensitive.
        return await db.Ingredients.AsNoTracking().FirstOrDefaultAsync(i => i.Name == trimmed, cancellationToken);
    }

    public async Task<IngredientEntity> AddAsync(IngredientEntity ingredient, CancellationToken cancellationToken = default)
    {
        await SaveRowOnlyAsync(ingredient, EntityState.Added, cancellationToken);
        return ingredient;
    }

    public async Task<IngredientEntity> AddWithFirstInventoryItemAsync(
        IngredientEntity ingredient,
        InventoryItemEntity firstItem,
        CancellationToken cancellationToken = default)
    {
        ingredient.Name = ingredient.Name.Trim();
        firstItem.Ingredient = ingredient;

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.InventoryItems.Add(firstItem);

        // One SaveChanges is one transaction: EF inserts both rows or neither.
        await db.SaveChangesAsync(cancellationToken);
        return ingredient;
    }

    public async Task UpdateAsync(IngredientEntity ingredient, CancellationToken cancellationToken = default)
    {
        await SaveRowOnlyAsync(ingredient, EntityState.Modified, cancellationToken);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        // Inventory rows are removed by the ON DELETE CASCADE foreign key.
        var deleted = await db.Ingredients.Where(i => i.Id == id).ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    /// <summary>
    /// Saves just this row. InventoryItems is detached while saving so EF never
    /// inserts or updates inventory rows as a side effect.
    /// </summary>
    private async Task SaveRowOnlyAsync(IngredientEntity ingredient, EntityState state, CancellationToken cancellationToken)
    {
        ingredient.Name = ingredient.Name.Trim();
        var items = ingredient.InventoryItems;
        ingredient.InventoryItems = [];
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            db.Entry(ingredient).State = state;
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            ingredient.InventoryItems = items;
        }
    }
}
