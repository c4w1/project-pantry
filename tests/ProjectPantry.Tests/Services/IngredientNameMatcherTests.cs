using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class IngredientNameMatcherTests
{
    private static readonly string[] Pantry =
    [
        "Chicken Breast", "Tomato", "Greek Yogurt", "Broccoli", "Beef", "Red Onion", "Mozzarella Cheese",
        "Cheddar Cheese", "Peanut Butter", "Olive Oil", "Rice"
    ];

    [Theory]
    [InlineData("chicken breast", "Chicken Breast")]           // case
    [InlineData("  BROCCOLI ", "Broccoli")]                     // whitespace
    [InlineData("Tomatoes", "Tomato")]                          // plural
    [InlineData("chicken breasts", "Chicken Breast")]
    [InlineData("Greek Yogurts", "Greek Yogurt")]
    [InlineData("Red-Onions", "Red Onion")]                     // punctuation
    [InlineData("PeanutButter", "Peanut Butter")]               // spacing
    [InlineData("Mozarella Cheese", "Mozzarella Cheese")]       // one edit in a long word
    [InlineData("Brocolli", "Broccoli")]                        // two edits in an 8+ letter word
    [InlineData("Greek Yoghurt", "Greek Yogurt")]
    public void Match_FindsTheExistingSpelling(string name, string expected)
        => Assert.Equal(expected, IngredientNameMatcher.Match(name, Pantry));

    [Theory]
    [InlineData("Beet")]               // one letter from Beef, but a different ingredient
    [InlineData("Rica")]
    [InlineData("Chicken Thigh")]
    [InlineData("Chicken")]            // fewer words is a different ingredient, not a typo
    [InlineData("Olive")]
    [InlineData("Cheese")]
    [InlineData("Ground Beef")]
    [InlineData("Brcli")]              // too many edits
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("%%")]
    public void Match_DoesNotMergeDifferentIngredients(string name)
        => Assert.Null(IngredientNameMatcher.Match(name, Pantry));

    [Fact]
    public void Match_ReturnsNothingWhenTwoIngredientsAreEquallyClose()
        => Assert.Null(IngredientNameMatcher.Match("Chedxar Cheese", ["Cheddar Cheese", "Chedzar Cheese"]));

    [Fact]
    public void Match_TreatsAPluralSpellingOfTheSameIngredientAsNoTie()
        => Assert.Equal("Mozzarella Cheese",
            IngredientNameMatcher.Match("Mozarella Cheese", ["Mozzarella Cheese", "Mozzarella Cheeses"]));

    [Fact]
    public void Match_PrefersTheExactNameOverACloseOne()
        => Assert.Equal("Mozarella Cheese",
            IngredientNameMatcher.Match("mozarella cheese", ["Mozzarella Cheese", "Mozarella Cheese"]));

    [Theory]
    [InlineData("chicken breast", "Chicken Breast")]
    [InlineData("chicken breasts", "Chicken Breast")]
    [InlineData("  BROCCOLI ", "Broccoli")]
    [InlineData("Red-Onions", "Red Onion")]
    [InlineData("PeanutButter", "Peanut Butter")]
    public void MatchSameName_FindsTheSameIngredientSpelledDifferently(string name, string expected)
        => Assert.Equal(expected, IngredientNameMatcher.MatchSameName(name, Pantry));

    [Theory]
    [InlineData("Mozarella Cheese")]
    [InlineData("Brocolli")]
    [InlineData("Beet")]
    [InlineData("")]
    [InlineData("%%")]
    public void MatchSameName_DoesNotAcceptMisspellings(string name)
        => Assert.Null(IngredientNameMatcher.MatchSameName(name, Pantry));

    [Theory]
    [InlineData("Custard", "Mustard")]
    [InlineData("Butter", "Batter")]
    public void Only_the_same_name_tier_keeps_similar_ingredients_apart(string name, string known)
    {
        Assert.Equal(known, IngredientNameMatcher.Match(name, [known]));   // why Match is only for names a person checks
        Assert.Null(IngredientNameMatcher.MatchSameName(name, [known]));
    }

    [Fact]
    public void Match_ReturnsNothingWithoutKnownNames()
        => Assert.Null(IngredientNameMatcher.Match("Milk", []));
}
