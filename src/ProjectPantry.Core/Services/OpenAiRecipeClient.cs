using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace ProjectPantry.Core.Services;

/// <summary>OpenAI Chat Completions with <c>response_format</c> = strict json_schema.</summary>
public sealed class OpenAiRecipeClient(HttpClient httpClient, ILogger<OpenAiRecipeClient> logger)
    : RecipeModelClient(httpClient, logger)
{
    public const string Endpoint = "https://api.openai.com/v1/chat/completions";
    public const string Model = "gpt-5-mini";

    public override string Provider => AiProviderNames.OpenAi;

    protected override HttpRequestMessage CreateRequest(RecipePrompt prompt, string apiKey)
    {
        var body = new JsonObject
        {
            ["model"] = Model,
            ["reasoning_effort"] = "low",
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = prompt.SystemText },
                new JsonObject { ["role"] = "user", ["content"] = prompt.UserText }),
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = "recipes",
                    ["strict"] = true,
                    ["schema"] = ParseSchema(prompt)
                }
            }
        };

        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = JsonContent(body) };
        request.Headers.Authorization = new("Bearer", apiKey);
        return request;
    }

    protected override string? DescribeRefusal(JsonNode response) =>
        string.IsNullOrWhiteSpace(FirstMessage(response)?["refusal"]?.GetValue<string>()) ? null : DeclinedMessage;

    protected override string? ExtractText(JsonNode response) =>
        FirstMessage(response)?["content"]?.GetValue<string>();

    private static JsonNode? FirstMessage(JsonNode response) =>
        response["choices"] is JsonArray { Count: > 0 } choices ? choices[0]?["message"] : null;
}
