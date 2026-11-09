namespace ProjectPantry.Core.Data.Entities;

/// <summary>
/// A receipt line the user confirmed, so the same line resolves without classification next time
/// (table: IngredientAliases). Keyed by <see cref="Services.ReceiptLineFilter.NormalizedKey"/> and
/// optional store; at most one row per (key, store), and one store-less row per key.
/// IngredientName is a name rather than a foreign key, because the user may confirm an ingredient
/// that the importer has not created yet.
/// </summary>
public sealed class IngredientAliasEntity
{
    public int Id { get; set; }

    /// <summary>Normalized receipt line text. Max 200 characters.</summary>
    public string NormalizedKey { get; set; } = string.Empty;

    /// <summary>Pantry ingredient the line means. Case-insensitive, max 100 characters (matches IngredientEntity.Name).</summary>
    public string IngredientName { get; set; } = string.Empty;

    /// <summary>Store the line was confirmed at, or null when unknown. Case-insensitive, max 100 characters.</summary>
    public string? Store { get; set; }

    /// <summary>UTC time the alias was first confirmed.</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>UTC time the alias was last confirmed or corrected.</summary>
    public DateTime ConfirmedAt { get; set; }
}
