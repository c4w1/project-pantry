using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Data.Repositories;

/// <summary>Persists receipt-line history independently from current inventory quantities.</summary>
public interface IPurchaseHistoryRepository
{
    /// <summary>
    /// Tracks history rows in the supplied context without saving or committing. A transaction-owning
    /// importer can use this to commit history and inventory changes together.
    /// </summary>
    Task<bool> StageImportAsync(PantryDbContext context, IReadOnlyList<PurchaseHistoryRecord> records, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves every line in one import atomically. Returns false when the same import and records
    /// were already saved; reusing an import with different history records is rejected.
    /// </summary>
    Task<bool> SaveImportAsync(IReadOnlyList<PurchaseHistoryRecord> records, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PurchaseHistoryRecord>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PurchaseHistoryRecord>> GetByImportIdAsync(Guid importId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PurchaseHistoryRecord>> GetByReceiptIdAsync(Guid receiptId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PurchaseHistoryRecord>> GetByIngredientIdAsync(int ingredientId, CancellationToken cancellationToken = default);

    /// <summary>Purchase records for a known retailer; matching trims outer whitespace and ignores case.</summary>
    Task<IReadOnlyList<PurchaseHistoryRecord>> GetByRetailerNameAsync(string retailerName, CancellationToken cancellationToken = default);

    /// <summary>Distinct known retailer names found in purchase history; unknown retailers are omitted.</summary>
    Task<IReadOnlyList<string>> GetRetailerNamesAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns the retailer on the latest purchase record for an ingredient, or null when unavailable.</summary>
    Task<string?> GetMostRecentRetailerForIngredientAsync(int ingredientId, CancellationToken cancellationToken = default);
}