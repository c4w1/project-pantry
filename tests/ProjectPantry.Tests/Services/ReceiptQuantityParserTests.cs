using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class ReceiptQuantityParserTests
{
    [Theory]
    [InlineData("ORG PINEAPPLE CHNK 20OZ", 20, MeasurementUnit.Ounce)]
    [InlineData("GV WHL MLK 1GAL", 1, MeasurementUnit.Gallon)]
    [InlineData("KRO 2% REDUCED FAT MILK 1/2 GAL", 0.5, MeasurementUnit.Gallon)]
    [InlineData("GV LG EGGS 18CT", 18, MeasurementUnit.Count)]
    [InlineData("KS WATER 40PK", 40, MeasurementUnit.Count)]
    [InlineData("KS PAPER TOWEL 12RL", 12, MeasurementUnit.Count)]
    [InlineData("KS EVOO 2L", 2, MeasurementUnit.Liter)]
    [InlineData("KS SHRD MOZZ 2.5LB", 2.5, MeasurementUnit.Pound)]
    [InlineData("CREST TOOTHPASTE 4.1OZ", 4.1, MeasurementUnit.Ounce)]
    [InlineData("APPLE JUICE 64 FL OZ", 64, MeasurementUnit.FluidOunce)]
    [InlineData("ALMOND MILK 1.89 L", 1.89, MeasurementUnit.Liter)]
    [InlineData("CREAM 500ML", 500, MeasurementUnit.Milliliter)]
    [InlineData("RICE 1KG", 1, MeasurementUnit.Kilogram)]
    [InlineData("YEAST 21G", 21, MeasurementUnit.Gram)]
    [InlineData("HALF AND HALF 1 QT", 1, MeasurementUnit.Quart)]
    [InlineData("SOUR CREAM 1PT", 1, MeasurementUnit.Pint)]
    [InlineData("EGGS 1 DZ", 12, MeasurementUnit.Count)]
    [InlineData("AVOCADO 1 EA", 1, MeasurementUnit.Each)]
    public void Parse_reads_package_sizes(string description, double quantity, MeasurementUnit unit)
    {
        Assert.Equal(new ParsedQuantity((decimal)quantity, unit), ReceiptQuantityParser.Parse(Item(description)));
    }

    [Theory]
    [InlineData("2.13 lb @ 0.59 /lb", 2.13, MeasurementUnit.Pound)]
    [InlineData("1.96 LBS @ 3.99 /LB", 1.96, MeasurementUnit.Pound)]
    [InlineData("0.84 kg @ 4.39 /kg", 0.84, MeasurementUnit.Kilogram)]
    public void Parse_prefers_a_weighed_amount(string detail, double quantity, MeasurementUnit unit)
    {
        Assert.Equal(new ParsedQuantity((decimal)quantity, unit), ReceiptQuantityParser.Parse(Item("BANANAS 3LB", detail)));
    }

    [Theory]
    [InlineData("4 @ 0.99", 4)]
    [InlineData("3 X 0.89", 3)]
    [InlineData("2 AT 1.50", 2)]
    [InlineData("QTY 6", 6)]
    public void Parse_reads_a_multi_buy_count_as_Count(string detail, int count)
    {
        Assert.Equal(new ParsedQuantity(count, MeasurementUnit.Count), ReceiptQuantityParser.Parse(Item("AVOCADO HASS", detail)));
    }

    [Fact]
    public void Parse_reads_a_leading_count_in_the_description()
    {
        Assert.Equal(new ParsedQuantity(2, MeasurementUnit.Count), ReceiptQuantityParser.Parse(Item("2 X LIMES")));
    }

    [Theory]
    [InlineData("BNLS SKNLS CHKN THGH 6.5LB", "2 @ 19.99", 13, MeasurementUnit.Pound)]
    [InlineData("KS WATER 40PK", "2 @ 3.99", 80, MeasurementUnit.Count)]
    [InlineData("ORG PINEAPPLE CHNK 20OZ", "QTY 3", 60, MeasurementUnit.Ounce)]
    public void Parse_multiplies_a_package_size_by_the_count(string description, string detail, double quantity, MeasurementUnit unit)
    {
        Assert.Equal(new ParsedQuantity((decimal)quantity, unit), ReceiptQuantityParser.Parse(Item(description, detail)));
    }

    [Theory]
    [InlineData("BNLS CHKN BRST 2 @ 3.49", 2, MeasurementUnit.Count)]   // the total was taken as the price
    [InlineData("BNLS CHKN BRST 2 @", 2, MeasurementUnit.Count)]        // the only amount was taken as the price
    [InlineData("LIMES 3 X 0.89", 3, MeasurementUnit.Count)]
    [InlineData("COKE ZERO QTY 3", 3, MeasurementUnit.Count)]
    [InlineData("DEL MONTE CORN 15OZ 2 @ 1.48", 30, MeasurementUnit.Ounce)]
    public void Parse_reads_a_count_printed_on_the_item_line(string description, double quantity, MeasurementUnit unit)
    {
        Assert.Equal(new ParsedQuantity((decimal)quantity, unit), ReceiptQuantityParser.Parse(Item(description)));
    }

    [Theory]
    [InlineData("KRFT SHRD CHDR")]
    [InlineData("MILK 2% GAL")]          // a unit with no amount is not a quantity
    [InlineData("GRND BEEF 80/20")]      // a lean ratio is not a quantity
    [InlineData("B12 VITAMINS")]
    [InlineData("0OZ SAMPLE")]
    public void Parse_returns_null_when_no_quantity_is_printed(string description)
    {
        Assert.Null(ReceiptQuantityParser.Parse(Item(description)));
    }

    [Fact]
    public void Parse_ignores_a_detail_line_without_a_quantity()
    {
        Assert.Null(ReceiptQuantityParser.Parse(Item("CILANTRO", "WT 1.26 F")));
    }

    private static ReceiptLineItem Item(string description, string? detail = null)
        => new(1, description, description, Detail: detail);
}
