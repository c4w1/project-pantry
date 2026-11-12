using System.Text.Json.Nodes;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Tests.Fixtures;

/// <summary>Canned model output and provider response envelopes for the recipe generation tests.</summary>
internal static class RecipeReplies
{
    /// <summary>Dummy keys in each provider's format. Not real credentials.</summary>
    public const string AnthropicKey = "sk-ant-test-0000000000";
    public const string OpenAiKey = "sk-test-0000000000";
    public const string GeminiKey = "gemini-test-0000000000";

    public static RecipeGenerationRequest Request(int recipeCount = 3, int? servings = 2) => new(
        [
            new PantrySnapshotItem("Eggs", 6m, MeasurementUnit.Count, new DateOnly(2026, 10, 30)),
            new PantrySnapshotItem("Spinach", 200m, MeasurementUnit.Gram),
            new PantrySnapshotItem("Butter", 250m, MeasurementUnit.Gram)
        ],
        new RecipeGenerationOptions(servings, 30, MealType.Breakfast, recipeCount));

    /// <summary>One valid recipe object in the contract shape.</summary>
    public const string ValidRecipeJson = """
        {
          "title": "Spinach Omelette",
          "description": "Uses up the spinach.",
          "servings": 2,
          "prepTimeMinutes": 5,
          "cookTimeMinutes": 10,
          "mealType": "Breakfast",
          "ingredients": [
            { "name": "Eggs", "amount": 4, "unit": "Count", "isFromPantry": true, "notes": null },
            { "name": "Spinach", "amount": 60, "unit": "Gram", "isFromPantry": true, "notes": "chopped" },
            { "name": "Feta Cheese", "amount": 50, "unit": "Gram", "isFromPantry": false, "notes": null }
          ],
          "instructions": ["Whisk the eggs.", "Wilt the spinach.", "Cook until set."]
        }
        """;

    /// <summary>The full reply: <c>{ "recipes": [ValidRecipeJson] }</c>.</summary>
    public const string ValidJson = "{ \"recipes\": [ " + ValidRecipeJson + " ] }";

    public const string Garbage = "Sorry, I can't help with recipes today.";

    public static string Anthropic(string text, string stopReason = "end_turn") => new JsonObject
    {
        ["id"] = "msg_test",
        ["type"] = "message",
        ["role"] = "assistant",
        ["stop_reason"] = stopReason,
        ["content"] = new JsonArray(
            new JsonObject { ["type"] = "thinking", ["thinking"] = "" },
            new JsonObject { ["type"] = "text", ["text"] = text })
    }.ToJsonString();

    public static string OpenAi(string? text, string? refusal = null) => new JsonObject
    {
        ["choices"] = new JsonArray(new JsonObject
        {
            ["index"] = 0,
            ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text, ["refusal"] = refusal },
            ["finish_reason"] = "stop"
        })
    }.ToJsonString();

    public static string Gemini(string text, string finishReason = "STOP") => new JsonObject
    {
        ["candidates"] = new JsonArray(new JsonObject
        {
            ["content"] = new JsonObject
            {
                ["role"] = "model",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = text })
            },
            ["finishReason"] = finishReason
        })
    }.ToJsonString();
}
