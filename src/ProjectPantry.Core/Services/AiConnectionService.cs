using System.Net;
using System.Net.Http.Headers;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Checks a key by listing the provider's models, which spends no tokens. Anthropic's request uses the
/// API version recipe generation uses, so a pass shows generation's version and key are accepted. It can't
/// show that the model chosen in Settings is available to the key; only generating a recipe does that.
/// </summary>
public sealed class AiConnectionService(HttpClient httpClient) : IAiConnectionService
{
    private const string AnthropicModelsUrl = "https://api.anthropic.com/v1/models?limit=1";
    private const string OpenAiModelsUrl = "https://api.openai.com/v1/models";
    private const string GeminiModelsPath = "/v1beta/models?pageSize=1";

    /// <summary>The client this service runs on in the app: a test should fail much faster than generation.</summary>
    public static HttpClient CreateHttpClient() => new() { Timeout = TimeSpan.FromSeconds(10) };

    public async Task<AiConnectionResult> TestConnectionAsync(string provider, string apiKey, string? baseUrl = null)
    {
        var localProvider = provider == AiProviderNames.LmStudio;
        if (string.IsNullOrWhiteSpace(apiKey) && !localProvider)
        {
            return new AiConnectionResult(false, "Enter an API key before testing the connection.");
        }

        string? normalizedBaseUrl = null;
        if (AiEndpointSettings.SupportsCustomBaseUrl(provider) &&
            !AiEndpointSettings.TryNormalize(provider, baseUrl, out normalizedBaseUrl, out var endpointMessage))
        {
            return new AiConnectionResult(false, endpointMessage);
        }

        using var request = CreateRequest(provider, apiKey, normalizedBaseUrl);
        if (request is null)
        {
            return new AiConnectionResult(false, $"Unsupported AI provider: {provider}");
        }

        try
        {
            using var response = await httpClient.SendAsync(request);
            return response.IsSuccessStatusCode
                ? new AiConnectionResult(true, $"{provider} connection successful.")
                : DescribeFailure(provider, response.StatusCode);
        }
        catch (TaskCanceledException)
        {
            return new AiConnectionResult(false, $"The {provider} connection test timed out.");
        }
        catch (HttpRequestException)
        {
            return new AiConnectionResult(false, $"Could not connect to {provider}. Check your internet connection.");
        }
    }

    private static HttpRequestMessage? CreateRequest(string provider, string apiKey, string? baseUrl)
    {
        switch (provider)
        {
            case AiProviderNames.Anthropic:
                var anthropic = new HttpRequestMessage(HttpMethod.Get, AnthropicModelsUrl);
                anthropic.Headers.Add("x-api-key", apiKey);
                anthropic.Headers.Add("anthropic-version", AnthropicRecipeClient.ApiVersion);
                return anthropic;

            case AiProviderNames.OpenAi:
                var openAi = new HttpRequestMessage(HttpMethod.Get, OpenAiModelsUrl);
                openAi.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                return openAi;

            case AiProviderNames.Gemini:
                var geminiBaseUrl = baseUrl ?? AiEndpointSettings.DefaultBaseUrl(provider)!;
                var gemini = new HttpRequestMessage(HttpMethod.Get, $"{geminiBaseUrl.TrimEnd('/')}{GeminiModelsPath}");
                gemini.Headers.Add("x-goog-api-key", apiKey);
                return gemini;

            case AiProviderNames.LmStudio:
                var lmStudioBaseUrl = baseUrl ?? AiEndpointSettings.DefaultBaseUrl(provider)!;
                var lmStudio = new HttpRequestMessage(HttpMethod.Get, $"{lmStudioBaseUrl.TrimEnd('/')}/models");
                if (!string.IsNullOrWhiteSpace(apiKey))
                    lmStudio.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                return lmStudio;

            default:
                return null;
        }
    }

    private static AiConnectionResult DescribeFailure(string provider, HttpStatusCode status)
    {
        // Gemini reports an invalid key as a 400, so these three don't mean what they do elsewhere.
        var geminiRejected = provider == AiProviderNames.Gemini &&
            status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

        var message = status switch
        {
            _ when geminiRejected => $"{provider} rejected the API key or its configuration.",
            HttpStatusCode.Unauthorized => $"{provider} rejected the API key.",
            HttpStatusCode.Forbidden => $"{provider} refused access for this API key.",
            HttpStatusCode.TooManyRequests => $"{provider} was reached, but the request was rate limited.",
            _ => $"{provider} returned {(int)status} {status}."
        };

        return new AiConnectionResult(false, message);
    }
}
