namespace ProjectPantry.Core.Services;

/// <summary>
/// Placeholder service that exists to prove the DI wiring in APP-04 works
/// end to end (register -> build -> resolve -> bind). It is deliberately
/// trivial and has no dependencies of its own.
///
/// Safe to delete once DatabaseService (DB-02) and NavigationService (APP-07)
/// are registered and something real is being resolved.
/// </summary>
public interface IAppInfoService
{
    string AppName { get; }
    string Version { get; }

    /// <summary>Single line suitable for a status bar or About box.</summary>
    string GetDisplayVersion();
}

/// <inheritdoc cref="IAppInfoService"/>
public sealed class AppInfoService : IAppInfoService
{
    public string AppName => "Project Pantry";

    public string Version =>
        typeof(AppInfoService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public string GetDisplayVersion() => $"{AppName} v{Version}";
}
