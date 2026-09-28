using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// ViewModel for the main page. A small working example of the MVVM pattern:
/// a two-way bound property, a derived message, and a command whose
/// CanExecute depends on the input. Replace with real content as features land.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    public MainViewModel()
    {
        Title = "Project Pantry";
    }

    /// <summary>Bound two-way to a TextBox.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GreetCommand))]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Set by <see cref="GreetCommand"/>.</summary>
    [ObservableProperty]
    public partial string Greeting { get; set; } = string.Empty;

    /// <summary>Generates <c>GreetCommand</c> (an IRelayCommand) for a Button to bind to.</summary>
    [RelayCommand(CanExecute = nameof(CanGreet))]
    private void Greet()
    {
        Greeting = $"Welcome to your pantry, {Name.Trim()}!";
    }

    private bool CanGreet() => !string.IsNullOrWhiteSpace(Name);
}
