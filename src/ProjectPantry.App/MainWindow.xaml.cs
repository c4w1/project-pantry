using Microsoft.UI.Xaml;
using ProjectPantry.App.Views;

namespace ProjectPantry.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = "Project Pantry";

        // The shell is a Page hosted in the window's root frame. ShellPage owns the
        // NavigationView and the *content* frame that the NavigationService drives.
        RootFrame.Navigate(typeof(ShellPage));
    }
}