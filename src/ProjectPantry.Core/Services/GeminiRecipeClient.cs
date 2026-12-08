using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace ProjectPantry.Core.Services;

/// <summary>Gemini generateContent with JSON output (<c>responseMimeType</c> + <c>responseJsonSchema</c>).</summary>
public sealed class GeminiRecipeClient(HttpClient httpClient, ILogger<GeminiRecipeClient> logger)
    : RecipeModelClient(httpClient, logger)
{
    public override string Provider => AiProviderNames.Gemini;

    /// <summary>Gemini puts the model in the URL rather than the body.</summary>
    public static string EndpointFor(string modelId, string? baseUrl = null) =>
        $"{(string.IsNullOrWhiteSpace(baseUrl) ? AiEndpointSettings.DefaultBaseUrl(AiProviderNames.Gemini) : baseUrl)!.TrimEnd('/')}/v1beta/models/{Uri.EscapeDataString(modelId)}:generateContent";

    protected override HttpRequestMessage CreateRequest(RecipePrompt prompt, string apiKey, AiModelOption model, string? baseUrl)
    {
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt.SystemText })
            },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt.UserText })
            }),
            ["generationConfig"] = new JsonObject
            {
                ["responseMimeType"] = "application/json",
                ["responseJsonSchema"] = ParseSchema(prompt)
            }
        };

        // Header rather than the ?key= query string, so the key can't end up in a logged URL.
        var request = new HttpRequestMessage(HttpMethod.Post, EndpointFor(model.Id, baseUrl)) { Content = JsonContent(body) };
        request.Headers.Add("x-goog-api-key", apiKey);
        return request;
    }

    /// <summary>Gemini answers a bad key with 400 INVALID_ARGUMENT and reason API_KEY_INVALID.</summary>
    protected override bool IsInvalidKeyResponse(HttpStatusCode status, string body) =>
        status == HttpStatusCode.BadRequest &&
        (body.Contains("API_KEY_INVALID", StringComparison.Ordinal) ||
         body.Contains("API key not valid", StringComparison.OrdinalIgnoreCase));

    protected override string? DescribeRefusal(JsonNode response)
    {
        if (response["promptFeedback"]?["blockReason"] is not null)
            return DeclinedMessage;

        var finishReason = FirstCandidate(response)?["finishReason"]?.GetValue<string>();
        return finishReason is "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" ? DeclinedMessage : null;
    }

    protected override string? ExtractText(JsonNode response)
    {
        if (FirstCandidate(response)?["content"]?["parts"] is not JsonArray parts)
            return null;

        var text = new StringBuilder();
        foreach (var part in parts)
        {
            if (part?["thought"]?.GetValue<bool>() == true)
                continue;
            text.Append(part?["text"]?.GetValue<string>());
        }
        return text.ToString();
    }

    private static JsonNode? FirstCandidate(JsonNode response) =>
        response["candidates"] is JsonArray { Count: > 0 } candidates ? candidates[0] : null;
}
