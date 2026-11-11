using System.Text.RegularExpressions;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-02. Removes receipt lines that are not purchased products: store header and address,
/// totals, tax, payment and card details, loyalty programs, coupons/discounts and the footer.
/// Non-food products (dish soap) are products and are kept; classification marks them NonFood.
/// </summary>
public static class NonProductLineFilter
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // Only non-letters may follow, so a product such as "TOTAL CEREAL" is not mistaken for a total.
    private static readonly Regex Total = new(
        @"^\W*(?:(?:SUB\s*-?\s*)?TOTAL(?:\s+(?:DUE|SALE|SAVINGS|TAX|DISCOUNTS?|AMOUNT))?|BALANCE(?:\s+DUE)?|AMOUNT\s+DUE|AMT\s+DUE)\b[^A-Z]*$",
        Options);

    // The first line that ends the item list; everything after it is payment detail and footer.
    private static readonly Regex GrandTotal = new(
        @"^\W*(?:TOTAL|BALANCE(?:\s+DUE)?|AMOUNT\s+DUE)\b[^A-Z]*$", Options);

    private static readonly Regex Tax = new(@"\b(?:TAX(?:ES)?|HST|GST|VAT)\b", Options);

    // PST is provincial sales tax, but receipts also abbreviate pasta to it ("BARILLA PST 16OZ").
    // It only counts as tax when nothing else is named on the line ("PST 7% 1.40").
    private static readonly Regex ProvincialSalesTax = new(@"^\W*PST\b[^A-Z]*$", Options);

    private static readonly Regex Payment = new(
        @"\b(?:VISA|MASTER\s*CARD|AMEX|AMERICAN\s+EXPRESS|DISCOVER|DEBIT|CREDIT|CASH|CHANGE|TEND(?:ER(?:ED)?)?|EBT|SNAP|APPROV(?:AL|ED)|AUTH(?:ORIZATION)?|PAYMENT|PURCHASE|MERCHANT|TVR|TSI|ARQC|CONTACTLESS|PIN\s+VERIFIED|RESP)\b|\bAID\s*:?\s*A\d|^\W*AMOUNT\b|\bTRAN(?:S|SACTION)?\s*(?:ID|#)",
        Options);

    private static readonly Regex CardNumber = new(@"[X*#]{4,}\s*\d{4}\b|\*{2,}(?:\s*\*+)*\s*\d{2,4}\b|^\W*\*\d{4}\b", Options);

    private static readonly Regex Loyalty = new(
        @"\b(?:REWARDS?|LOYALTY|MEMBER(?:SHIP)?(?!'?S\s+MARK)|CLUB\s*CARD|PLUS\s+CARD|FUEL\s+POINTS|POINTS|CIRCLE|PERKS|EARN(?:ED|INGS?)?)\b",
        Options);

    private static readonly Regex Discount = new(
        @"\b(?:COUPON|SAVINGS?|YOU\s+SAVED|DISCOUNT|PROMO(?:TION)?|MARKDOWN|BOGO|REG(?:ULAR)?\s+PRICE|PRICE\s+REDUCED)\b|\d+\s*%\s*OFF\b",
        Options);

    private static readonly Regex StoreInfo = new(
        @"\b(?:STORE|ST|OP|TE|TR|REG(?:ISTER)?|SEQ|APP|REF|TRN)\s*#|\bSTORE\s+\d|\b(?:CASHIER|MANAGER|MGR|TERMINAL|INVOICE)\b|\bRECEIPT\s+(?:ID|#|NUMBER)",
        Options);

    private static readonly Regex Phone = new(
        @"(?<!\d)(?:\(\s*\d{3}\s*\)|\d{3})\s*[-.\s]\s*\d{3}\s*[-.\s]\s*\d{4}(?!\d)", Options);

    private static readonly Regex Address = new(
        @"^\s*\d+\s+(?:[A-Z0-9]+\s+){0,4}(?:ST|STREET|AVE|AVENUE|RD|ROAD|BLVD|DR|DRIVE|LN|LANE|WAY|HWY|PKWY|PL|PLAZA)\b", Options);

    private static readonly Regex CityStateZip = new(@"\b[A-Z]{2}\s+\d{5}(?:-\d{4})?\s*$", Options);

    private static readonly Regex DateOrTime = new(
        @"\b\d{1,2}[/-]\d{1,2}[/-]\d{2,4}\b|\b\d{1,2}:\d{2}(?::\d{2})?\s*(?:AM|PM)?\b", Options);

    private static readonly Regex Footer = new(
        @"\bTHANK\s*YOU\b|\bCOME\s+AGAIN\b|\bITEMS?\s+SOLD\b|#\s*ITEMS\b|\bITEM\s+COUNT\b|\bRETURN\s+POLICY\b|\bSURVEY\b|WWW\.|\.COM\b|\bFEEDBACK\b",
        Options);

    private static readonly HashSet<string> Departments = new(StringComparer.OrdinalIgnoreCase)
    {
        "GROCERY", "PRODUCE", "DAIRY", "MEAT", "MEAT & SEAFOOD", "MEAT AND SEAFOOD", "SEAFOOD", "DELI", "BAKERY",
        "FROZEN", "FROZEN FOODS", "BEVERAGES", "SNACKS", "PANTRY", "HOME", "HOUSEHOLD", "HEALTH AND BEAUTY",
        "HEALTH & BEAUTY", "PERSONAL CARE", "PHARMACY", "ELECTRONICS", "CLOTHING", "APPAREL", "GENERAL MERCHANDISE",
        "MISC", "MISCELLANEOUS"
    };

    public static ReceiptLineFilterResult Filter(IReadOnlyList<ReceiptLineItem> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var reasons = lines.Select(GetReason).ToArray();

        // Lines before the first priced product are the store header (name, slogan, address).
        // Only applied when prices exist, so hand-typed text without prices is never discarded wholesale.
        // A store header never has a weight or multi-buy line under it, so such a line also marks a product.
        var firstProduct = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (reasons[i] is null && (lines[i].Price is > 0 || lines[i].Detail is not null))
            {
                firstProduct = i;
                break;
            }
        }
        for (var i = 0; i < firstProduct; i++)
            reasons[i] ??= NonProductLineReason.StoreHeader;

        // Everything after the grand total is payment and footer.
        var grandTotal = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (GrandTotal.IsMatch(lines[i].RawText))
            {
                grandTotal = i;
                break;
            }
        }
        if (grandTotal >= 0)
            for (var i = grandTotal + 1; i < lines.Count; i++)
                reasons[i] ??= NonProductLineReason.Footer;

        var products = new List<ReceiptLineItem>();
        var removed = new List<RemovedReceiptLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (reasons[i] is { } reason) removed.Add(new RemovedReceiptLine(lines[i], reason));
            else products.Add(lines[i]);
        }

        return new ReceiptLineFilterResult(products, removed);
    }

    /// <summary>Line-level rules only; <see cref="Filter"/> also applies the header and footer position rules.</summary>
    public static NonProductLineReason? GetReason(ReceiptLineItem line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var text = line.RawText;

        if (Total.IsMatch(text)) return NonProductLineReason.Total;
        if (Tax.IsMatch(text) || ProvincialSalesTax.IsMatch(text)) return NonProductLineReason.Tax;
        if (CardNumber.IsMatch(text)) return NonProductLineReason.CardNumber;
        if (line.Price is < 0 || Discount.IsMatch(text)) return NonProductLineReason.Discount;
        if (Loyalty.IsMatch(text)) return NonProductLineReason.Loyalty;
        if (Payment.IsMatch(text)) return NonProductLineReason.Payment;
        if (Footer.IsMatch(text)) return NonProductLineReason.Footer;

        // Store and address lines never end in a price. A line that does is something that was
        // bought, even if it starts like an address ("12 PK DR PEPPER 5.99") or names store staff
        // ("MANAGER SPECIAL BEEF 5.99").
        if (line.Price is null
            && (StoreInfo.IsMatch(text) || Phone.IsMatch(text) || Address.IsMatch(text)
                || CityStateZip.IsMatch(text) || DateOrTime.IsMatch(text)))
            return NonProductLineReason.StoreInfo;

        if (line.Price is null && Departments.Contains(line.Description.Trim()))
            return NonProductLineReason.DepartmentHeader;

        return null;
    }
}
