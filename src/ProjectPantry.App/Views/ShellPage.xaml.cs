// src/ProjectPantry.App/Views/ShellPage.xaml.cs
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ProjectPantry.App.Services;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.App.Views;

public sealed partial class ShellPage : Page
{
    private readonly NavigationService _navigation;

    // Tag -> ViewModel type. Nav items carry a Tag string because XAML attributes
    // can't hold a Type; this is the only place the string is translated back.
    private static readonly Dictionary<string, Type> TagToViewModel = new()
    {
        ["Dashboard"] = typeof(DashboardViewModel),
        ["Inventory"] = typeof(InventoryViewModel),
        ["Recipes"] = typeof(RecipeGenerationViewModel),
        ["SavedRecipes"] = typeof(SavedRecipesViewModel),
        ["ReceiptHistory"] = typeof(ReceiptHistoryViewModel),
        ["Settings"]  = typeof(SettingsViewModel),
        ["Receipts"] = typeof(ReceiptUploadViewModel),
    };

    public ShellPage()
    {
        // Concrete type, not the interface: Initialize(Frame) and Register<,>() are
        // App-side members. The shell is the only thing that may touch them.
        _navigation = (NavigationService)App.GetService<INavigationService>();

        InitializeComponent();

        _navigation.Initialize(ContentFrame);
        ViewRegistry.RegisterViews(_navigation);

        _navigation.Navigated += OnNavigated;

        Loaded += (_, _) =>
        {
            // Launch into Home with the matching nav item selected.
            _navigation.NavigateTo<DashboardViewModel>();
        };
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string tag } &&
            TagToViewModel.TryGetValue(tag, out var viewModelType))
        {
            // Returns false when it's the destination we're already on, which is
            // exactly what keeps a duplicate off the back stack.
            _navigation.NavigateTo(viewModelType);
        }
    }

    // SelectionChanged doesn't fire for the item that's already highlighted, which is the case on a
    // sub-page such as receipt review. A click there should still go to that item's page.
    private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is NavigationViewItem { Tag: string tag } &&
            TagToViewModel.TryGetValue(tag, out var viewModelType))
        {
            _navigation.NavigateTo(viewModelType);
        }
    }

    private void NavView_BackRequested(NavigationView sender, NavigationViewBackRequestedEventArgs args)
        => _navigation.GoBack();

    private void OnNavigated(object? sender, Type viewModelType)
    {
        NavView.IsBackEnabled = _navigation.CanGoBack;

        // Keep the highlighted item correct after back navigation, without
        // re-entering NavigateTo — the service's guard makes the re-entry a no-op anyway.
        var match = NavView.MenuItems
            .Concat(NavView.FooterMenuItems)
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item => item.Tag is string tag &&
                                    TagToViewModel.TryGetValue(tag, out var vm) &&
                                    vm == viewModelType);

        if (match is not null && !ReferenceEquals(NavView.SelectedItem, match))
            NavView.SelectedItem = match;
    }
}
