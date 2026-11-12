using System.Globalization;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Adds up the prices the AI reader read and compares them with the subtotal printed on the receipt. A
/// difference means a misread price, or a line it missed or made up, so the receipt is flagged for review.
/// </summary>
public static class ReceiptPriceCheck
{
    /// <summary>A cent either way, because a store can round weighed items differently from the sum.</summary>
    public const decimal Tolerance = 0.01m;

    /// <summary>The message to show when the prices don't add up. Null when they do or no subtotal is printed.</summary>
    public static string? DescribeMismatch(AiReceiptReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        if (reading.Subtotal is not { } subtotal)
            return null;

        var total = reading.Lines.Sum(line => line.Price ?? 0m);
        if (Math.Abs(total - subtotal) <= Tolerance)
            return null;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"The prices read from this receipt add up to {total:0.00}, but its printed subtotal is {subtotal:0.00}. Check the lines below against your receipt before continuing.");
    }
}
