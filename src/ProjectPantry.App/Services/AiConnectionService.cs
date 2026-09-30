using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using ProjectPantry.Core.Services;

namespace ProjectPantry.App.Services;

public sealed class AiConnectionService : IAiConnectionService
{
    private readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public async Task<AiConnectionResult> TestConnectionAsync(
        string provider,
        string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new AiConnectionResult(
                false,
                "Enter an API key before testing the connection.");
        }

        switch (provider)
        {
            case "Anthropic":
                return await TestAnthropicAsync(apiKey);

            case "OpenAI":
                return await TestOpenAiAsync(apiKey);

            case "Google Gemini":
                return await TestGeminiAsync(apiKey);

            default:
                return new AiConnectionResult(
                    false,
                    $"Unsupported AI provider: {provider}");
        }
    }

    private async Task<AiConnectionResult> TestAnthropicAsync(
        string apiKey)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://api.anthropic.com/v1/messages");

        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");

        var json =
            "{\"model\":\"claude-haiku-4-5-20251001\",\"max_tokens\":1,\"messages\":[{\"role\":\"user\",\"content\":\"Hi\"}]}";

        request.Content = new StringContent(
            json,
            Encoding.UTF8,
            "application/json");

        try
        {
            using var response = await _httpClient.SendAsync(request);

            if (response.IsSuccessStatusCode)
            {
                return new AiConnectionResult(
                    true,
                    "Anthropic connection successful.");
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new AiConnectionResult(
                    false,
                    "Anthropic rejected the API key.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new AiConnectionResult(
                    false,
                    "Anthropic refused access for this API key.");
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new AiConnectionResult(
                    false,
                    "Anthropic was reached, but the request was rate limited.");
            }

            return new AiConnectionResult(
                false,
                $"Anthropic returned {(int)response.StatusCode} {response.StatusCode}.");
        }
        catch (TaskCanceledException)
        {
            return new AiConnectionResult(
                false,
                "The Anthropic connection test timed out.");
        }
        catch (HttpRequestException)
        {
            return new AiConnectionResult(
                false,
                "Could not connect to Anthropic. Check your internet connection.");
        }
    }

    private async Task<AiConnectionResult> TestOpenAiAsync(
        string apiKey)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "https://api.openai.com/v1/models");

        request.Headers.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                apiKey);

        try
        {
            using var response = await _httpClient.SendAsync(request);

            if (response.IsSuccessStatusCode)
            {
                return new AiConnectionResult(
                    true,
                    "OpenAI connection successful.");
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new AiConnectionResult(
                    false,
                    "OpenAI rejected the API key.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new AiConnectionResult(
                    false,
                    "OpenAI refused access for this API key.");
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new AiConnectionResult(
                    false,
                    "OpenAI was reached, but the request was rate limited.");
            }

            return new AiConnectionResult(
                false,
                $"OpenAI returned {(int)response.StatusCode} {response.StatusCode}.");
        }
        catch (TaskCanceledException)
        {
            return new AiConnectionResult(
                false,
                "The OpenAI connection test timed out.");
        }
        catch (HttpRequestException)
        {
            return new AiConnectionResult(
                false,
                "Could not connect to OpenAI. Check your internet connection.");
        }
    }

    private async Task<AiConnectionResult> TestGeminiAsync(
        string apiKey)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1");

        request.Headers.Add(
            "x-goog-api-key",
            apiKey);

        try
        {
            using var response = await _httpClient.SendAsync(request);

            if (response.IsSuccessStatusCode)
            {
                return new AiConnectionResult(
                    true,
                    "Google Gemini connection successful.");
            }

            if (response.StatusCode == HttpStatusCode.BadRequest ||
                response.StatusCode == HttpStatusCode.Unauthorized ||
                response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new AiConnectionResult(
                    false,
                    "Google Gemini rejected the API key or its configuration.");
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new AiConnectionResult(
                    false,
                    "Google Gemini was reached, but the request was rate limited.");
            }

            return new AiConnectionResult(
                false,
                $"Google Gemini returned {(int)response.StatusCode} {response.StatusCode}.");
        }
        catch (TaskCanceledException)
        {
            return new AiConnectionResult(
                false,
                "The Google Gemini connection test timed out.");
        }
        catch (HttpRequestException)
        {
            return new AiConnectionResult(
                false,
                "Could not connect to Google Gemini. Check your internet connection.");
        }
    }
}