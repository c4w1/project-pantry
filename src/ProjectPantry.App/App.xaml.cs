using System.Diagnostics;
using Microsoft.UI.Xaml;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Services;

namespace ProjectPantry.App;

public partial class App : Application
{
    private Window? _window;

    /// <summary>
    /// The app's database connection factory. Created directly for now;
    /// move into the DI container once APP-05 lands.
    /// </summary>
    public static PantryDbContextFactory DbContextFactory { get; } = PantryDbContextFactory.CreateDefault();

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // DB-06: create %LOCALAPPDATA%\ProjectPantry\pantry.db on first run and apply pending migrations.
        try
        {
            await new DatabaseService(DbContextFactory).InitializeAsync();
        }
        catch (Exception ex)
        {
            // TODO: replace with the logging framework (APP-06) and an error dialog.
            Debug.WriteLine($"Database initialization failed: {ex}");
        }

        _window = new MainWindow();
        _window.Activate();
    }
}
