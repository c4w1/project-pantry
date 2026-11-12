using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>INT-02 producer. Parses OCR text into product lines and suggested pantry ingredients.</summary>
public interface IReceiptIngredientParser
{
    /// <param name="ocrResult">The INT-01 result to parse.</param>
    /// <param name="store">
    /// The INT-03 retailer name, or null when unknown. It only chooses which learned aliases win; a receipt
    /// with no store still uses aliases learned at any store.
    /// </param>
    /// <param name="cancellationToken">Stops the parse.</param>
    Task<IReadOnlyList<ReceiptIngredientEntry>> ParseAsync(
        ReceiptOcrResult ocrResult,
        string? store = null,
        CancellationToken cancellationToken = default);
}