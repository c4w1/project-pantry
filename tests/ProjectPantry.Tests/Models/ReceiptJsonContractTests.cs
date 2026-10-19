using System.Text.Json;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Models;

public sealed class ReceiptJsonContractTests
{
    [Fact]
    public void RawTextPayload_serializes_to_the_ticket_shape()
    {
        var json = JsonSerializer.Serialize(new RawTextPayload(["KRFT SHRD CHDR 2.98", "TOTAL 2.98"]));

        Assert.Equal("""{"rawText":["KRFT SHRD CHDR 2.98","TOTAL 2.98"]}""", json);
    }

    [Fact]
    public void ClassificationResult_serializes_to_the_ticket_shape()
    {
        var json = JsonSerializer.Serialize(new ClassificationResult(["Cheese", "Pineapple"]));

        Assert.Equal("""{"ingredients":["Cheese","Pineapple"]}""", json);
    }

    [Fact]
    public void RawTextPayload_round_trips()
    {
        var original = new RawTextPayload(["WALMART", "BANANAS 1.26 N", "2.13 lb @ 0.59 /lb"]);

        var copy = JsonSerializer.Deserialize<RawTextPayload>(JsonSerializer.Serialize(original));

        Assert.NotNull(copy);
        Assert.Equal(original.RawText, copy.RawText);
    }

    [Fact]
    public void ClassificationResult_round_trips()
    {
        var original = new ClassificationResult(["Cheddar Cheese", "Pineapple"]);

        var copy = JsonSerializer.Deserialize<ClassificationResult>(JsonSerializer.Serialize(original));

        Assert.NotNull(copy);
        Assert.Equal(original.Ingredients, copy.Ingredients);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"RawText":["case matters"]}""")]
    public void RawTextPayload_requires_the_camelCase_property(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<RawTextPayload>(json));
    }

    [Fact]
    public void ClassificationResult_requires_the_ingredients_property()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ClassificationResult>("{}"));
    }

    [Fact]
    public void ToOcrResult_produces_a_valid_INT01_result_keeping_line_positions()
    {
        var receiptId = Guid.NewGuid();

        var ocr = new RawTextPayload(["WALMART", "", "MILK 3.48"]).ToOcrResult(receiptId);

        Assert.Empty(ReceiptContractValidation.ValidateOcr(ocr));
        Assert.Equal(receiptId, ocr.ReceiptId);
        Assert.Equal(ReceiptOcrStatus.Succeeded, ocr.Status);
        Assert.Equal("WALMART\nMILK 3.48", ocr.Text);
        Assert.Equal([1, 3], ocr.Lines!.Select(line => line.SequenceNumber));
        Assert.All(ocr.Lines!, line => Assert.Null(line.Confidence));
        Assert.Null(ocr.Confidence);
    }

    [Fact]
    public void ToOcrResult_reports_empty_text_as_a_valid_failed_result()
    {
        var ocr = new RawTextPayload(["", "  "]).ToOcrResult(Guid.NewGuid());

        Assert.Equal(ReceiptOcrStatus.Failed, ocr.Status);
        Assert.Empty(ReceiptContractValidation.ValidateOcr(ocr));
    }

    [Fact]
    public void FromOcrResult_uses_lines_in_sequence_order_and_falls_back_to_text()
    {
        var withLines = new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, "ignored",
            [new ReceiptOcrLine(2, "MILK 3.48"), new ReceiptOcrLine(1, "WALMART")]);
        var textOnly = new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, "WALMART\r\n\r\nMILK 3.48");

        Assert.Equal(["WALMART", "MILK 3.48"], RawTextPayload.FromOcrResult(withLines).RawText);
        Assert.Equal(["WALMART", "MILK 3.48"], RawTextPayload.FromOcrResult(textOnly).RawText);
    }

    [Fact]
    public void FromEntries_lists_distinct_resolved_ingredients_in_receipt_order()
    {
        ReceiptIngredientEntry Entry(ReceiptIngredientStatus status, string? name)
            => new(Guid.NewGuid(), "line", status, IngredientName: name);

        var result = ClassificationResult.FromEntries(
        [
            Entry(ReceiptIngredientStatus.Classified, "Cheddar Cheese"),
            Entry(ReceiptIngredientStatus.Uncertain, "Bell Peppers"),
            Entry(ReceiptIngredientStatus.UserCorrected, "Pineapple"),
            Entry(ReceiptIngredientStatus.NonFood, null),
            Entry(ReceiptIngredientStatus.Unresolved, null),
            Entry(ReceiptIngredientStatus.Classified, "cheddar cheese "),
        ]);

        Assert.Equal(["Cheddar Cheese", "Pineapple"], result.Ingredients);
    }

    [Theory]
    [MemberData(nameof(ReceiptFixtures.All), MemberType = typeof(ReceiptFixtures))]
    public void Every_fixture_loads_round_trips_and_is_valid_OCR(string fixture)
    {
        var payload = ReceiptFixtures.Load(fixture);
        var copy = JsonSerializer.Deserialize<RawTextPayload>(JsonSerializer.Serialize(payload));

        Assert.NotEmpty(payload.RawText);
        Assert.Equal(payload.RawText, copy!.RawText);
        Assert.Empty(ReceiptContractValidation.ValidateOcr(payload.ToOcrResult(Guid.NewGuid())));
    }
}
