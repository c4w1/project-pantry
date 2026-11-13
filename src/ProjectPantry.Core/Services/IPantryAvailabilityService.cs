using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Read-only check of recipe lines against what the pantry currently holds (COOK-06 preview).
/// It never writes to the database and never deducts anything.
/// </summary>
public interface IPantryAvailabilityService
{
    /// <summary>
    /// Checks <paramref name="needs"/> (already scaled to the chosen servings) in recipe order.
    /// <paramref name="options"/> carries the user's yes/no answers about similar-looking names.
    /// </summary>
    Task<PantryCheckResult> CheckAsync(
        IReadOnlyList<RecipeNeed> needs,
        PantryCheckOptions? options = null,
        CancellationToken cancellationToken = default);
}
