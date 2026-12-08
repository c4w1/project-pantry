using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace ProjectPantry.Core.Services;

/// <summary>LM Studio's OpenAI-compatible Chat Completions endpoint with JSON-schema response formatting.</summary>
public sealed class LmStudioRecipeClient(HttpClient httpClient, ILogger<LmStudioRecipeClient> logger)
    : RecipeModelClient(httpClient, logger)
{
    public override string Provider => AiProviderNames.LmStudio;

    public static string EndpointFor(string baseUrl) => $"{baseUrl.TrimEnd('/')}/chat/completions";

    protected override HttpRequestMessage CreateRequest(RecipePrompt prompt, string apiKey, AiModelOption model, string? baseUrl)
    {
        var endpoint = string.IsNullOrWhiteSpace(baseUrl)
            ? AiEndpointSettings.DefaultBaseUrl(AiProviderNames.LmStudio)!
            : baseUrl;
        var body = new JsonObject
        {
            ["model"] = model.Id,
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

        var request = new HttpRequestMessage(HttpMethod.Post, EndpointFor(endpoint))
        {
            Content = JsonContent(body)
        };
        if (!string.IsNullOrWhiteSpace(apiKey))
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
