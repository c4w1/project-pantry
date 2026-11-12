namespace ProjectPantry.Core.Models.Receipts;

/// <summary>
/// What the AI reader understood one printed item or line to be. PrintedLines is the text it read: usually
/// one line, or an item plus the quantity lines folded into it ("2 @ 1.49"). Name is the lowercase common
/// name, null for a line that isn't an item and for an item it couldn't identify. Quantity is the total
/// bought. Price is what the item cost, negative for a discount, null for every other line.
/// </summary>
public sealed record ReceiptLineReading(
    IReadOnlyList<string> PrintedLines,
    bool IsFood,
    string? Name = null,
    ParsedQuantity? Quantity = null,
    decimal? Price = null)
{
    /// <summary>Named, or priced above zero. Discounts, totals and the store's name aren't purchases.</summary>
    public bool IsPurchasedItem => Name is not null || Price is > 0;
}

/// <summary>A whole receipt as the AI reader read it. Subtotal is the printed amount, null if no subtotal is printed.</summary>
public sealed record AiReceiptReading(IReadOnlyList<ReceiptLineReading> Lines, decimal? Subtotal);

public enum AiReceiptReadFailure
{
    /// <summary>The image is too large or in a format the model doesn't take. Nothing was sent.</summary>
    ImageNotSendable,
    /// <summary>The provider rejected the key.</summary>
    InvalidApiKey,
    /// <summary>The provider is limiting requests.</summary>
    RateLimited,
    /// <summary>No connection, a timeout, or a failure on the provider's side.</summary>
    Unavailable,
    /// <summary>Any other 4xx, such as a retired model.</summary>
    RequestRejected,
    /// <summary>The model declined to read the image.</summary>
    Declined,
    /// <summary>The reply wasn't usable: not the expected JSON, cut off, or with no lines in it.</summary>
    BadReply
}

/// <summary>The reading, or why there isn't one. Reading is null exactly when Failure is set.</summary>
public sealed record AiReceiptReadResult(AiReceiptReading? Reading, AiReceiptReadFailure? Failure = null)
{
    public static AiReceiptReadResult Failed(AiReceiptReadFailure failure) => new(null, failure);
}
