using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using static ProjectPantry.Tests.Fixtures.FakeReceiptLineClassifier;

namespace ProjectPantry.Tests.Services;

public sealed class ReceiptClassificationValidatorTests
{
    [Fact]
    public void Validate_AcceptsAWellFormedFoodResult()
    {
        var result = ReceiptClassificationValidator.Validate(Food("GV OLV OIL 17OZ", "  Olive Oil ", 0.93m, 17m, "fl oz"));

        Assert.Equal(new ValidatedClassification(ClassificationOutcome.Accepted, "Olive Oil", 17m, MeasurementUnit.FluidOunce, 0.93m), result);
    }

    [Fact]
    public void Validate_AcceptsAFoodResultWithoutAQuantity()
    {
        var result = ReceiptClassificationValidator.Validate(Food("LIMES", "Lime", 0.95m));

        Assert.Equal(ClassificationOutcome.Accepted, result.Outcome);
        Assert.Null(result.Amount);
        Assert.Null(result.Unit);
    }

    [Fact]
    public void Validate_MarksNonFoodWhateverTheOtherFieldsSay()
    {
        var result = ReceiptClassificationValidator.Validate(
            new ReceiptLineClassification("CLOROX WIPES 75CT", "Wipes", IsFood: false, -1m, "bogus", 0.9m));

        Assert.Equal(ClassificationOutcome.NonFood, result.Outcome);
    }

    public static TheoryData<ReceiptLineClassification, ClassificationRejection> Malformed => new()
    {
        { Food("X", "Milk", 1.2m), ClassificationRejection.ConfidenceOutOfRange },
        { Food("X", "Milk", -0.1m), ClassificationRejection.ConfidenceOutOfRange },
        { NonFood("X", 7m), ClassificationRejection.ConfidenceOutOfRange },
        { Food("X", "  ", 0.9m), ClassificationRejection.MissingName },
        { new ReceiptLineClassification("X", null, true, null, null, 0.9m), ClassificationRejection.MissingName },
        { Food("X", new string('a', 101), 0.9m), ClassificationRejection.NameTooLong },
        { Food("X", "Milk", 0.9m, 0m, "gal"), ClassificationRejection.InvalidAmount },
        { Food("X", "Milk", 0.9m, -1m, "gal"), ClassificationRejection.InvalidAmount },
        { Food("X", "Milk", 0.9m, 1m, null), ClassificationRejection.AmountUnitMismatch },
        { Food("X", "Milk", 0.9m, 1m, " "), ClassificationRejection.AmountUnitMismatch },
        { Food("X", "Milk", 0.9m, null, "gal"), ClassificationRejection.AmountUnitMismatch },
        { Food("X", "Milk", 0.9m, 1m, "jug"), ClassificationRejection.UnknownUnit },
        { Food("X", "Milk", 0.9m, 1m, "3"), ClassificationRejection.UnknownUnit },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Validate_RejectsMalformedResults(ReceiptLineClassification classification, ClassificationRejection reason)
    {
        var result = ReceiptClassificationValidator.Validate(classification);

        Assert.Equal(ClassificationOutcome.Rejected, result.Outcome);
        Assert.Equal(reason, result.Rejection);
        Assert.Null(result.IngredientName);
    }

    [Fact]
    public void Validate_PairsResultsToLinesByTextNotPosition()
    {
        string[] lines = ["LIMES", "RED ONIONS", "CLOROX WIPES 75CT"];

        var results = ReceiptClassificationValidator.Validate(lines,
        [
            NonFood("CLOROX WIPES 75CT"),
            Food("RED ONIONS", "Red Onion", 0.96m),
            Food("LIMES", "Lime", 0.95m),
        ]);

        Assert.Equal("Lime", results["LIMES"].IngredientName);
        Assert.Equal("Red Onion", results["RED ONIONS"].IngredientName);
        Assert.Equal(ClassificationOutcome.NonFood, results["CLOROX WIPES 75CT"].Outcome);
    }

    [Fact]
    public void Validate_PairsAnEchoWithChangedCaseOrSpacing()
    {
        var results = ReceiptClassificationValidator.Validate(["BNLS CHKN BRST"], [Food("  bnls chkn  brst", "Chicken Breast", 0.9m)]);

        Assert.Equal("Chicken Breast", results["BNLS CHKN BRST"].IngredientName);
    }

    [Fact]
    public void Validate_RejectsMissingAndDuplicatedLinesAndIgnoresUnrequestedOnes()
    {
        var results = ReceiptClassificationValidator.Validate(["LIMES", "MILK 2% GAL", "ZZQX PRDCT"],
        [
            Food("LIMES", "Lime", 0.95m),
            Food("MILK 2% GAL", "Milk", 0.9m),
            Food("MILK 2% GAL", "Oat Milk", 0.4m),
            Food("SOMETHING ELSE", "Cake", 0.9m),
            null!,
        ]);

        Assert.Equal(3, results.Count);
        Assert.Equal(ClassificationOutcome.Accepted, results["LIMES"].Outcome);
        Assert.Equal(ClassificationRejection.Duplicate, results["MILK 2% GAL"].Rejection);
        Assert.Equal(ClassificationRejection.Missing, results["ZZQX PRDCT"].Rejection);
    }

    [Fact]
    public void Validate_TreatsNoResultsAsAllMissing()
    {
        var results = ReceiptClassificationValidator.Validate(["LIMES", "LIMES"], null);

        Assert.Equal(ClassificationRejection.Missing, Assert.Single(results).Value.Rejection);
    }

    [Theory]
    [InlineData("lb", MeasurementUnit.Pound)]
    [InlineData("LBS", MeasurementUnit.Pound)]
    [InlineData("pounds", MeasurementUnit.Pound)]
    [InlineData("oz", MeasurementUnit.Ounce)]
    [InlineData("fl oz", MeasurementUnit.FluidOunce)]
    [InlineData("fl. oz.", MeasurementUnit.FluidOunce)]
    [InlineData("FluidOunce", MeasurementUnit.FluidOunce)]
    [InlineData("gal", MeasurementUnit.Gallon)]
    [InlineData("ct", MeasurementUnit.Count)]
    [InlineData("pack", MeasurementUnit.Count)]
    [InlineData("each", MeasurementUnit.Each)]
    [InlineData("g", MeasurementUnit.Gram)]
    [InlineData("kg", MeasurementUnit.Kilogram)]
    [InlineData("L", MeasurementUnit.Liter)]
    [InlineData("ml", MeasurementUnit.Milliliter)]
    [InlineData("Tbsp", MeasurementUnit.Tablespoon)]
    public void ParseUnit_MapsUnitsAsAModelWritesThem(string unit, MeasurementUnit expected)
        => Assert.Equal(expected, ReceiptClassificationValidator.ParseUnit(unit));

    [Theory]
    [InlineData("dozen")]
    [InlineData("bunch")]
    [InlineData("4")]
    [InlineData("")]
    public void ParseUnit_ReturnsNullForUnitsItCannotRepresent(string unit)
        => Assert.Null(ReceiptClassificationValidator.ParseUnit(unit));
}
