using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Windowing;
using ProjectPantry.App.Views;
using ProjectPantry.Core.ViewModels;
using WinRT.Interop;

namespace ProjectPantry.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = "Project Pantry";

        var windowHandle = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(windowHandle);
        AppWindow.GetFromWindowId(windowId)
            .SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Branding", "project-pantry.ico"));
    }

    /// <summary>
    /// Shows the app. The shell is a Page hosted in the window's root frame. ShellPage owns the
    /// NavigationView and the *content* frame that the NavigationService drives. It opens Home as
    /// soon as it loads, so call this only once the database is ready.
    /// </summary>
    public void ShowShell() => RootFrame.Navigate(typeof(ShellPage));

    public void ApplyTheme(string preference)
    {
        RootFrame.RequestedTheme = preference switch
        {
            SettingsViewModel.ThemeSystem => ElementTheme.Default,
            SettingsViewModel.ThemeLight => ElementTheme.Light,
            SettingsViewModel.ThemeDark => ElementTheme.Dark,
            _ => throw new ArgumentOutOfRangeException(nameof(preference), preference, "Unsupported theme preference.")
        };
    }

    /// <summary>Completes when the window can host a ContentDialog, which needs a loaded XamlRoot.</summary>
    public Task WhenContentLoadedAsync()
    {
        if (RootFrame.IsLoaded)
            return Task.CompletedTask;

        var loaded = new TaskCompletionSource();
        RootFrame.Loaded += OnLoaded;
        return loaded.Task;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            RootFrame.Loaded -= OnLoaded;
            loaded.TrySetResult();
        }
    }
}
