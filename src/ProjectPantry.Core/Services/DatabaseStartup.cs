using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Helpers;

namespace ProjectPantry.Core.Services;

/// <summary>What the user chose after the database failed to open at launch.</summary>
public enum DatabaseFailureChoice
{
    Retry,
    Quit
}

/// <summary>
/// Brings the database up at launch. The App owns the dialog that asks the user what to do;
/// the retry loop lives here so it can be tested without WinUI.
/// </summary>
public sealed class DatabaseStartup(IDatabaseService database, ILogger<DatabaseStartup> logger)
{
    /// <summary>Explains the failure and where to look, for the dialog that offers Retry and Quit.</summary>
    public static string FailureMessage =>
        "Project Pantry can't load your pantry without its database. Close anything else that might be "
        + "using it and retry, or quit and try again later.\n\n"
        + $"The log files in this folder say what went wrong:\n{LoggingConfiguration.DefaultLogDirectory}";

    public async Task<bool> TryInitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await database.InitializeAsync(cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Database initialization failed");
            return false;
        }
    }

    /// <summary>
    /// After a failed <see cref="TryInitializeAsync"/>: asks what to do and retries for as long as
    /// the user chooses to. Returns whether the database is now ready.
    /// </summary>
    public async Task<bool> RecoverAsync(Func<Task<DatabaseFailureChoice>> askUser)
    {
        while (await askUser() == DatabaseFailureChoice.Retry)
        {
            if (await TryInitializeAsync())
                return true;
        }

        return false;
    }
}
