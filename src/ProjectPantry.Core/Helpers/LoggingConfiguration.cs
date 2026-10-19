// Core/Helpers/LoggingConfiguration.cs
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;

namespace ProjectPantry.Core.Helpers;

/// <summary>
/// APP-06. Registers Microsoft.Extensions.Logging backed by Serilog, writing to a rolling file under
/// %LOCALAPPDATA%\ProjectPantry\logs plus the debugger output window.
/// Everything else in the codebase depends only on ILogger&lt;T&gt;; this is the one place that knows about Serilog.
/// </summary>
public static class LoggingConfiguration
{
    private const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}";

    private const string FileNamePattern = "pantry-.log";   // Serilog inserts the date: pantry-20261019.log
    private const int RetainedFileCount = 14;
    private const long MaxFileBytes = 10 * 1024 * 1024;

    public static string DefaultLogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ProjectPantry", "logs");

    /// <param name="logDirectory">Override for tests. Null uses <see cref="DefaultLogDirectory"/>.</param>
    /// <param name="minimumLevel">Minimum level for ProjectPantry's own categories. "Microsoft.*" is held at Warning.</param>
    public static IServiceCollection AddPantryLogging(
        this IServiceCollection services,
        string? logDirectory = null,
        LogEventLevel minimumLevel = LogEventLevel.Information)
    {
        var logger = CreateLogger(logDirectory ?? DefaultLogDirectory, minimumLevel);
        return services.AddLogging(builder => builder.ClearProviders().AddSerilog(logger, dispose: true));
    }

    private static LoggerConfiguration BaseConfiguration(LogEventLevel minimumLevel) =>
        new LoggerConfiguration()
            .MinimumLevel.Is(minimumLevel)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)   // EF Core logs every SQL command at Information
            .WriteTo.Debug(outputTemplate: OutputTemplate);

    private static Serilog.ILogger CreateLogger(string directory, LogEventLevel minimumLevel)
    {
        try
        {
            Directory.CreateDirectory(directory);
            return BaseConfiguration(minimumLevel)
                .WriteTo.File(
                    Path.Combine(directory, FileNamePattern),
                    outputTemplate: OutputTemplate,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: RetainedFileCount,
                    fileSizeLimitBytes: MaxFileBytes,
                    rollOnFileSizeLimit: true,
                    shared: true)                                   // a second app instance can still start
                .CreateLogger();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never stop the app from starting. Fall back to the debugger output only.
            var fallback = BaseConfiguration(minimumLevel).CreateLogger();
            fallback.Warning(ex, "File logging is unavailable; logging to the debugger only");
            return fallback;
        }
    }
}