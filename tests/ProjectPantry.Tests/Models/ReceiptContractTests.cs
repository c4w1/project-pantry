using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Tests.Models;

public sealed class ReceiptContractTests
{
    [Fact]
    public void Import_accepts_unknown_retailer_and_missing_quantity_without_inventing_stock()
    {
        var entryId = Guid.NewGuid();
        var request = new ReceiptInventoryImportRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            [new ReceiptIngredientEntry(
                entryId,
                "Organic Pineapple Chunks",
                ReceiptIngredientStatus.UserCorrected,
                IngredientName: "Pineapple",
                SuggestedIngredientName: "Pineapple Chunks",
                IncludeInInventory: true)],
            Retailer: new RetailerIdentificationResult(RetailerIdentificationStatus.Unrecognized, OriginalText: "Market 12"));

        Assert.Empty(ReceiptContractValidation.ValidateImportRequest(request));
        Assert.Null(request.Entries[0].Quantity);
        Assert.False(request.Entries[0].Unit.HasValue);
        Assert.Equal(RetailerIdentificationStatus.Unrecognized, request.Retailer!.Status);
    }

    [Theory]
    [InlineData(ReceiptIngredientStatus.Unresolved)]
    [InlineData(ReceiptIngredientStatus.Uncertain)]
    [InlineData(ReceiptIngredientStatus.NonFood)]
    public void Unresolved_or_non_food_entries_cannot_be_added_to_inventory(ReceiptIngredientStatus status)
    {
        var entry = new ReceiptIngredientEntry(
            Guid.NewGuid(), "Receipt line", status, IncludeInInventory: true);

        Assert.Contains(ReceiptContractValidation.ValidateIngredient(entry), error => error.Contains("Only classified"));
    }

    [Fact]
    public void Ocr_result_can_be_mocked_without_engine_and_confidence_is_bounded()
    {
        var result = new ReceiptOcrResult(
            Guid.NewGuid(),
            ReceiptOcrStatus.PartiallySucceeded,
            "WALMART\nOrganic Pineapple Chunks 20 oz",
            [new ReceiptOcrLine(1, "WALMART", 0.98m), new ReceiptOcrLine(2, "Organic Pineapple Chunks 20 oz")],
            0.91m);

        Assert.Empty(ReceiptContractValidation.ValidateOcr(result));
        Assert.Equal(2, result.Lines!.Count);
    }

    [Fact]
    public void Import_rejects_duplicate_line_ids_and_partial_quantity_units()
    {
        var lineId = Guid.NewGuid();
        var entry = new ReceiptIngredientEntry(
            lineId, "Milk", ReceiptIngredientStatus.Classified, "Milk", Quantity: 2m, IncludeInInventory: true);
        var request = new ReceiptInventoryImportRequest(Guid.NewGuid(), Guid.NewGuid(), [entry, entry]);

        var errors = ReceiptContractValidation.ValidateImportRequest(request);

        Assert.Contains(errors, error => error.Contains("EntryId values must be unique"));
        Assert.Contains(errors, error => error.Contains("Quantity and Unit"));
    }

    [Theory]
    [InlineData("2026-10-17", "2026-10-18", true)]
    [InlineData("2026-10-18", "2026-10-18", false)]
    [InlineData("2026-10-19", "2026-10-18", false)]
    [InlineData("2020-01-01", null, false)] // No purchase date to compare with, so an old date can stand.
    public void Import_rejects_an_expiration_date_before_the_purchase_date(string expiration, string? purchase, bool rejected)
    {
        var entry = new ReceiptIngredientEntry(
            Guid.NewGuid(), "Milk", ReceiptIngredientStatus.Classified, "Milk",
            ExpirationDate: DateOnly.Parse(expiration));
        var request = new ReceiptInventoryImportRequest(
            Guid.NewGuid(), Guid.NewGuid(), [entry],
            PurchaseDate: purchase is null ? null : DateOnly.Parse(purchase));

        var errors = ReceiptContractValidation.ValidateImportRequest(request);

        Assert.Equal(rejected, errors.Any(error => error.Contains("ExpirationDate")));
    }
}