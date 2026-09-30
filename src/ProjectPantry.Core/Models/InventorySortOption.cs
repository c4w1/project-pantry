namespace ProjectPantry.Core.Models;

/// <summary>How the pantry list is ordered (SRCH-04).</summary>
public enum InventorySortOrder
{
    /// <summary>Ingredient name A–Z, the repository's natural order.</summary>
    Name,

    /// <summary>Smallest quantity first, so items running low surface at the top.</summary>
    QuantityAscending,

    /// <summary>Largest quantity first.</summary>
    QuantityDescending,
}

/// <summary>
/// A sort choice as shown in the pantry's sort picker. Quantities are compared as
/// entered, without unit conversion, so 2 Liter sorts before 500 Milliliter.
/// </summary>
public sealed record InventorySortOption(InventorySortOrder Order, string DisplayName)
{
    public static IReadOnlyList<InventorySortOption> All { get; } =
    [
        new(InventorySortOrder.Name, "Name (A–Z)"),
        new(InventorySortOrder.QuantityAscending, "Quantity (low to high)"),
        new(InventorySortOrder.QuantityDescending, "Quantity (high to low)"),
    ];

    public override string ToString() => DisplayName;
}
