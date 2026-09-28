namespace ProjectPantry.Core.Models;

/// <summary>Where an inventory item is kept. Stored in SQLite by name.</summary>
public enum StorageLocation
{
    Pantry,
    Fridge,
    Freezer,
    Other,
}
