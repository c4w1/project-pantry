using ProjectPantry.Core.Data.Entities;

namespace ProjectPantry.Core.Data.Repositories;

/// <summary>Reads and writes the Ingredients table.</summary>
public interface IIngredientRepository
{
    /// <summary>All ingredients, ordered by name.</summary>
    Task<IReadOnlyList<IngredientEntity>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<IngredientEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Case-insensitive exact match on name (surrounding whitespace ignored).</summary>
    Task<IngredientEntity?> GetByNameAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Inserts the ingredient and returns it with its new <c>Id</c>. Throws on a duplicate name.</summary>
    Task<IngredientEntity> AddAsync(IngredientEntity ingredient, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a new ingredient and its first inventory row in one transaction, so a failure can't
    /// leave an ingredient behind with no stock. Throws on a duplicate name or an invalid row.
    /// </summary>
    Task<IngredientEntity> AddWithFirstInventoryItemAsync(IngredientEntity ingredient, InventoryItemEntity firstItem, CancellationToken cancellationToken = default);

    /// <summary>Saves changes to an existing ingredient (matched by <c>Id</c>). Does not touch its inventory rows.</summary>
    Task UpdateAsync(IngredientEntity ingredient, CancellationToken cancellationToken = default);

    /// <summary>Deletes the ingredient and all of its inventory rows. Returns false if it didn't exist.</summary>
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);
}
