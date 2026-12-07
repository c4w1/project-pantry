using System.Text.Json.Nodes;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

public sealed class RecipePromptBuilderTests
{
    private static readonly RecipePromptBuilder Builder = new(new FixedTimeProvider(new DateTimeOffset(2026, 10, 28, 12, 0, 0, TimeSpan.Zero)));

    private static RecipeGenerationRequest Request(RecipeGenerationOptions? options = null) => new(
        [
            new PantrySnapshotItem("Spinach", 200m, MeasurementUnit.Gram, new DateOnly(2026, 10, 30), StorageLocation.Fridge),
            new PantrySnapshotItem("Chicken Breast", 1.25m, MeasurementUnit.Pound, new DateOnly(2026, 11, 20)),
            new PantrySnapshotItem("Old Yogurt", 1m, MeasurementUnit.Cup, new DateOnly(2026, 10, 20)),
            new PantrySnapshotItem("Rice", 2m, MeasurementUnit.Cup)
        ],
        options ?? new RecipeGenerationOptions(Servings: 4, MaxTotalTimeMinutes: 45, MealType.Dinner, RecipeCount: 2));

    [Fact]
    public void Lists_every_pantry_item_with_amount_and_unit_under_the_pantry_heading()
    {
        var user = Builder.Build(Request()).UserText;
        var pantrySection = user[user.IndexOf(RecipePromptBuilder.PantrySectionHeading, StringComparison.Ordinal)..
                                 user.IndexOf(RecipePromptBuilder.AdditionsSectionHeading, StringComparison.Ordinal)];

        Assert.Contains("- Spinach: 200 Gram", pantrySection);
        Assert.Contains("- Chicken Breast: 1.25 Pound", pantrySection);
        Assert.Contains("- Rice: 2 Cup", pantrySection);
    }

    [Fact]
    public void Flags_items_expiring_soon_and_expired_items()
    {
        var user = Builder.Build(Request()).UserText;

        Assert.Contains("- Spinach: 200 Gram (use soon, expires 2026-10-30, fridge)", user);
        Assert.Contains("- Chicken Breast: 1.25 Pound (expires 2026-11-20)", user);
        Assert.Contains("- Old Yogurt: 1 Cup (expired 2026-10-20)", user);
        Assert.Contains("Never use an item marked \"expired\"", Builder.Build(Request()).SystemText);
    }

    [Fact]
    public void Separates_optional_additions_and_maps_them_to_isFromPantry_false()
    {
        var prompt = Builder.Build(Request());

        var additions = prompt.UserText.IndexOf(RecipePromptBuilder.AdditionsSectionHeading, StringComparison.Ordinal);
        Assert.True(additions > prompt.UserText.IndexOf(RecipePromptBuilder.PantrySectionHeading, StringComparison.Ordinal));
        Assert.Contains("\"isFromPantry\": false", prompt.UserText[additions..]);
        Assert.Contains("set \"isFromPantry\": true", prompt.SystemText);
        Assert.Contains("never use more than the amount on hand", prompt.SystemText);
    }

    [Fact]
    public void Includes_the_users_options()
    {
        var user = Builder.Build(Request()).UserText;

        Assert.Contains("Number of recipes: 2", user);
        Assert.Contains("Servings per recipe: 4", user);
        Assert.Contains("Maximum total time (prep + cook): 45 minutes", user);
        Assert.Contains("Meal type: Dinner", user);
    }

    [Fact]
    public void Unset_options_read_as_no_preference()
    {
        var user = Builder.Build(Request(new RecipeGenerationOptions())).UserText;

        Assert.Contains("Number of recipes: 3", user);
        Assert.Contains("Servings per recipe: your choice", user);
        Assert.Contains("Maximum total time: no limit", user);
        Assert.Contains("Meal type: any", user);
        Assert.Contains("Dietary preference: none", user);
    }

    [Fact]
    public void Includes_dietary_preference_and_explicit_exclusions()
    {
        var user = Builder.Build(Request(new RecipeGenerationOptions(
            DietaryPreference: DietaryPreference.GlutenFree,
            ExcludedIngredients: ["peanuts", "milk"]))).UserText;

        Assert.Contains("Dietary preference: gluten-free", user);
        Assert.Contains("EXPLICIT INGREDIENT EXCLUSIONS:", user);
        Assert.Contains("- peanuts", user);
        Assert.Contains("- milk", user);
        Assert.Contains("Do not include these ingredients", user);
    }

    [Fact]
    public void Invalid_dietary_preference_is_rendered_as_no_preference()
    {
        var user = Builder.Build(Request(new RecipeGenerationOptions(DietaryPreference: (DietaryPreference)99))).UserText;

        Assert.Contains("Dietary preference: none", user);
    }

    [Fact]
    public void Requires_json_and_lists_the_measurement_unit_names()
    {
        var system = Builder.Build(Request()).SystemText;

        Assert.Contains("Reply with JSON only", system);
        foreach (var unit in Enum.GetNames<MeasurementUnit>())
            Assert.Contains(unit, system);
    }

    [Fact]
    public void Schema_is_valid_json_matching_the_contract_and_strict_mode_rules()
    {
        var schema = JsonNode.Parse(Builder.Build(Request()).JsonSchema)!;
        var recipe = schema["properties"]!["recipes"]!["items"]!;
        var ingredient = recipe["properties"]!["ingredients"]!["items"]!;

        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        Assert.False(recipe["additionalProperties"]!.GetValue<bool>());
        Assert.False(ingredient["additionalProperties"]!.GetValue<bool>());

        // Strict modes need every property listed as required.
        Assert.Equal(recipe["properties"]!.AsObject().Select(p => p.Key).Order(),
            recipe["required"]!.AsArray().Select(n => n!.GetValue<string>()).Order());
        Assert.Equal(["amount", "isFromPantry", "name", "notes", "unit"],
            ingredient["required"]!.AsArray().Select(n => n!.GetValue<string>()).Order());
        Assert.Equal(Enum.GetNames<MealType>(),
            recipe["properties"]!["mealType"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
