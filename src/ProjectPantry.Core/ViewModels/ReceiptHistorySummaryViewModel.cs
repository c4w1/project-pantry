using System.Globalization;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.ViewModels;

/// <summary>One receipt grouped from its persisted purchase-history lines.</summary>
public sealed class ReceiptHistorySummaryViewModel
{
    public ReceiptHistorySummaryViewModel(
        Guid receiptId,
        Guid importId,
        IEnumerable<PurchaseHistoryRecord> records,
        bool hasMultipleImports = false)
    {
        ReceiptId = receiptId;
        ImportId = importId;
        var entries = records.ToArray();
        Items = entries.Select(record => new ReceiptHistoryItemViewModel(record))
            .OrderBy(item => item.OcrLineSequenceNumber.HasValue ? 0 : 1)
            .ThenBy(item => item.OcrLineSequenceNumber)
            .ThenBy(item => item.ReceiptDescription, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var dates = entries.Select(record => record.PurchaseDate).OfType<DateOnly>().Distinct().ToArray();
        PurchaseDate = dates.Length == 1 ? dates[0] : null;
        PurchaseDateDisplay = dates.Length switch
        {
            0 => "Date unavailable",
            1 when entries.Any(record => !record.PurchaseDate.HasValue)
                => $"{dates[0].ToString("D", CultureInfo.CurrentCulture)} (some item dates unavailable)",
            1 => dates[0].ToString("D", CultureInfo.CurrentCulture),
            _ => "Multiple dates"
        };

        var retailers = entries.Select(record => record.RetailerName?.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        RetailerDisplay = retailers.Length switch
        {
            0 => "Unknown retailer",
            1 => retailers[0]!,
            _ => "Multiple retailers"
        };
        ItemCount = Items.Count;
        ItemCountDisplay = $"{ItemCount} {(ItemCount == 1 ? "item" : "items")}";
        ReceiptLabel = hasMultipleImports
            ? $"Receipt {receiptId.ToString("N")[..8].ToUpperInvariant()} (Import {importId.ToString("N")[..6].ToUpperInvariant()})"
            : $"Receipt {receiptId.ToString("N")[..8].ToUpperInvariant()}";
    }

    public Guid ReceiptId { get; }
    public Guid ImportId { get; }
    public DateOnly? PurchaseDate { get; }
    public string PurchaseDateDisplay { get; }
    public string RetailerDisplay { get; }
    public int ItemCount { get; }
    public string ItemCountDisplay { get; }
    public string ReceiptLabel { get; }
    public IReadOnlyList<ReceiptHistoryItemViewModel> Items { get; }
}