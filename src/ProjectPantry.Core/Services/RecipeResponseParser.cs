using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>AI-08: turns a provider reply into contract recipes.</summary>
public interface IRecipeResponseParser
{
    /// <summary>
    /// The valid recipes in the reply, at most <c>RecipeCount</c> of them. Empty when nothing usable could be
    /// read; the service treats that as a malformed reply.
    /// </summary>
    IReadOnlyList<RecipeDto> Parse(string? text, RecipeGenerationRequest request);
}

/// <summary>
/// Lenient by design: models wrap JSON in code fences or prose, use "tbsp" for Tablespoon, number their
/// steps, or send numbers as strings. Each recipe and ingredient is read on its own, so one bad item is
/// repaired or dropped without losing the rest. A recipe is kept only if, after repair, it passes
/// <see cref="RecipeContractValidation.ValidateRecipe"/>.
/// </summary>
public sealed partial class RecipeResponseParser : IRecipeResponseParser
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>Common spellings mapped to <see cref="MeasurementUnit"/> names. Enum names match on their own.</summary>
    private static readonly Dictionary<string, MeasurementUnit> UnitAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ct"] = MeasurementUnit.Count, ["whole"] = MeasurementUnit.Count, ["piece"] = MeasurementUnit.Count,
        ["pieces"] = MeasurementUnit.Count, ["pc"] = MeasurementUnit.Count, ["pcs"] = MeasurementUnit.Count,
        ["ea"] = MeasurementUnit.Each,
        ["g"] = MeasurementUnit.Gram, ["gr"] = MeasurementUnit.Gram, ["gram"] = MeasurementUnit.Gram, ["grams"] = MeasurementUnit.Gram,
        ["kg"] = MeasurementUnit.Kilogram, ["kgs"] = MeasurementUnit.Kilogram, ["kilograms"] = MeasurementUnit.Kilogram,
        ["oz"] = MeasurementUnit.Ounce, ["ounces"] = MeasurementUnit.Ounce,
        ["lb"] = MeasurementUnit.Pound, ["lbs"] = MeasurementUnit.Pound, ["pounds"] = MeasurementUnit.Pound,
        ["ml"] = MeasurementUnit.Milliliter, ["milliliters"] = MeasurementUnit.Milliliter, ["millilitres"] = MeasurementUnit.Milliliter,
        ["l"] = MeasurementUnit.Liter, ["liters"] = MeasurementUnit.Liter, ["litre"] = MeasurementUnit.Liter, ["litres"] = MeasurementUnit.Liter,
        ["fl oz"] = MeasurementUnit.FluidOunce, ["floz"] = MeasurementUnit.FluidOunce, ["fluid ounce"] = MeasurementUnit.FluidOunce,
        ["fluid ounces"] = MeasurementUnit.FluidOunce,
        ["tsp"] = MeasurementUnit.Teaspoon, ["teaspoons"] = MeasurementUnit.Teaspoon,
        ["tbsp"] = MeasurementUnit.Tablespoon, ["tbs"] = MeasurementUnit.Tablespoon, ["tablespoons"] = MeasurementUnit.Tablespoon,
        ["cups"] = MeasurementUnit.Cup, ["c"] = MeasurementUnit.Cup,
        ["pt"] = MeasurementUnit.Pint, ["pints"] = MeasurementUnit.Pint,
        ["qt"] = MeasurementUnit.Quart, ["quarts"] = MeasurementUnit.Quart,
        ["gal"] = MeasurementUnit.Gallon, ["gallons"] = MeasurementUnit.Gallon
    };

    public IReadOnlyList<RecipeDto> Parse(string? text, RecipeGenerationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var json = ExtractJson(text);
        if (json is null)
            return [];

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException)
        {
            return [];
        }

        using (document)
        {
            var options = request.Options ?? new RecipeGenerationOptions();
            var pantryNames = (request.Pantry ?? [])
                .Select(item => item.Name?.Trim())
                .Where(name => !string.IsNullOrEmpty(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(name => name!, name => name!, StringComparer.OrdinalIgnoreCase);
            var limit = Math.Clamp(options.RecipeCount, 1, RecipeContractValidation.MaxRecipeCount);

            return RecipeElements(document.RootElement)
                .Select(element => ReadRecipe(element, options, pantryNames))
                .OfType<RecipeDto>()
                .Take(limit)
                .ToList();
        }
    }

    /// <summary>
    /// The JSON part of the reply: the inside of a ``` fence if there is one, otherwise everything from the
    /// first '{' or '[' to the last matching closer, which drops any sentence before or after the JSON.
    /// </summary>
    private static string? ExtractJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var fence = CodeFence().Match(text);
        if (fence.Success)
            text = fence.Groups["body"].Value;

        var start = text.IndexOfAny(['{', '[']);
        if (start < 0)
            return null;

        var end = text.LastIndexOf(text[start] == '{' ? '}' : ']');
        return end > start ? text[start..(end + 1)] : null;
    }

    /// <summary>Accepts { "recipes": [...] }, a bare array of recipes, or a single recipe object.</summary>
    private static IEnumerable<JsonElement> RecipeElements(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
            return root.EnumerateArray();

        if (root.ValueKind != JsonValueKind.Object)
            return [];

        if (Property(root, "recipes") is { ValueKind: JsonValueKind.Array } recipes)
            return recipes.EnumerateArray();

        return Property(root, "title") is not null ? [root] : [];
    }

    private static RecipeDto? ReadRecipe(
        JsonElement element,
        RecipeGenerationOptions options,
        IReadOnlyDictionary<string, string> pantryNames)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        var title = ReadString(element, "title");
        if (string.IsNullOrEmpty(title))
            return null;

        // Servings is required; fall back to what the user asked for, and drop the recipe if there's neither.
        var servings = ReadInt(element, "servings") is > 0 and var s ? s : options.Servings;
        if (servings is not > 0)
            return null;

        var ingredients = Property(element, "ingredients") is { ValueKind: JsonValueKind.Array } ingredientArray
            ? ingredientArray.EnumerateArray()
                .Select(ingredient => ReadIngredient(ingredient, pantryNames))
                .OfType<RecipeIngredientDto>()
                .ToList()
            : [];

        var instructions = Property(element, "instructions") is { ValueKind: JsonValueKind.Array } stepArray
            ? stepArray.EnumerateArray().Select(ReadStep).OfType<string>().ToList()
            : [];

        var recipe = new RecipeDto(
            title,
            ReadString(element, "description") ?? string.Empty,
            servings.Value,
            Math.Max(0, ReadInt(element, "prepTimeMinutes") ?? 0),
            Math.Max(0, ReadInt(element, "cookTimeMinutes") ?? 0),
            Enum.TryParse<MealType>(ReadString(element, "mealType"), ignoreCase: true, out var mealType)
                && Enum.IsDefined(mealType) ? mealType : MealType.Any,
            ingredients,
            instructions);

        return RecipeContractValidation.ValidateRecipe(recipe).Count == 0 ? recipe : null;
    }

    private static RecipeIngredientDto? ReadIngredient(JsonElement element, IReadOnlyDictionary<string, string> pantryNames)
    {
        // A bare string ("2 eggs") has no structure to trust; keep the name and let the user read it.
        if (element.ValueKind == JsonValueKind.String)
        {
            var bare = element.GetString()?.Trim();
            return string.IsNullOrEmpty(bare) ? null : Ingredient(bare, null, null, null, null, pantryNames);
        }

        if (element.ValueKind != JsonValueKind.Object)
            return null;

        var name = ReadString(element, "name");
        if (string.IsNullOrEmpty(name))
            return null;

        bool? isFromPantry = Property(element, "isFromPantry") switch
        {
            { ValueKind: JsonValueKind.True } => true,
            { ValueKind: JsonValueKind.False } => false,
            { ValueKind: JsonValueKind.String } value when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null
        };

        return Ingredient(name, ReadDecimal(element, "amount"), ReadString(element, "unit"), isFromPantry,
            ReadString(element, "notes"), pantryNames);
    }

    private static RecipeIngredientDto? Ingredient(
        string name,
        decimal? amount,
        string? unit,
        bool? isFromPantry,
        string? notes,
        IReadOnlyDictionary<string, string> pantryNames)
    {
        // Use the pantry's spelling when the name matches one, so consumers can match it exactly.
        var pantryName = pantryNames.GetValueOrDefault(name);
        name = pantryName ?? name;
        if (name.Length > RecipeContractValidation.MaxIngredientNameLength)
            return null;

        return new RecipeIngredientDto(
            name,
            amount is > 0 ? amount : null,
            NormalizeUnit(unit),
            isFromPantry ?? pantryName is not null,
            string.IsNullOrEmpty(notes) ? null : notes);
    }

    private static string? ReadStep(JsonElement element)
    {
        var step = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Object => ReadString(element, "text") ?? ReadString(element, "step") ?? ReadString(element, "instruction"),
            _ => null
        };

        if (string.IsNullOrWhiteSpace(step))
            return null;

        step = StepNumber().Replace(step.Trim(), string.Empty).Trim();
        return step.Length == 0 ? null : step;
    }

    /// <summary>A MeasurementUnit name when the unit is one (or a known abbreviation of one), else the trimmed text.</summary>
    public static string? NormalizeUnit(string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit))
            return null;

        var trimmed = unit.Trim().TrimEnd('.');
        if (Enum.TryParse<MeasurementUnit>(trimmed, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            && !int.TryParse(trimmed, out _))
            return parsed.ToString();

        return UnitAliases.TryGetValue(trimmed, out var alias) ? alias.ToString() : trimmed;
    }

    private static JsonElement? Property(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }
        return null;
    }

    private static string? ReadString(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value && value.GetString()?.Trim() is { Length: > 0 } text
            ? text
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        ReadDecimal(element, name) is { } value && value <= int.MaxValue && value >= int.MinValue
            ? (int)Math.Round(value, MidpointRounding.AwayFromZero)
            : null;

    /// <summary>A JSON number, or a string holding one ("2", "1.5", "1/2", "1 1/2").</summary>
    private static decimal? ReadDecimal(JsonElement element, string name)
    {
        switch (Property(element, name))
        {
            case { ValueKind: JsonValueKind.Number } number:
                return number.TryGetDecimal(out var value) ? value : null;
            case { ValueKind: JsonValueKind.String } text:
                return ParseNumber(text.GetString());
            default:
                return null;
        }
    }

    private static decimal? ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        text = text.Trim();
        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var plain))
            return plain;

        var fraction = Fraction().Match(text);
        if (!fraction.Success)
            return null;

        var denominator = decimal.Parse(fraction.Groups["den"].Value, CultureInfo.InvariantCulture);
        if (denominator == 0)
            return null;

        var whole = fraction.Groups["whole"].Success
            ? decimal.Parse(fraction.Groups["whole"].Value, CultureInfo.InvariantCulture)
            : 0;
        return Math.Round(whole + decimal.Parse(fraction.Groups["num"].Value, CultureInfo.InvariantCulture) / denominator, 3);
    }

    [GeneratedRegex(@"```[a-zA-Z]*\s*(?<body>[\s\S]*?)```")]
    private static partial Regex CodeFence();

    /// <summary>"1. ", "2) ", "Step 3: ", "4 - ". Needs a space after the marker, so "350-degree oven" is kept.</summary>
    [GeneratedRegex(@"^(?:step\s*)?\d+\s*(?:[.):]|\s-)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex StepNumber();

    [GeneratedRegex(@"^(?:(?<whole>\d+)\s+)?(?<num>\d+)\s*/\s*(?<den>\d+)$")]
    private static partial Regex Fraction();
}
