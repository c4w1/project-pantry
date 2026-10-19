using System.Text;
using System.Text.RegularExpressions;

namespace ProjectPantry.Core.Services;

/// <summary>One dictionary phrase found in a product name, as token positions.</summary>
public sealed record IngredientAliasMatch(int Start, int Length, string Phrase, IReadOnlyList<string> Ingredients, bool IsNonFood)
{
    /// <summary>The phrase names several possible ingredients ("pepper": Bell Peppers or Black Pepper).</summary>
    public bool IsAmbiguous => !IsNonFood && Ingredients.Count > 1;
}

/// <summary>
/// ING-07. Maps product phrases to pantry ingredients ("shredded cheddar" contains "cheddar" →
/// Cheddar Cheese), lists non-food product phrases, phrases that could mean several ingredients,
/// and descriptor words that don't change the ingredient. Phrases are compared lower-case with
/// simple plural folding, so "eggs" and "egg" are the same entry.
///
/// Names keep the detail a recipe needs (Cheddar Cheese, Chicken Breast) and drop brand, form and
/// packaging. Each table can be replaced through the constructor; when the same phrase appears in
/// several tables, aliases win over ambiguous terms, which win over non-food terms.
/// </summary>
public sealed class IngredientAliasDictionary
{
    private static readonly IReadOnlyDictionary<string, string> DefaultAliases = new Dictionary<string, string>
    {
        // Dairy and eggs
        ["milk"] = "Milk", ["almond milk"] = "Almond Milk", ["oat milk"] = "Oat Milk", ["soy milk"] = "Soy Milk",
        ["coconut milk"] = "Coconut Milk", ["buttermilk"] = "Buttermilk", ["half and half"] = "Half and Half",
        ["heavy cream"] = "Heavy Cream", ["whipping cream"] = "Heavy Cream", ["heavy whipping cream"] = "Heavy Cream",
        ["sour cream"] = "Sour Cream", ["cream cheese"] = "Cream Cheese", ["cottage cheese"] = "Cottage Cheese",
        ["butter"] = "Butter", ["egg"] = "Eggs", ["yogurt"] = "Yogurt", ["greek yogurt"] = "Greek Yogurt",
        ["cheese"] = "Cheese", ["cheddar"] = "Cheddar Cheese", ["cheddar cheese"] = "Cheddar Cheese",
        ["mozzarella"] = "Mozzarella Cheese", ["mozzarella cheese"] = "Mozzarella Cheese",
        ["parmesan"] = "Parmesan Cheese", ["parmesan cheese"] = "Parmesan Cheese", ["swiss cheese"] = "Swiss Cheese",
        ["provolone"] = "Provolone Cheese", ["monterey jack"] = "Monterey Jack Cheese",
        ["pepper jack"] = "Pepper Jack Cheese", ["colby jack"] = "Colby Jack Cheese", ["feta"] = "Feta Cheese",
        ["ricotta"] = "Ricotta Cheese", ["american cheese"] = "American Cheese", ["goat cheese"] = "Goat Cheese",
        ["brie"] = "Brie",

        // Meat, fish and protein
        ["chicken"] = "Chicken", ["chicken breast"] = "Chicken Breast", ["chicken thigh"] = "Chicken Thighs",
        ["chicken wing"] = "Chicken Wings", ["chicken drumstick"] = "Chicken Drumsticks",
        ["whole chicken"] = "Whole Chicken", ["ground beef"] = "Ground Beef", ["ground turkey"] = "Ground Turkey",
        ["ground pork"] = "Ground Pork", ["beef"] = "Beef", ["steak"] = "Steak", ["pork chop"] = "Pork Chops",
        ["pork"] = "Pork", ["bacon"] = "Bacon", ["ham"] = "Ham", ["sausage"] = "Sausage", ["turkey"] = "Turkey",
        ["hot dog"] = "Hot Dogs", ["salmon"] = "Salmon", ["shrimp"] = "Shrimp", ["tuna"] = "Tuna", ["cod"] = "Cod",
        ["tilapia"] = "Tilapia", ["tofu"] = "Tofu",

        // Produce
        ["banana"] = "Bananas", ["apple"] = "Apples", ["orange"] = "Oranges", ["lemon"] = "Lemons", ["lime"] = "Limes",
        ["grape"] = "Grapes", ["strawberry"] = "Strawberries", ["blueberry"] = "Blueberries",
        ["raspberry"] = "Raspberries", ["blackberry"] = "Blackberries", ["pineapple"] = "Pineapple",
        ["mango"] = "Mangoes", ["peach"] = "Peaches", ["pear"] = "Pears", ["watermelon"] = "Watermelon",
        ["cantaloupe"] = "Cantaloupe", ["avocado"] = "Avocados", ["tomato"] = "Tomatoes",
        ["roma tomato"] = "Roma Tomatoes", ["cherry tomato"] = "Cherry Tomatoes", ["grape tomato"] = "Grape Tomatoes",
        ["onion"] = "Onions", ["yellow onion"] = "Yellow Onions", ["red onion"] = "Red Onions",
        ["white onion"] = "White Onions", ["green onion"] = "Green Onions", ["scallion"] = "Green Onions",
        ["garlic"] = "Garlic", ["potato"] = "Potatoes", ["sweet potato"] = "Sweet Potatoes", ["carrot"] = "Carrots",
        ["celery"] = "Celery", ["broccoli"] = "Broccoli", ["cauliflower"] = "Cauliflower", ["spinach"] = "Spinach",
        ["lettuce"] = "Lettuce", ["romaine"] = "Romaine Lettuce", ["kale"] = "Kale", ["cabbage"] = "Cabbage",
        ["cucumber"] = "Cucumbers", ["zucchini"] = "Zucchini", ["bell pepper"] = "Bell Peppers",
        ["red pepper"] = "Bell Peppers", ["green pepper"] = "Bell Peppers", ["jalapeno"] = "Jalapenos",
        ["mushroom"] = "Mushrooms", ["corn"] = "Corn", ["green bean"] = "Green Beans", ["asparagus"] = "Asparagus",
        ["cilantro"] = "Cilantro", ["parsley"] = "Parsley", ["basil"] = "Basil", ["ginger"] = "Ginger",

        // Bakery, grains and pantry
        ["bread"] = "Bread", ["sourdough bread"] = "Sourdough Bread", ["whole wheat bread"] = "Whole Wheat Bread",
        ["bagel"] = "Bagels", ["tortilla"] = "Tortillas", ["rice"] = "Rice", ["brown rice"] = "Brown Rice",
        ["pasta"] = "Pasta", ["spaghetti"] = "Spaghetti", ["penne"] = "Penne", ["macaroni"] = "Macaroni",
        ["noodle"] = "Noodles", ["flour"] = "Flour", ["all purpose flour"] = "All-Purpose Flour", ["sugar"] = "Sugar",
        ["brown sugar"] = "Brown Sugar", ["baking soda"] = "Baking Soda", ["baking powder"] = "Baking Powder",
        ["salt"] = "Salt", ["black pepper"] = "Black Pepper", ["olive oil"] = "Olive Oil",
        ["vegetable oil"] = "Vegetable Oil", ["canola oil"] = "Canola Oil", ["vinegar"] = "Vinegar",
        ["marinara sauce"] = "Marinara Sauce", ["pasta sauce"] = "Pasta Sauce", ["tomato sauce"] = "Tomato Sauce",
        ["tomato paste"] = "Tomato Paste", ["diced tomato"] = "Diced Tomatoes", ["soy sauce"] = "Soy Sauce",
        ["ketchup"] = "Ketchup", ["mustard"] = "Mustard", ["mayonnaise"] = "Mayonnaise", ["mayo"] = "Mayonnaise",
        ["peanut butter"] = "Peanut Butter", ["almond butter"] = "Almond Butter", ["honey"] = "Honey",
        ["maple syrup"] = "Maple Syrup", ["jelly"] = "Jelly", ["jam"] = "Jam", ["oat"] = "Oats", ["oatmeal"] = "Oats",
        ["cereal"] = "Cereal", ["chicken broth"] = "Chicken Broth", ["beef broth"] = "Beef Broth",
        ["vegetable broth"] = "Vegetable Broth", ["chicken stock"] = "Chicken Stock", ["black bean"] = "Black Beans",
        ["pinto bean"] = "Pinto Beans", ["kidney bean"] = "Kidney Beans", ["chickpea"] = "Chickpeas",
        ["lentil"] = "Lentils", ["vanilla extract"] = "Vanilla Extract", ["cinnamon"] = "Cinnamon",
        ["chocolate chip"] = "Chocolate Chips", ["chocolate chip cookie"] = "Cookies", ["cookie"] = "Cookies",
        ["cracker"] = "Crackers", ["salsa"] = "Salsa", ["hummus"] = "Hummus", ["pizza"] = "Pizza",
        ["almond"] = "Almonds", ["walnut"] = "Walnuts", ["pecan"] = "Pecans", ["peanut"] = "Peanuts",
        ["cashew"] = "Cashews", ["raisin"] = "Raisins",

        // Drinks
        ["water"] = "Water", ["coffee"] = "Coffee", ["tea"] = "Tea", ["orange juice"] = "Orange Juice",
        ["apple juice"] = "Apple Juice"
    };

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> DefaultAmbiguousTerms =
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["pepper"] = ["Bell Peppers", "Black Pepper"],
            ["cream"] = ["Heavy Cream", "Sour Cream"],
            ["oil"] = ["Olive Oil", "Vegetable Oil"],
            ["bean"] = ["Black Beans", "Green Beans"],
            ["juice"] = ["Orange Juice", "Apple Juice"],
            ["squash"] = ["Butternut Squash", "Yellow Squash"]
        };

    private static readonly string[] DefaultNonFoodTerms =
    [
        "dish soap", "soap", "detergent", "laundry detergent", "dishwasher detergent", "paper towel", "toilet paper",
        "bath tissue", "facial tissue", "tissue", "napkin", "paper plate", "plastic cup", "trash bag", "garbage bag",
        "storage bag", "aluminum foil", "foil", "plastic wrap", "parchment paper", "wipe", "bleach", "cleaner",
        "sponge", "toothpaste", "toothbrush", "mouthwash", "floss", "shampoo", "conditioner", "body wash", "lotion",
        "deodorant", "razor", "shaving cream", "sunscreen", "diaper", "battery", "light bulb", "dog food",
        "cat food", "cat litter", "pet food", "vitamin", "medicine", "pain reliever", "bandage", "candle",
        "air freshener", "fabric softener", "dryer sheet", "gift card", "greeting card", "magazine", "charcoal",
        "lighter"
    ];

    // Words that describe form, size, grade or packaging without changing the ingredient.
    private static readonly string[] DefaultDescriptors =
    [
        "organic", "fresh", "large", "medium", "small", "extra", "jumbo", "whole", "shredded", "sliced", "diced",
        "chopped", "grated", "crumbled", "chunk", "boneless", "skinless", "frozen", "baby", "reduced", "fat", "low",
        "lowfat", "nonfat", "free", "skim", "natural", "raw", "virgin", "premium", "classic", "original", "plain",
        "yellow", "red", "green", "white", "crown", "floret", "bag", "family", "pack", "value", "unsalted", "salted",
        "lean", "hass", "roma", "sweet", "seedless", "mini", "petite", "thin", "thick", "cut", "style", "vine",
        "ripe", "local", "farm", "pure", "light", "lite", "sharp", "mild", "grade", "aa", "cage", "grass", "fed",
        "range", "pasture", "raised", "wild", "caught", "fillet", "trimmed", "peeled", "washed", "and", "with", "of",
        "the", "in"
    ];

    private static readonly Regex NonLetter = new(@"[^\p{L}]+", RegexOptions.CultureInvariant);

    private readonly Dictionary<string, (IReadOnlyList<string> Ingredients, bool IsNonFood)> _phrases = new(StringComparer.Ordinal);
    private readonly HashSet<string> _descriptors;
    private readonly int _longestPhrase;

    public IngredientAliasDictionary(
        IReadOnlyDictionary<string, string>? aliases = null,
        IEnumerable<string>? nonFoodTerms = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? ambiguousTerms = null,
        IEnumerable<string>? descriptors = null)
    {
        foreach (var term in nonFoodTerms ?? DefaultNonFoodTerms)
            _phrases[Key(term, nameof(nonFoodTerms))] = ([], true);

        foreach (var (term, ingredients) in ambiguousTerms ?? DefaultAmbiguousTerms)
        {
            var names = ingredients.Select(name => Name(name, nameof(ambiguousTerms))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count < 2)
                throw new ArgumentException("An ambiguous term must name at least two ingredients.", nameof(ambiguousTerms));
            _phrases[Key(term, nameof(ambiguousTerms))] = (names, false);
        }

        foreach (var (alias, ingredient) in aliases ?? DefaultAliases)
            _phrases[Key(alias, nameof(aliases))] = ([Name(ingredient, nameof(aliases))], false);

        _descriptors = (descriptors ?? DefaultDescriptors).SelectMany(Tokenize).ToHashSet(StringComparer.Ordinal);
        _longestPhrase = _phrases.Keys.Select(key => key.Count(c => c == ' ') + 1).DefaultIfEmpty(0).Max();
        IngredientNames = _phrases.Values
            .Where(entry => !entry.IsNonFood)
            .SelectMany(entry => entry.Ingredients)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Every pantry ingredient the dictionary can produce, alphabetically; used for correction suggestions.</summary>
    public IReadOnlyList<string> IngredientNames { get; }

    /// <summary>Every food phrase (not non-food, not ambiguous), for fuzzy matching of misread words.</summary>
    public IEnumerable<KeyValuePair<string, string>> FoodPhrases
        => _phrases.Where(pair => !pair.Value.IsNonFood && pair.Value.Ingredients.Count == 1)
            .Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Ingredients[0]));

    public bool IsDescriptor(string token) => _descriptors.Contains(token);

    /// <summary>Lower-cases, splits on anything that isn't a letter and folds plurals ("Tomatoes" → "tomato").</summary>
    public static IReadOnlyList<string> Tokenize(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : NonLetter.Split(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
                .Where(token => token.Length > 0)
                .Select(Singular)
                .ToList();

    /// <summary>Every dictionary phrase that occurs in the tokens, at every position.</summary>
    public IReadOnlyList<IngredientAliasMatch> FindMatches(IReadOnlyList<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        var matches = new List<IngredientAliasMatch>();
        for (var start = 0; start < tokens.Count; start++)
        {
            for (var length = Math.Min(_longestPhrase, tokens.Count - start); length > 0; length--)
            {
                var phrase = string.Join(' ', tokens.Skip(start).Take(length));
                if (_phrases.TryGetValue(phrase, out var entry))
                    matches.Add(new IngredientAliasMatch(start, length, phrase, entry.Ingredients, entry.IsNonFood));
            }
        }
        return matches;
    }

    private static string Key(string phrase, string parameterName)
    {
        var key = string.Join(' ', Tokenize(phrase));
        return key.Length > 0 ? key : throw new ArgumentException("Dictionary phrases must contain letters.", parameterName);
    }

    private static string Name(string ingredient, string parameterName)
        => string.IsNullOrWhiteSpace(ingredient)
            ? throw new ArgumentException("Ingredient names must not be empty.", parameterName)
            : ingredient.Trim();

    // Deliberately simple: the same folding is applied to receipts and to dictionary phrases,
    // so it only needs to be consistent, not linguistically perfect ("cookies" and "cookie" both become "cooky").
    private static string Singular(string word)
    {
        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal)) return word[..^3] + "y";
        if (word.Length > 3 && word.EndsWith("ie", StringComparison.Ordinal)) return word[..^2] + "y";
        if (word.Length > 4 && word.EndsWith("oes", StringComparison.Ordinal)) return word[..^2];
        if (word.Length > 4 && (word.EndsWith("ches", StringComparison.Ordinal) || word.EndsWith("shes", StringComparison.Ordinal)
                                || word.EndsWith("xes", StringComparison.Ordinal) || word.EndsWith("sses", StringComparison.Ordinal)))
            return word[..^2];
        if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)
            && !word.EndsWith("us", StringComparison.Ordinal) && !word.EndsWith("is", StringComparison.Ordinal))
            return word[..^1];
        return word;
    }
}
