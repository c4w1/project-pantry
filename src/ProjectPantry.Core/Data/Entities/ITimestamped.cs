namespace ProjectPantry.Core.Data.Entities;

/// <summary>
/// Entities with audit timestamps. <see cref="PantryDbContext"/> fills these in
/// automatically on save; don't set them by hand.
/// </summary>
public interface ITimestamped
{
    /// <summary>UTC time the row was inserted.</summary>
    DateTime CreatedAt { get; set; }

    /// <summary>UTC time the row was last changed.</summary>
    DateTime UpdatedAt { get; set; }
}
