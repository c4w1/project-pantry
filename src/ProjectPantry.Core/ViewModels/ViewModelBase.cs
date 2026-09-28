using CommunityToolkit.Mvvm.ComponentModel;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// Base class for every ViewModel in the app.
/// Inherits <see cref="ObservableObject"/> (INotifyPropertyChanged) from CommunityToolkit.Mvvm.
/// Declare bindable state with [ObservableProperty] on a partial property and
/// actions with [RelayCommand] on a method; the toolkit generates the boilerplate.
/// </summary>
public abstract partial class ViewModelBase : ObservableObject
{
    /// <summary>Page/section title shown in the UI.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>True while the ViewModel is doing work (loading, saving, calling the AI API).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    public partial bool IsBusy { get; set; }

    /// <summary>Convenience inverse of <see cref="IsBusy"/> for enabling controls in XAML.</summary>
    public bool IsNotBusy => !IsBusy;
}
