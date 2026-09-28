using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App;

public partial class App : Application
{
    private Window? _window;

    /// <summary>
    /// Root container for the app. Built once in the constructor, before
    /// OnLaunched, so anything resolved during startup is already available.
    /// </summary>
    public static IServiceProvider Services { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
    }

    /// <summary>
    /// The one and only place service registrations happen. If you need a type
    /// injected, register it here — do not build a second ServiceCollection and
    /// do not new up services inline in Views or ViewModels.
    ///
    /// LIFETIME CONVENTION (agreed for Sprint 1, applies to every ticket):
    ///   Services   -> AddSingleton. One instance for the life of the process.
    ///                 They hold shared state (DB connection, nav frame, cache)
    ///                 and must be safe to resolve from anywhere.
    ///   ViewModels -> AddTransient. A fresh instance per navigation/resolution.
    ///                 Navigating back to a page gives you clean state instead
    ///                 of whatever the previous visit left behind.
    ///   Scoped     -> not used. There is no request scope in a desktop app;
    ///                 if you think you need it, raise it in review first.
    ///
    /// Register services against their interface (ISomething -> Something) so
    /// tests in ProjectPantry.Tests can substitute a fake. ViewModels are
    /// registered as their concrete type — they are not abstracted.
    /// </summary>
    private static IServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        // ---- Services (singleton) ------------------------------------------
        services.AddSingleton<IAppInfoService, AppInfoService>();

        // services.AddSingleton<IDatabaseService, DatabaseService>();      // DB-02
        // services.AddSingleton<INavigationService, NavigationService>();  // APP-07

        // ---- ViewModels (transient) ----------------------------------------
        services.AddTransient<MainViewModel>();

        // services.AddTransient<InventoryViewModel>();                     // PAN-08
        // services.AddTransient<SettingsViewModel>();                      // SET-02

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            // Fail loudly at startup on a bad registration rather than at the
            // moment some page happens to navigate. Cheap insurance while the
            // graph is small; revisit if startup time ever becomes a problem.
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

    /// <summary>
    /// Resolve a registered service or ViewModel.
    /// Throws if <typeparamref name="T"/> was never registered — that is
    /// intentional. A missing registration is a bug, not a null to handle.
    /// </summary>
    public static T GetService<T>() where T : class
        => Services.GetRequiredService<T>();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
