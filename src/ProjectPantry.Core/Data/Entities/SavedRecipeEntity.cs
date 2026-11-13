namespace ProjectPantry.Core.Data.Entities;

/// <summary>SQLite representation of one saved recipe.</summary>
public sealed class SavedRecipeEntity
{
    public Guid Id { get; set; }

    /// <summary>Denormalized for quick, readable list sorting without parsing JSON.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The complete <c>RecipeDto</c> JSON document.</summary>
    public string RecipeJson { get; set; } = string.Empty;

    public DateTime SavedAt { get; set; }
}
