// src/ProjectPantry.App/Services/NavigationService.cs
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using ProjectPantry.Core.Services;

namespace ProjectPantry.App.Services;

/// <summary>
/// Singleton. Owns the one content Frame for the app's lifetime.
/// The Frame is private and is never exposed — feature lanes navigate through
/// INavigationService by ViewModel type, never by touching the frame directly.
/// </summary>
public sealed class NavigationService : INavigationService
{
    private readonly Dictionary<Type, Type> _viewModelToPage = new();
    private readonly Dictionary<Type, Type> _pageToViewModel = new();

    private Frame? _frame;
    private object? _currentParameter;

    public bool CanGoBack => _frame?.CanGoBack ?? false;

    public Type? CurrentViewModelType { get; private set; }

    public event EventHandler<Type>? Navigated;

    /// <summary>
    /// Called exactly once, from the shell's constructor. Not on INavigationService:
    /// Frame is a WinUI type and the interface must stay Core-clean.
    /// </summary>
    public void Initialize(Frame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (_frame is not null)
            throw new InvalidOperationException("NavigationService is already initialized.");

        _frame = frame;
        _frame.Navigated += OnFrameNavigated;
    }

    /// <summary>
    /// Maps a ViewModel to the page that hosts it. Call from ViewRegistry.RegisterViews()
    /// — one line per destination, so parallel lanes adding pages don't collide.
    /// </summary>
    public void Register<TViewModel, TPage>()
        where TViewModel : class
        where TPage : Page
    {
        _viewModelToPage[typeof(TViewModel)] = typeof(TPage);
        _pageToViewModel[typeof(TPage)] = typeof(TViewModel);
    }

    public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class
        => NavigateTo(typeof(TViewModel), parameter);

    public bool NavigateTo(Type viewModelType, object? parameter = null)
    {
        ArgumentNullException.ThrowIfNull(viewModelType);

        if (_frame is null)
            throw new InvalidOperationException("NavigationService not initialized.");

        if (!_viewModelToPage.TryGetValue(viewModelType, out var pageType))
            throw new InvalidOperationException(
                $"No page registered for {viewModelType.Name}. Add it to ViewRegistry.RegisterViews().");

        // Re-selecting the current nav item must not push a duplicate back-stack entry.
        // The parameter is part of the comparison: navigating from ingredient 4 to
        // ingredient 7 on the same detail page is a real navigation, not a no-op.
        if (_frame.Content?.GetType() == pageType && Equals(_currentParameter, parameter))
            return false;

        return _frame.Navigate(pageType, parameter);
    }

    public bool GoBack()
    {
        if (!CanGoBack)
            return false;

        _frame!.GoBack();
        return true;
    }

    private void OnFrameNavigated(object sender, NavigationEventArgs e)
    {
        // Runs for forward and back navigation alike, so the tracked parameter
        // stays correct after GoBack() restores an earlier entry.
        _currentParameter = e.Parameter;

        if (e.SourcePageType is not null &&
            _pageToViewModel.TryGetValue(e.SourcePageType, out var viewModelType))
        {
            CurrentViewModelType = viewModelType;
            Navigated?.Invoke(this, viewModelType);
        }
    }
}
