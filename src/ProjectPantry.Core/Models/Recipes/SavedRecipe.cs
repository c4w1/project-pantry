namespace ProjectPantry.Core.Models.Recipes;

/// <summary>
/// A user-owned copy of a generated recipe. Saving preserves the recipe exactly as it was
/// generated, even when later pantry changes would produce different availability results.
/// </summary>
public sealed record SavedRecipe(
    Guid Id,
    RecipeDto Recipe,
    DateTime SavedAt);
