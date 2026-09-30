namespace ProjectPantry.Core.Services;

public interface IApiKeyStorageService
{
    string? GetApiKey(string provider);
    void SaveApiKey(string provider, string apiKey);
    void DeleteApiKey(string provider);
}