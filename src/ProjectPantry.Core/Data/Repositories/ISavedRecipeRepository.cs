using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Data.Repositories;

/// <summary>Persists user-saved generated recipes in the local SQLite database.</summary>
public interface ISavedRecipeRepository
{
    Task<SavedRecipe> SaveAsync(RecipeDto recipe, CancellationToken cancellationToken = default);

    /// <summary>Returns newest saves first so recently saved recipes are immediately visible.</summary>
    Task<IReadOnlyList<SavedRecipe>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<SavedRecipe?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
}
