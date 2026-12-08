using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Core.Helpers;
using ProjectPantry.App.Services;     // NavigationService
using Microsoft.Extensions.Logging;

namespace ProjectPantry.App;

public partial class App : Application
{
    private Window? _window;

    /// <summary>Main window, exposed for window-handle-bound pickers (FileOpenPicker). Set in OnLaunched.</summary>
    public static Window MainWindow { get; private set; } = null!;

    /// <summary>
    /// Root container for the app. Built once in the constructor, before
    /// OnLaunched, so anything resolved during startup is already available.
    /// </summary>
    public static IServiceProvider Services { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        Services = ConfigureServices();
        RegisterGlobalExceptionLogging();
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

        services.AddPantryLogging();

        // ---- Services (singleton) ------------------------------------------
        services.AddSingleton<IApiKeyStorageService, WindowsApiKeyStorageService>();
        services.AddSingleton<IAiConnectionService>(
            _ => new AiConnectionService(AiConnectionService.CreateHttpClient()));
        services.AddSingleton<IRetailerIdentifier, RetailerIdentifier>();
        services.AddSingleton<IIngredientClassifier, RuleBasedIngredientClassifier>();   // ING-06: swap for an AI classifier here
        services.AddSingleton<IReceiptIngredientParser, ReceiptIngredientParser>();      // ING-05
        services.AddSingleton<IIngredientSuggestionService, IngredientSuggestionService>();   // UI-08

        // DB-02 / DB-06. One factory, one database, for the life of the process.
        //
        // Registered as IDbContextFactory<PantryDbContext> — NOT as the concrete
        // PantryDbContextFactory — because that is the type DatabaseService's
        // constructor asks for. Registering only the concrete type would leave
        // the interface unresolvable and ValidateOnBuild would throw at startup.
        //
        // The factory lambda is needed because PantryDbContextFactory is built
        // through CreateDefault() rather than a public constructor. If it ever
        // gains one, this becomes
        services.AddSingleton<IDbContextFactory<PantryDbContext>>(
            _ => PantryDbContextFactory.CreateDefault());

        services.AddSingleton<IDatabaseService, DatabaseService>();
        services.AddSingleton<DatabaseStartup>();
        services.AddSingleton<IIngredientRepository, IngredientRepository>();
        services.AddSingleton<IInventoryRepository, InventoryRepository>();
        services.AddSingleton<IPurchaseHistoryRepository, PurchaseHistoryRepository>();
        services.AddSingleton<IAliasRepository, AliasRepository>();
        services.AddSingleton<ISavedRecipeRepository, SavedRecipeRepository>();
        services.AddSingleton<IUserSettingsRepository, UserSettingsRepository>();
        services.AddSingleton<IReceiptInventoryImporter, ReceiptInventoryImporter>();

        services.AddSingleton<NavigationService>();
        services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<NavigationService>());

        services.AddSingleton<ICookingSessionStore, CookingSessionStore>();
        services.AddSingleton<ICookingStarter, CookingStarter>();
        services.AddSingleton<ICookingNavigator, CookingNavigator>();
        services.AddSingleton<IScreenAwakeService, ScreenAwakeService>();

        // AI-11: reads on this PC unless "Read receipts with AI" is on. Tesseract is registered as itself
        // because the AI processor falls back to it, and it is the IReceiptOcrProcessor everything else gets.
        services.AddSingleton<TesseractReceiptOcrProcessor>();
        services.AddSingleton<IAiReceiptReader>(sp => new AnthropicReceiptReader(
            RecipeModelClient.CreateHttpClient(), sp.GetRequiredService<ILogger<AnthropicReceiptReader>>()));
        services.AddSingleton<IReceiptOcrProcessor>(sp => new AiReceiptOcrProcessor(
            sp.GetRequiredService<TesseractReceiptOcrProcessor>(),
            sp.GetRequiredService<IAiReceiptReader>(),
            sp.GetRequiredService<IReceiptImagePreparer>(),
            sp.GetRequiredService<IUserSettingsRepository>(),
            sp.GetRequiredService<IAiProviderConfigLoader>(),
            sp.GetRequiredService<ILogger<AiReceiptOcrProcessor>>()));
        services.AddSingleton<IReceiptStorageService, ReceiptStorageService>();
        services.AddSingleton<IReceiptImagePreparer, WindowsReceiptImagePreparer>();

        // AI-01..10: recipe generation. Provider HTTP stays in these Core services; each client gets its
        // own HttpClient with the generation timeout (longer than AiConnectionService's 10 s test).
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IAiProviderConfigLoader, AiProviderConfigLoader>();
        services.AddSingleton<IPantrySnapshotBuilder, PantrySnapshotBuilder>();
        services.AddSingleton<IRecipePromptBuilder, RecipePromptBuilder>();
        services.AddSingleton<IRecipeResponseParser, RecipeResponseParser>();
        services.AddSingleton<IRecipeModelClient>(sp => new AnthropicRecipeClient(
            RecipeModelClient.CreateHttpClient(), sp.GetRequiredService<ILogger<AnthropicRecipeClient>>()));
        services.AddSingleton<IRecipeModelClient>(sp => new OpenAiRecipeClient(
            RecipeModelClient.CreateHttpClient(), sp.GetRequiredService<ILogger<OpenAiRecipeClient>>()));
        services.AddSingleton<IRecipeModelClient>(sp => new GeminiRecipeClient(
            RecipeModelClient.CreateHttpClient(), sp.GetRequiredService<ILogger<GeminiRecipeClient>>()));
        services.AddSingleton<IRecipeModelClient>(sp => new LmStudioRecipeClient(
            RecipeModelClient.CreateHttpClient(), sp.GetRequiredService<ILogger<LmStudioRecipeClient>>()));
        services.AddSingleton<IRecipeGenerationService, RecipeGenerationService>();
        services.AddSingleton<IPantryAvailabilityService, PantryAvailabilityService>();

        services.AddSingleton<ICookingConsumptionService, CookingConsumptionService>();

        // ---- ViewModels (transient) ----------------------------------------
        services.AddTransient<AddIngredientViewModel>();
        services.AddTransient<EditIngredientViewModel>();
        services.AddTransient<EditInventoryItemViewModel>();

        // ViewModels — transient, per APP-04's documented convention.
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<InventoryViewModel>();   // PAN-08
        services.AddTransient<ReceiptHistoryViewModel>();
        services.AddTransient<SettingsViewModel>();    // SET-01, 02
        services.AddTransient<ReceiptUploadViewModel>();
        services.AddTransient<ReceiptImportReviewViewModel>();
        services.AddTransient<ReceiptImportConfirmationViewModel>();
        services.AddTransient<IngredientClassificationViewModel>();   // UI-08
        services.AddTransient<RecipeGenerationViewModel>();   // AI-09
        services.AddTransient<RecipeDetailViewModel>();
        services.AddTransient<SavedRecipesViewModel>();

        services.AddTransient<AddRecipeViewModel>();
        services.AddTransient<CookingModeViewModel>();
        services.AddTransient<PantryCheckViewModel>();
        services.AddTransient<FinishCookingViewModel>();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            // Fail loudly at startup on a bad registration rather than at the
            // moment some page happens to navigate. Cheap insurance while the
            // graph is small; revisit if startup time ever becomes a problem.
            //
            // NOTE for DB tickets: this validates registrations without constructing
            // them, but singletons are still created on first use during startup,
            // so DatabaseService's CONSTRUCTOR must stay cheap — no file I/O,
            // no connection opening, no migrations. All of that belongs in
            // InitializeAsync(), which OnLaunched runs below. The current
            // primary-constructor form (it only stores the factory) is fine.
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

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var logger = GetService<ILogger<App>>();
        try
        {
            logger.LogInformation("Project Pantry starting");

            // DB-06: create %LOCALAPPDATA%\ProjectPantry\pantry.db on first run and
            // apply pending migrations. Resolved from the container — the same
            // singleton instance every ViewModel will later be injected with, not a
            // throwaway built with `new`.
            var startup = GetService<DatabaseStartup>();
            var databaseReady = await startup.TryInitializeAsync();

            var window = new MainWindow();
            _window = window;
            MainWindow = window;
            window.Activate();

            if (!databaseReady && !await startup.RecoverAsync(() => AskAboutDatabaseFailureAsync(window)))
            {
                logger.LogInformation("Quitting because the database could not be opened");
                Exit();
                return;
            }

            var savedTheme = await GetService<IUserSettingsRepository>()
                .GetAsync(SettingsViewModel.ThemeSettingKey);
            if (savedTheme is not null && !SettingsViewModel.IsSupportedThemePreference(savedTheme))
            {
                logger.LogWarning("Unsupported saved theme preference {ThemePreference}; using system theme", savedTheme);
            }
            window.ApplyTheme(SettingsViewModel.IsSupportedThemePreference(savedTheme)
                ? savedTheme!
                : SettingsViewModel.ThemeSystem);

            // The shell comes last so no page can query a database whose migrations haven't run yet.
            window.ShowShell();
        }
        catch (Exception ex)
        {
            // async void: an exception escaping from here would end the process with no explanation.
            logger.LogCritical(ex, "Startup failed");
            Exit();
        }
    }

    private static async Task<DatabaseFailureChoice> AskAboutDatabaseFailureAsync(MainWindow window)
    {
        await window.WhenContentLoadedAsync();

        var dialog = new ContentDialog
        {
            XamlRoot = window.Content.XamlRoot,
            Title = "Project Pantry couldn't open its database",
            Content = new TextBlock
            {
                Text = DatabaseStartup.FailureMessage,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true   // so the log folder path can be copied
            },
            PrimaryButtonText = "Retry",
            CloseButtonText = "Quit",
            DefaultButton = ContentDialogButton.Primary
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary
            ? DatabaseFailureChoice.Retry
            : DatabaseFailureChoice.Quit;
    }

    private void RegisterGlobalExceptionLogging()
    {
        var logger = GetService<ILogger<App>>();

        UnhandledException += (_, e) =>
            logger.LogCritical(e.Exception, "Unhandled UI exception: {Message}", e.Message);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            logger.LogCritical(e.ExceptionObject as Exception,
                "Unhandled exception (terminating: {IsTerminating})", e.IsTerminating);

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            logger.LogError(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };
    }
}
