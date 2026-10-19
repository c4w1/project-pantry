// tests/ProjectPantry.Tests/Helpers/LoggingConfigurationTests.cs
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Helpers;
using Serilog.Events;
using Xunit;

namespace ProjectPantry.Tests.Helpers;

/// <summary>Writes to a temp folder, never to the real %LOCALAPPDATA% logs folder.</summary>
public sealed class LoggingConfigurationTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "pantry-log-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (File.Exists(_dir)) File.Delete(_dir);                   // the fallback test makes it a file
            else if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private ServiceProvider Build(LogEventLevel level = LogEventLevel.Information) =>
        new ServiceCollection().AddPantryLogging(_dir, level).BuildServiceProvider();

    /// <summary>Logs, disposes the provider (which flushes and releases the file), then returns the log text.</summary>
    private string LogAndRead(Action<ILoggerFactory> log, LogEventLevel level = LogEventLevel.Information)
    {
        using (var provider = Build(level))
            log(provider.GetRequiredService<ILoggerFactory>());

        return File.ReadAllText(Directory.GetFiles(_dir, "pantry-*.log").Single());
    }

    [Fact]
    public void DefaultLogDirectory_IsUnderTheAppDataFolder()
    {
        Assert.EndsWith(Path.Combine("ProjectPantry", "logs"), LoggingConfiguration.DefaultLogDirectory);
    }

    [Fact]
    public void AddPantryLogging_CreatesTheFolder_AndWritesLevelCategoryAndMessage()
    {
        Assert.False(Directory.Exists(_dir));

        var text = LogAndRead(f => f.CreateLogger("ProjectPantry.Test").LogInformation("hello {Value}", 42));

        Assert.True(Directory.Exists(_dir));
        Assert.Contains("[INF]", text);
        Assert.Contains("ProjectPantry.Test", text);
        Assert.Contains("hello 42", text);
    }

    [Fact]
    public void AddPantryLogging_ResolvesTypedLoggers()
    {
        using var provider = Build();

        var logger = provider.GetRequiredService<ILogger<LoggingConfigurationTests>>();

        Assert.NotNull(logger);
    }

    [Fact]
    public void DebugMessages_AreSuppressedByDefault_ButWrittenWhenTheLevelIsLowered()
    {
        var defaultText = LogAndRead(f =>
        {
            var log = f.CreateLogger("ProjectPantry.Test");
            log.LogDebug("quiet debug");
            log.LogInformation("marker");
        });
        Assert.Contains("marker", defaultText);
        Assert.DoesNotContain("quiet debug", defaultText);

        File.Delete(Directory.GetFiles(_dir, "pantry-*.log").Single());

        var debugText = LogAndRead(f => f.CreateLogger("ProjectPantry.Test").LogDebug("loud debug"), LogEventLevel.Debug);
        Assert.Contains("loud debug", debugText);
    }

    [Fact]
    public void MicrosoftCategories_AreHeldAtWarning()
    {
        var text = LogAndRead(f =>
        {
            var ef = f.CreateLogger("Microsoft.EntityFrameworkCore.Database.Command");
            ef.LogInformation("select noise");
            ef.LogWarning("ef warning");
            f.CreateLogger("ProjectPantry.Test").LogInformation("our info");
        });

        Assert.DoesNotContain("select noise", text);
        Assert.Contains("ef warning", text);
        Assert.Contains("our info", text);
    }

    [Fact]
    public void Exceptions_AreWrittenWithTheirTypeAndMessage()
    {
        var text = LogAndRead(f =>
            f.CreateLogger("ProjectPantry.Test").LogError(new InvalidOperationException("boom"), "operation failed"));

        Assert.Contains("[ERR]", text);
        Assert.Contains("operation failed", text);
        Assert.Contains("InvalidOperationException", text);
        Assert.Contains("boom", text);
    }

    [Fact]
    public void WhenTheLogFolderCannotBeCreated_LoggingStillWorks_AndDoesNotThrow()
    {
        File.WriteAllText(_dir, "a file where the log folder should be");

        var exception = Record.Exception(() =>
        {
            using var provider = Build();
            provider.GetRequiredService<ILogger<LoggingConfigurationTests>>().LogError("still works");
        });

        Assert.Null(exception);
    }
}