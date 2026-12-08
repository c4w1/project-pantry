using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Anthropic Messages API with structured outputs (<c>output_config.format</c> = json_schema), so the
/// reply is constrained to the recipe schema. On models that have them, server-side fallbacks re-run a
/// declined request on another model instead of returning the refusal.
/// </summary>
public sealed class AnthropicRecipeClient(HttpClient httpClient, ILogger<AnthropicRecipeClient> logger)
    : RecipeModelClient(httpClient, logger)
{
    public const string Endpoint = "https://api.anthropic.com/v1/messages";
    public const string ApiVersion = "2026-10-21";
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    public override string Provider => AiProviderNames.Anthropic;

    protected override HttpRequestMessage CreateRequest(RecipePrompt prompt, string apiKey, AiModelOption model, string? baseUrl)
    {
        var outputConfig = new JsonObject
        {
            ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = ParseSchema(prompt) }
        };
        if (model.Effort is { } effort)
            outputConfig["effort"] = effort;

        var body = new JsonObject
        {
            ["model"] = model.Id,
            ["max_tokens"] = 16000,
            ["system"] = prompt.SystemText,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = prompt.UserText }),
            ["output_config"] = outputConfig
        };
        if (model.HasServerSideFallback)
            body["fallbacks"] = "default";

        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = JsonContent(body) };
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", ApiVersion);
        if (model.HasServerSideFallback)
            request.Headers.Add("anthropic-beta", FallbackBeta);
        return request;
    }

    protected override string? DescribeRefusal(JsonNode response) =>
        response["stop_reason"]?.GetValue<string>() == "refusal" ? DeclinedMessage : null;

    protected override string? ExtractText(JsonNode response) => ReadText(response);

    /// <summary>Concatenates the text blocks of a Messages API response; thinking blocks are skipped.</summary>
    internal static string? ReadText(JsonNode response)
    {
        if (response["content"] is not JsonArray blocks)
            return null;

        var text = new StringBuilder();
        foreach (var block in blocks)
        {
            if (block?["type"]?.GetValue<string>() == "text")
                text.Append(block["text"]?.GetValue<string>());
        }
        return text.ToString();
    }
}
