using System.Text;
using System.Text.RegularExpressions;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-03. Turns printed receipt text into a clean, title-cased product name ready for matching:
/// "KRFT SHRD CHDR" → "Shredded Cheddar", "GV WHL MLK 1GAL" → "Whole Milk".
/// It fixes common OCR digit/letter swaps inside words, drops sizes, counts and store-brand
/// prefixes, and expands receipt abbreviations. Quantities are read separately by ING-04.
/// </summary>
public static class ProductNameNormalizer
{
    public const int MaxAliasKeyLength = 200;   // IngredientAliasEntity.NormalizedKey

    private const RegexOptions Options = RegexOptions.CultureInvariant;

    private static readonly Regex OcrDigitInWord = new(@"(?<=[A-Z])[015](?=[A-Z])", Options);

    private static readonly Regex Size = new(
        @"(?<![A-Z\d.])(?:\d+/\d+|\d+(?:\.\d+)?)\s*(?:FL\.?\s*OZ|OZ|LBS?|KG|GAL|ML|QT|PT|CT|PK|PACK|RL|ROLLS?|DZ|EA|G|L)\b",
        Options);

    private static readonly Regex Number = new(@"\d+(?:\.\d+)?\s*%|\d+(?:[./]\d+)*", Options);

    private static readonly Regex NonLetter = new(@"[^A-Z]+", Options);

    private static readonly HashSet<string> UnitWords = new(StringComparer.Ordinal)
    {
        "OZ", "FL", "LB", "LBS", "KG", "GAL", "ML", "QT", "PT", "CT", "PK", "EA", "DZ", "RL", "QTY"
    };

    // Alias keys keep the printed words and take off only what changes from one purchase to the next.
    private const RegexOptions KeyOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string KeyMoney = @"\$?\d{1,5}\.\d{2}";
    private const string KeyWeightUnit = "(?:LBS?|KG|OZ)";

    private static readonly Regex KeyWeighed = new(
        $@"\d+(?:\.\d+)?\s*{KeyWeightUnit}\s*@\s*(?:1\s*{KeyWeightUnit}\s*/\s*)?(?:{KeyMoney})?(?:\s*/\s*{KeyWeightUnit})?(?:\s+{KeyMoney})?",
        KeyOptions);

    private static readonly Regex KeyMultiBuy = new(
        $@"(?<![\d.])\d+\s*(?:@|X|AT)\s*{KeyMoney}(?:\s*/\s*EA)?(?:\s+{KeyMoney})?|(?<![\d.])\d+\s*@\s*$",
        KeyOptions);

    private static readonly Regex KeyQuantity = new(@"\bQTY\s*:?\s*\d+", KeyOptions);
    private static readonly Regex KeyLeadingCount = new(@"^\s*\d+\s*[@X]\s+(?=[A-Z])", KeyOptions);
    private static readonly Regex KeyItemCode = new(@"(?<![\w.])\d{4,}(?![\w.%])", KeyOptions);
    private static readonly Regex KeyLowerLInUpperWord = new(@"(?<=[A-Z])l(?=[A-Z]|\b)", Options);
    private static readonly Regex KeyTaxFlags = new(@"(?:\s+(?:KF|NF|FT|TF|TX|FN|F|N|X|T))+$", KeyOptions);
    private static readonly Regex KeyNoise = new(@"[^A-Z0-9%/.&' ]+", KeyOptions);
    private static readonly Regex KeySpaces = new(@"\s+", KeyOptions);

    // Store and national brands that say nothing about the ingredient. Matched as whole token runs.
    private static readonly string[][] BrandPhrases = new[]
    {
        "GREAT VALUE", "GV", "KIRKLAND SIGNATURE", "KIRKLAND", "KS", "KROGER", "KRO", "PRIVATE SELECTION",
        "PRIVATE SEL", "SIMPLE TRUTH", "GOOD GATHER", "GG", "MARKET PANTRY", "MKT PANTRY", "UP UP",
        "MEMBERS MARK", "TRADER JOES", "TJS", "SIGNATURE SELECT", "WHOLE FOODS", "FOOD LION", "KRFT", "KRAFT",
        "CHOBANI", "TYSON", "PERDUE", "DOLE", "DEL MONTE", "BARILLA", "HEINZ", "HORMEL", "OSCAR MAYER",
        "SARGENTO", "TILLAMOOK", "LAND O LAKES", "DANNON", "YOPLAIT", "GENERAL MILLS", "QUAKER", "KELLOGGS",
        "NABISCO", "PEPPERIDGE FARM", "NATURES OWN", "SARA LEE", "BIRDS EYE", "GREEN GIANT", "PROGRESSO",
        "CAMPBELLS", "HUNTS", "RAGU", "PREGO", "BERTOLLI", "POMPEIAN", "MCCORMICK", "DOMINO", "GOLD MEDAL",
        "PILLSBURY", "HORIZON", "FAIRLIFE", "DAIRY PURE", "DARIGOLD"
    }.Select(phrase => phrase.Split(' '))
     .OrderByDescending(tokens => tokens.Length)
     .ToArray();

    private static readonly Dictionary<string, string> Abbreviations = new(StringComparer.Ordinal)
    {
        ["SHRD"] = "SHREDDED", ["SHRED"] = "SHREDDED", ["CHDR"] = "CHEDDAR", ["CHED"] = "CHEDDAR",
        ["MOZZ"] = "MOZZARELLA", ["MOZ"] = "MOZZARELLA", ["PARM"] = "PARMESAN", ["CHS"] = "CHEESE", ["CHSE"] = "CHEESE",
        ["BNLS"] = "BONELESS", ["SKNLS"] = "SKINLESS", ["CHKN"] = "CHICKEN", ["CKN"] = "CHICKEN", ["CHIX"] = "CHICKEN",
        ["BRST"] = "BREAST", ["BRSTS"] = "BREASTS", ["THGH"] = "THIGHS", ["THG"] = "THIGHS", ["GRND"] = "GROUND",
        ["GRD"] = "GROUND", ["BF"] = "BEEF", ["BCN"] = "BACON", ["TRKY"] = "TURKEY", ["SAUS"] = "SAUSAGE",
        ["SLMN"] = "SALMON", ["SHRMP"] = "SHRIMP", ["TNA"] = "TUNA",
        ["ORG"] = "ORGANIC", ["ORGN"] = "ORGANIC", ["WHL"] = "WHOLE", ["MLK"] = "MILK", ["LG"] = "LARGE",
        ["LRG"] = "LARGE", ["MED"] = "MEDIUM", ["SM"] = "SMALL", ["XL"] = "EXTRA LARGE", ["GRK"] = "GREEK",
        ["YGRT"] = "YOGURT", ["YOG"] = "YOGURT", ["CHNK"] = "CHUNKS", ["CHNKS"] = "CHUNKS", ["SLCD"] = "SLICED",
        ["SLC"] = "SLICED", ["DCD"] = "DICED", ["FRZ"] = "FROZEN", ["FRZN"] = "FROZEN", ["FRSH"] = "FRESH",
        ["VEG"] = "VEGETABLE", ["VEGS"] = "VEGETABLES", ["TOM"] = "TOMATO", ["TOMS"] = "TOMATOES",
        ["BRD"] = "BREAD", ["BTR"] = "BUTTER", ["BUTR"] = "BUTTER", ["UNSLTD"] = "UNSALTED", ["SLTD"] = "SALTED",
        ["EVOO"] = "EXTRA VIRGIN OLIVE OIL", ["OLV"] = "OLIVE", ["PNT"] = "PEANUT", ["PB"] = "PEANUT BUTTER",
        ["JLY"] = "JELLY", ["CRM"] = "CREAM", ["SR"] = "SOUR", ["HVY"] = "HEAVY", ["WHP"] = "WHIPPING",
        ["BRWN"] = "BROWN", ["RCE"] = "RICE", ["SPGHTI"] = "SPAGHETTI", ["PST"] = "PASTA", ["SCE"] = "SAUCE",
        ["SAU"] = "SAUCE", ["GRN"] = "GREEN", ["YLW"] = "YELLOW", ["ONIN"] = "ONION", ["BRCLI"] = "BROCCOLI",
        ["STRWBRY"] = "STRAWBERRIES", ["BLUBRY"] = "BLUEBERRIES", ["BNNA"] = "BANANA", ["APPL"] = "APPLE",
        ["APL"] = "APPLE", ["AVOC"] = "AVOCADO", ["LTTC"] = "LETTUCE", ["SPNCH"] = "SPINACH", ["CRRT"] = "CARROTS",
        ["CUC"] = "CUCUMBER", ["PEPR"] = "PEPPER", ["GRLC"] = "GARLIC", ["CILN"] = "CILANTRO", ["ZUCC"] = "ZUCCHINI",
        ["GRAN"] = "GRANULATED", ["SGR"] = "SUGAR", ["FLR"] = "FLOUR", ["AP"] = "ALL PURPOSE", ["BKG"] = "BAKING",
        ["PWDR"] = "POWDER", ["VAN"] = "VANILLA", ["EXT"] = "EXTRACT", ["CINN"] = "CINNAMON", ["CHOC"] = "CHOCOLATE",
        ["TORT"] = "TORTILLAS", ["TRTLA"] = "TORTILLAS", ["BNS"] = "BEANS", ["BLK"] = "BLACK", ["PNTO"] = "PINTO",
        ["KDNY"] = "KIDNEY", ["OJ"] = "ORANGE JUICE", ["JCE"] = "JUICE", ["LEMN"] = "LEMON", ["PCH"] = "PEACH",
        ["BRTH"] = "BROTH", ["STK"] = "STOCK", ["CRKR"] = "CRACKERS", ["CRL"] = "CEREAL", ["OATML"] = "OATMEAL"
    };

    public static string Normalize(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return string.Empty;

        var text = description.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        text = OcrDigitInWord.Replace(text, match => match.Value switch { "0" => "O", "1" => "I", _ => "S" });
        text = Size.Replace(text, " ");
        text = Number.Replace(text, " ");
        text = text.Replace("'", string.Empty).Replace("’", string.Empty);
        text = NonLetter.Replace(text, " ");

        var tokens = RemoveBrands(text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(token => !UnitWords.Contains(token))
            .Select(token => Abbreviations.GetValueOrDefault(token, token));

        return string.Join(' ', tokens
            .SelectMany(token => token.Split(' '))
            .Select(TitleCase));
    }

    /// <summary>The form pantry names take, for a name that is already clean: "2% whole milk" → "2% Whole Milk".</summary>
    public static string ToTitleCase(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(TitleCase));
    }

    /// <summary>
    /// The key a printed line is learned under (<see cref="Data.Entities.IngredientAliasEntity"/>): the same
    /// product prints the same key at every store and on every scan. Case, spacing, item codes, prices,
    /// counts, weights, tax flags and common OCR swaps are removed. Brands and package sizes stay, so
    /// "MILK 2% GAL" and "MILK 1% GAL" can be learned separately. Empty when the line has no letters.
    /// </summary>
    public static string AliasKey(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return string.Empty;

        var text = KeyLowerLInUpperWord.Replace(description.Normalize(NormalizationForm.FormKC), "I").ToUpperInvariant();
        text = KeyWeighed.Replace(text, " ");
        text = KeyMultiBuy.Replace(text, " ");
        text = KeyQuantity.Replace(text, " ");
        text = KeyLeadingCount.Replace(text, " ");
        text = KeyItemCode.Replace(text, " ");
        text = OcrDigitInWord.Replace(text, match => match.Value switch { "0" => "O", "1" => "I", _ => "S" });
        text = KeyNoise.Replace(text, " ");
        text = KeySpaces.Replace(text, " ").Trim(' ', '.', '/', '&', '\'');
        text = KeyTaxFlags.Replace(text, string.Empty);

        if (!text.Any(char.IsLetter))
            return string.Empty;
        return text.Length <= MaxAliasKeyLength ? text : text[..MaxAliasKeyLength].TrimEnd();
    }

    private static List<string> RemoveBrands(string[] tokens)
    {
        var kept = new List<string>(tokens.Length);
        for (var i = 0; i < tokens.Length;)
        {
            var brand = BrandPhrases.FirstOrDefault(phrase =>
                i + phrase.Length <= tokens.Length
                && phrase.Select((word, offset) => tokens[i + offset] == word).All(same => same));

            if (brand is not null)
            {
                i += brand.Length;
                continue;
            }

            kept.Add(tokens[i]);
            i++;
        }
        return kept;
    }

    private static string TitleCase(string word)
        => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant();
}
