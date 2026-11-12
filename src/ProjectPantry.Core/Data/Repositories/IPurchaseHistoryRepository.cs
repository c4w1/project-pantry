using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Data.Repositories;

/// <summary>
/// Reads receipt-line history, which is kept independently from current inventory quantities.
/// The rows are written by <c>ReceiptInventoryImporter</c> in the same transaction as the rest of an import.
/// </summary>
public interface IPurchaseHistoryRepository
{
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