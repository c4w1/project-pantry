using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class ProductNameNormalizerTests
{
    [Theory]
    [InlineData("KRFT SHRD CHDR", "Shredded Cheddar")]
    [InlineData("GV WHL MLK 1GAL", "Whole Milk")]
    [InlineData("BNLS CHKN BRST", "Boneless Chicken Breast")]
    [InlineData("BNLS SKNLS CHKN THGH 6.5LB", "Boneless Skinless Chicken Thighs")]
    [InlineData("ORG PINEAPPLE CHNK 20OZ", "Organic Pineapple Chunks")]
    [InlineData("GV LG EGGS 18CT", "Large Eggs")]
    [InlineData("KS SHRD MOZZ 2.5LB", "Shredded Mozzarella")]
    [InlineData("CHOBANI GRK YOGURT 32OZ", "Greek Yogurt")]
    [InlineData("PARMESAN CHS GRATED 8OZ", "Parmesan Cheese Grated")]
    [InlineData("KS EVOO 2L", "Extra Virgin Olive Oil")]
    [InlineData("GRND BEEF 80/20", "Ground Beef")]
    public void Normalize_expands_receipt_abbreviations(string printed, string expected)
    {
        Assert.Equal(expected, ProductNameNormalizer.Normalize(printed));
    }

    [Theory]
    [InlineData("GOOD&GATHER BABY SPINACH 5OZ", "Baby Spinach")]
    [InlineData("UP&UP TRASH BAGS 45CT", "Trash Bags")]
    [InlineData("PRIVATE SEL SOURDOUGH BREAD", "Sourdough Bread")]
    [InlineData("TRADER JOE'S ALMOND BUTTER", "Almond Butter")]
    [InlineData("KRO 2% REDUCED FAT MILK 1/2 GAL", "Reduced Fat Milk")]
    public void Normalize_drops_store_brands_sizes_and_percentages(string printed, string expected)
    {
        Assert.Equal(expected, ProductNameNormalizer.Normalize(printed));
    }

    [Theory]
    [InlineData("MILK 2% GAL", "Milk")]
    [InlineData("WATER 40PK", "Water")]
    [InlineData("PAPER TOWEL 12RL", "Paper Towel")]
    [InlineData("TOOTHPASTE 4.1OZ", "Toothpaste")]
    [InlineData("APPLE JUICE 64 FL OZ", "Apple Juice")]
    public void Normalize_removes_sizes_and_standalone_unit_words(string printed, string expected)
    {
        Assert.Equal(expected, ProductNameNormalizer.Normalize(printed));
    }

    [Theory]
    [InlineData("BROCC0LI CROWNS", "Broccoli Crowns")]
    [InlineData("M1LK", "Milk")]
    [InlineData("CHEE5E", "Cheese")]
    public void Normalize_repairs_ocr_digits_inside_words(string printed, string expected)
    {
        Assert.Equal(expected, ProductNameNormalizer.Normalize(printed));
    }

    [Fact]
    public void Normalize_title_cases_lowercase_input()
    {
        Assert.Equal("Organic Bananas", ProductNameNormalizer.Normalize("organic bananas"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("KS")]
    [InlineData("12CT 4.99")]
    public void Normalize_returns_empty_when_nothing_describes_the_product(string? printed)
    {
        Assert.Equal(string.Empty, ProductNameNormalizer.Normalize(printed));
    }
}
