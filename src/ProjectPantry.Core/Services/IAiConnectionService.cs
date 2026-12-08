namespace ProjectPantry.Core.Services;

public interface IAiConnectionService
{
    Task<AiConnectionResult> TestConnectionAsync(
        string provider,
        string apiKey,
        string? baseUrl = null);
}

public record AiConnectionResult(
    bool Success,
    string Message);