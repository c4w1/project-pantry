using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Data.Repositories;

/// <summary>
/// Learned receipt-line aliases (IngredientAliases table). A blank store is treated as no store.
/// </summary>
public interface IAliasRepository
{
    /// <summary>
    /// Finds aliases for many normalized keys in one query. Per key, a row for <paramref name="store"/>
    /// wins; otherwise the most recently confirmed row for that key (from any store, or none) is used.
    /// Keys with no alias are absent from the result.
    /// </summary>
    Task<IReadOnlyDictionary<string, IngredientAliasEntity>> LookupAsync(
        IReadOnlyCollection<string> normalizedKeys,
        string? store,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates one alias per item for <paramref name="store"/>, in one save. A new row gets
    /// CreatedAt = ConfirmedAt = now; an existing row gets the new name and ConfirmedAt and keeps CreatedAt.
    /// When a key appears more than once, the last item wins.
    /// </summary>
    Task UpsertAsync(
        IReadOnlyList<ConfirmedReceiptItem> items,
        string? store,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Same as <see cref="UpsertAsync"/>, but tracks the rows in the supplied context without saving or
    /// committing, so a transaction-owning importer can commit aliases together with the import.
    /// </summary>
    Task StageUpsertAsync(
        PantryDbContext context,
        IReadOnlyList<ConfirmedReceiptItem> items,
        string? store,
        CancellationToken cancellationToken = default);
}
