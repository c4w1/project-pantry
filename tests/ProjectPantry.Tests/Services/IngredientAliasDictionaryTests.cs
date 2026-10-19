using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class IngredientAliasDictionaryTests
{
    private readonly IngredientAliasDictionary _dictionary = new();

    [Theory]
    [InlineData("Tomatoes", "tomato")]
    [InlineData("Blueberries", "blueberry")]
    [InlineData("Peaches", "peach")]
    [InlineData("Eggs", "egg")]
    [InlineData("Chicken Thighs", "chicken thigh")]
    [InlineData("Hummus", "hummus")]
    [InlineData("Swiss", "swiss")]
    [InlineData("Half-and-Half", "half and half")]
    public void Tokenize_lower_cases_splits_and_folds_plurals(string text, string expected)
    {
        Assert.Equal(expected, string.Join(' ', IngredientAliasDictionary.Tokenize(text)));
    }

    [Fact]
    public void Tokenize_folds_singular_and_plural_to_the_same_token()
    {
        Assert.Equal(IngredientAliasDictionary.Tokenize("cookie"), IngredientAliasDictionary.Tokenize("Cookies"));
        Assert.Equal(IngredientAliasDictionary.Tokenize("pie"), IngredientAliasDictionary.Tokenize("pies"));
    }

    [Theory]
    [InlineData("Cheddar", "Cheddar Cheese")]
    [InlineData("Chicken Breast", "Chicken Breast")]
    [InlineData("Bananas", "Bananas")]
    [InlineData("Banana", "Bananas")]
    [InlineData("Greek Yogurt", "Greek Yogurt")]
    [InlineData("Whipping Cream", "Heavy Cream")]
    [InlineData("Scallions", "Green Onions")]
    public void FindMatches_maps_phrases_to_pantry_ingredients(string product, string ingredient)
    {
        var match = Assert.Single(Longest(product));

        Assert.Equal([ingredient], match.Ingredients);
        Assert.False(match.IsNonFood);
    }

    [Fact]
    public void FindMatches_reports_every_phrase_with_its_position()
    {
        var matches = _dictionary.FindMatches(IngredientAliasDictionary.Tokenize("Shredded Cheddar Cheese"));

        Assert.Contains(matches, match => match is { Start: 1, Length: 2, Phrase: "cheddar cheese" });
        Assert.Contains(matches, match => match is { Start: 1, Length: 1, Phrase: "cheddar" });
        Assert.Contains(matches, match => match is { Start: 2, Length: 1, Phrase: "cheese" });
    }

    [Theory]
    [InlineData("Peanut Butter", "Peanut Butter")]
    [InlineData("Pepper Jack", "Pepper Jack Cheese")]
    [InlineData("Chicken Broth", "Chicken Broth")]
    [InlineData("Sweet Potatoes", "Sweet Potatoes")]
    public void Longer_phrases_are_found_alongside_the_words_inside_them(string product, string ingredient)
    {
        Assert.Equal([ingredient], Assert.Single(Longest(product)).Ingredients);
    }

    [Theory]
    [InlineData("Dish Soap")]
    [InlineData("Paper Towel")]
    [InlineData("Trash Bags")]
    [InlineData("Wipes")]
    [InlineData("Toothpaste")]
    [InlineData("Dog Food")]
    public void FindMatches_flags_non_food_products(string product)
    {
        var match = Assert.Single(Longest(product));

        Assert.True(match.IsNonFood);
        Assert.Empty(match.Ingredients);
    }

    [Fact]
    public void FindMatches_flags_ambiguous_terms_with_every_candidate()
    {
        var match = Assert.Single(Longest("Pepper"));

        Assert.True(match.IsAmbiguous);
        Assert.Equal(["Bell Peppers", "Black Pepper"], match.Ingredients);
    }

    [Theory]
    [InlineData("organic")]
    [InlineData("shredded")]
    [InlineData("crowns")]
    [InlineData("bag")]
    public void IsDescriptor_knows_words_that_do_not_change_the_ingredient(string word)
    {
        Assert.True(_dictionary.IsDescriptor(IngredientAliasDictionary.Tokenize(word)[0]));
    }

    [Fact]
    public void IsDescriptor_is_false_for_ingredient_words()
    {
        Assert.False(_dictionary.IsDescriptor("cheddar"));
    }

    [Fact]
    public void Constructor_accepts_a_custom_alias_table()
    {
        var dictionary = new IngredientAliasDictionary(new Dictionary<string, string> { ["Moz Pearls"] = "Fresh Mozzarella" });

        var match = Assert.Single(dictionary.FindMatches(IngredientAliasDictionary.Tokenize("MOZ PEARLS")));

        Assert.Equal(["Fresh Mozzarella"], match.Ingredients);
        Assert.Empty(dictionary.FindMatches(IngredientAliasDictionary.Tokenize("Cheddar")));
    }

    [Fact]
    public void Aliases_take_precedence_over_ambiguous_and_non_food_terms_for_the_same_phrase()
    {
        var dictionary = new IngredientAliasDictionary(
            aliases: new Dictionary<string, string> { ["pepper"] = "Black Pepper", ["soap"] = "Soap Nuts" });

        Assert.Equal(["Black Pepper"], Assert.Single(dictionary.FindMatches(["pepper"])).Ingredients);
        Assert.False(Assert.Single(dictionary.FindMatches(["soap"])).IsNonFood);
    }

    [Fact]
    public void FoodPhrases_excludes_non_food_and_ambiguous_terms()
    {
        var phrases = _dictionary.FoodPhrases.Select(pair => pair.Key).ToList();

        Assert.Contains("cheddar", phrases);
        Assert.DoesNotContain("pepper", phrases);
        Assert.DoesNotContain("dish soap", phrases);
    }

    [Fact]
    public void IngredientNames_lists_every_food_ingredient_once_alphabetically()
    {
        var names = _dictionary.IngredientNames;

        Assert.Contains("Cheddar Cheese", names);
        Assert.Contains("Black Pepper", names);       // also an ambiguous-term candidate
        Assert.Contains("Butternut Squash", names);   // only an ambiguous-term candidate
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), names);
    }

    [Fact]
    public void Constructor_rejects_invalid_tables()
    {
        Assert.Throws<ArgumentException>(() => new IngredientAliasDictionary(new Dictionary<string, string> { ["123"] = "Milk" }));
        Assert.Throws<ArgumentException>(() => new IngredientAliasDictionary(new Dictionary<string, string> { ["milk"] = " " }));
        Assert.Throws<ArgumentException>(() => new IngredientAliasDictionary(
            ambiguousTerms: new Dictionary<string, IReadOnlyList<string>> { ["pepper"] = ["Bell Peppers"] }));
    }

    [Fact]
    public void An_empty_dictionary_matches_nothing()
    {
        var dictionary = new IngredientAliasDictionary(new Dictionary<string, string>(), [],
            new Dictionary<string, IReadOnlyList<string>>());

        Assert.Empty(dictionary.FindMatches(["milk"]));
    }

    private IReadOnlyList<IngredientAliasMatch> Longest(string product)
    {
        var matches = _dictionary.FindMatches(IngredientAliasDictionary.Tokenize(product));
        var longest = matches.Max(match => match.Length);
        return matches.Where(match => match.Length == longest).ToList();
    }
}
