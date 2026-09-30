namespace ProjectPantry.Core.Services;

public interface IAiConnectionService
{
    Task<AiConnectionResult> TestConnectionAsync(
        string provider,
        string apiKey);
}

public record AiConnectionResult(
    bool Success,
    string Message);