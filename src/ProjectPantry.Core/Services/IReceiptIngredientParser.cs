using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>INT-02 producer. Parses OCR text into product lines and suggested pantry ingredients.</summary>
public interface IReceiptIngredientParser
{
    Task<IReadOnlyList<ReceiptIngredientEntry>> ParseAsync(ReceiptOcrResult ocrResult, CancellationToken cancellationToken = default);
}