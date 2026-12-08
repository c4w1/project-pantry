using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>
/// The provider's raw reply text (expected to be JSON), or the failure to report. Text is null exactly
/// when Failure is set.
/// </summary>
public sealed record ModelCallResult(string? Text, RecipeGenerationFailure? Failure = null, string? Message = null)
{
    public static ModelCallResult Failed(RecipeGenerationFailure failure, string message) => new(null, failure, message);
}

/// <summary>AI-03 / AI-07: one AI provider's text-generation endpoint.</summary>
public interface IRecipeModelClient
{
    /// <summary>The <see cref="AiProviderNames"/> value this client serves.</summary>
    string Provider { get; }

    /// <summary>
    /// Sends the prompt to the model and returns the reply text. Expected failures (HTTP errors, timeouts,
    /// no connection, empty replies) come back as a failed result; cancelling the token throws.
    /// </summary>
    Task<ModelCallResult> CompleteAsync(
        RecipePrompt prompt,
        string apiKey,
        AiModelOption model,
        CancellationToken cancellationToken = default,
        string? baseUrl = null);
}

/// <summary>
/// HTTP plumbing and AI-09 error mapping shared by the provider clients. The API key only ever goes into
/// a request header; logs carry the provider and status code, never the key or the response body.
/// </summary>
public abstract class RecipeModelClient(HttpClient httpClient, ILogger logger) : IRecipeModelClient
{
    /// <summary>Generation takes longer than the 10 s connection test, so clients get their own HttpClient.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(90);

    public static HttpClient CreateHttpClient() => new() { Timeout = DefaultTimeout };

    public abstract string Provider { get; }

    public async Task<ModelCallResult> CompleteAsync(
        RecipePrompt prompt,
        string apiKey,
        AiModelOption model,
        CancellationToken cancellationToken = default,
        string? baseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(model);

        using var request = CreateRequest(prompt, apiKey, model, baseUrl);
        HttpStatusCode status;
        string body;

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // Not the caller's token, so HttpClient.Timeout fired.
            logger.LogWarning("{Provider} recipe request timed out", Provider);
            return ModelCallResult.Failed(RecipeGenerationFailure.Network,
                $"{Provider} took too long to respond. Check your connection and try again.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            logger.LogWarning("{Provider} recipe request failed ({ExceptionType})", Provider, ex.GetType().Name);
            return ModelCallResult.Failed(RecipeGenerationFailure.Network,
                $"Couldn't reach {Provider}. Check your internet connection and try again.");
        }

        if ((int)status is < 200 or > 299)
        {
            logger.LogWarning("{Provider} recipe request returned {StatusCode}", Provider, (int)status);
            return MapErrorStatus(status, body);
        }

        string? text;
        try
        {
            var root = JsonNode.Parse(body);
            if (root is null)
                return Empty();

            if (DescribeRefusal(root) is { } refusal)
            {
                logger.LogWarning("{Provider} declined the recipe request", Provider);
                return ModelCallResult.Failed(RecipeGenerationFailure.EmptyResponse, refusal);
            }

            text = ExtractText(root);
        }
        catch (JsonException)
        {
            // A 2xx whose envelope isn't JSON at all; hand it to the parser, which will reject or salvage it.
            text = body;
        }
        catch (InvalidOperationException)
        {
            // JSON, but a field has an unexpected type (GetValue<string> on a number, say): no usable text.
            text = null;
        }

        return string.IsNullOrWhiteSpace(text) ? Empty() : new ModelCallResult(text);
    }

    /// <summary>Builds the provider request, including the auth header.</summary>
    protected abstract HttpRequestMessage CreateRequest(RecipePrompt prompt, string apiKey, AiModelOption model, string? baseUrl);

    /// <summary>The generated text from a successful response envelope, or null if there is none.</summary>
    protected abstract string? ExtractText(JsonNode response);

    /// <summary>A user-facing message when the provider declined to answer, otherwise null.</summary>
    protected virtual string? DescribeRefusal(JsonNode response) => null;

    /// <summary>Whether a 400 response means the key itself was rejected (Gemini does this).</summary>
    protected virtual bool IsInvalidKeyResponse(HttpStatusCode status, string body) => false;

    protected static StringContent JsonContent(JsonNode body) =>
        new(body.ToJsonString(), Encoding.UTF8, "application/json");

    protected static JsonNode ParseSchema(RecipePrompt prompt) => JsonNode.Parse(prompt.JsonSchema)!;

    protected string DeclinedMessage =>
        $"{Provider} declined to suggest recipes for this request. Try different options.";

    private ModelCallResult MapErrorStatus(HttpStatusCode status, string body)
    {
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || IsInvalidKeyResponse(status, body))
        {
            return ModelCallResult.Failed(RecipeGenerationFailure.InvalidApiKey,
                $"{Provider} rejected your API key. Check it in Settings.");
        }

        if (status == HttpStatusCode.TooManyRequests)
        {
            return ModelCallResult.Failed(RecipeGenerationFailure.RateLimited,
                $"{Provider} is limiting requests right now. Wait a minute and try again.");
        }

        if ((int)status >= 500)
        {
            return ModelCallResult.Failed(RecipeGenerationFailure.Network,
                $"{Provider} is having problems right now ({(int)status}). Try again later.");
        }

        if (status == HttpStatusCode.BadRequest && Provider == AiProviderNames.LmStudio)
        {
            return ModelCallResult.Failed(RecipeGenerationFailure.Network,
                "LM Studio rejected the request. Check the loaded model ID and confirm that the model supports JSON Schema structured output.");
        }

        // Any other 4xx is a request the provider didn't accept, most likely because of the model: one
        // that has been retired, or one this key can't use. Report it like an unavailable service, but
        // mention the one thing the user can change.
        return ModelCallResult.Failed(RecipeGenerationFailure.Network,
            $"{Provider} couldn't handle the request ({(int)status}). Try another model in Settings, or try again later.");
    }

    private ModelCallResult Empty() =>
        ModelCallResult.Failed(RecipeGenerationFailure.EmptyResponse,
            $"{Provider} sent back an empty reply. Try again.");
}
