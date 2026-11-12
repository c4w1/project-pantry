using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Tests.Data;

internal static class PurchaseHistorySeed
{
    /// <summary>
    /// Inserts purchase history rows as a finished import would have left them. In the app only
    /// ReceiptInventoryImporter writes this table, inside the import transaction.
    /// </summary>
    public static async Task SavePurchaseHistoryAsync(this TestDatabase test, params PurchaseHistoryRecord[] records)
    {
        await using var db = test.Factory.CreateDbContext();
        db.PurchaseHistory.AddRange(records.Select(record => new PurchaseHistoryEntity
        {
            ImportId = record.ImportId,
            ReceiptId = record.ReceiptId,
            EntryId = record.EntryId,
            ReceiptDescription = record.ReceiptDescription,
            IngredientName = record.IngredientName,
            ClassificationStatus = record.ClassificationStatus,
            ProductIdentifier = record.ProductIdentifier,
            Quantity = record.Quantity,
            Unit = record.Unit,
            PurchaseDate = record.PurchaseDate,
            RetailerName = record.RetailerName,
            IngredientId = record.IngredientId,
            InventoryItemId = record.InventoryItemId,
            OcrLineSequenceNumber = record.OcrLineSequenceNumber
        }));
        await db.SaveChangesAsync();
    }
}
