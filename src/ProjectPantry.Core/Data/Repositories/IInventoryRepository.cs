using ProjectPantry.Core.Data.Entities;

namespace ProjectPantry.Core.Data.Repositories;

/// <summary>Reads and writes the Inventory table. Reads include the related <c>Ingredient</c>.</summary>
public interface IInventoryRepository
{
    /// <summary>All inventory rows with their ingredient, ordered by ingredient name.</summary>
    Task<IReadOnlyList<InventoryItemEntity>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<InventoryItemEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>All rows for one ingredient, soonest expiration first.</summary>
    Task<IReadOnlyList<InventoryItemEntity>> GetByIngredientIdAsync(int ingredientId, CancellationToken cancellationToken = default);

    /// <summary>Rows expiring on or before <paramref name="onOrBefore"/>, soonest first. Rows with no date are excluded.</summary>
    Task<IReadOnlyList<InventoryItemEntity>> GetExpiringAsync(DateOnly onOrBefore, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts the row and returns it with its new <c>Id</c>. Set <c>IngredientId</c> to an existing ingredient;
    /// the <c>Ingredient</c> navigation property is ignored.
    /// </summary>
    Task<InventoryItemEntity> AddAsync(InventoryItemEntity item, CancellationToken cancellationToken = default);

    /// <summary>Saves changes to an existing row (matched by <c>Id</c>). The <c>Ingredient</c> navigation property is ignored.</summary>
    Task UpdateAsync(InventoryItemEntity item, CancellationToken cancellationToken = default);

    /// <summary>Returns false if the row didn't exist.</summary>
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);
}
