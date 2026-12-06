using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Cooking;
using ProjectPantry.Core.Services;
using System.ComponentModel;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// COOK-02. Presents the in-flight cooking session in a focused, readable form.
///
/// This view model owns no session state. The session and the step cursor live on the singleton
/// <see cref="ICookingSessionStore"/>, because view models are transient and navigating away and
/// back must not restart the recipe at step 1.
/// </summary>
public partial class CookingModeViewModel : ViewModelBase, INavigationAware, IDisposable
{
    /// <summary>Comfortable reading distance for a phone-propped-on-the-counter equivalent.</summary>
    private const double NormalStepFontSize = 20d;
    private const double LargeStepFontSize = 32d;

    private readonly ICookingSessionStore _sessions;
    private readonly ICookingNavigator _navigator;
    private readonly IScreenAwakeService _screen;
    private readonly ILogger<CookingModeViewModel> _logger;

    private IDisposable? _awake;
    private bool _attached;
    private bool _disposed;

    public CookingModeViewModel(
        ICookingSessionStore sessions,
        ICookingNavigator navigator,
        IScreenAwakeService screen,
        FinishCookingViewModel finish,
        ILogger<CookingModeViewModel> logger)
    {
        _sessions = sessions;
        _navigator = navigator;
        _screen = screen;
        Finish = finish;
        _logger = logger;
    }

    /// <summary>
    /// Raised when the user has finished with this screen. The page handles it with
    /// <c>Frame.GoBack()</c> — going back is a <c>Frame</c> operation and <c>Frame</c> is a
    /// <c>Microsoft.UI.*</c> type, so it stays out of Core.
    /// </summary>
    public event EventHandler? ExitRequested;
    /// <summary>
    /// Raised when the finish-cooking dialog should open. The page shows it, because a
    /// <c>ContentDialog</c> needs a <c>XamlRoot</c> and that is a <c>Microsoft.UI.*</c> type.
    /// </summary>
    public event EventHandler? FinishDialogRequested;

    // ---- session ---------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSession))]
    [NotifyPropertyChangedFor(nameof(RecipeTitle))]
    [NotifyPropertyChangedFor(nameof(ServingsText))]
    [NotifyPropertyChangedFor(nameof(HasSteps))]
    [NotifyPropertyChangedFor(nameof(IngredientCountText))]
    [NotifyCanExecuteChangedFor(nameof(FinishCookingCommand))]
    public partial CookingSessionRequest? Session { get; private set; }

    public bool HasSession => Session is not null;

    /// <summary>True once loading has run and found nothing. Drives the "no session" state.</summary>
    [ObservableProperty]
    public partial bool IsSessionMissing { get; private set; }

    public string RecipeTitle => Session?.RecipeTitle ?? string.Empty;

    /// <summary>
    /// Read-only in COOK-02. COOK-05 replaces this with a bounded number box; until then the
    /// session's own servings are shown so the quantities on screen are never ambiguous.
    /// </summary>
    public string ServingsText => Session is { } s ? $"Serves {s.BaseServings}" : string.Empty;

    public string IngredientCountText => Session is { } s
        ? s.Ingredients.Count == 1 ? "1 ingredient" : $"{s.Ingredients.Count} ingredients"
        : string.Empty;

    // ---- steps -----------------------------------------------------------------------------

    public ObservableCollection<CookingStepViewModel> Steps { get; } = [];

    public bool HasSteps => Steps.Count > 0;

    /// <summary>
    /// The contract number of the step being shown, mirrored from the store. COOK-02 only reads
    /// it; COOK-03 adds the commands that move it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepPositionText))]
    [NotifyPropertyChangedFor(nameof(StepProgress))]
    public partial int CurrentStepNumber { get; private set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentStepText))]
    [NotifyPropertyChangedFor(nameof(StepPositionText))]
    [NotifyPropertyChangedFor(nameof(StepProgress))]
    [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    [NotifyCanExecuteChangedFor(nameof(PreviousStepCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextStepCommand))]
    public partial CookingStepViewModel? CurrentStep { get; private set; }

    public string CurrentStepText => CurrentStep?.Text ?? string.Empty;

    public string StepPositionText => CurrentStep?.PositionText ?? string.Empty;

    /// <summary>0…1, for the progress bar. 0 when there are no steps.</summary>
    public double StepProgress =>
        CurrentStep is { Total: > 0 } step ? (double)step.Ordinal / step.Total : 0d;

    // ---- ingredient checklist (COOK-04) ----------------------------------------------------

    public ObservableCollection<CookingIngredientItemViewModel> Ingredients { get; } = [];

    public bool HasIngredients => Ingredients.Count > 0;

    public int CheckedIngredientCount => Ingredients.Count(i => i.IsChecked);

    public string IngredientProgressText => $"Ingredients: {CheckedIngredientCount} of {Ingredients.Count} checked";

    /// <summary>The "what did you use?" dialog. Owned here because Core can't resolve it from the container.</summary>
    public FinishCookingViewModel Finish { get; }

    private void BuildIngredients()
    {
        foreach (var old in Ingredients)
        {
            old.PropertyChanged -= OnIngredientPropertyChanged;
        }

        Ingredients.Clear();

        if (Session is { } session)
        {
            foreach (var requirement in session.Ingredients.OrderBy(r => r.SequenceNumber))
            {
                var item = new CookingIngredientItemViewModel(
                    requirement, _sessions.IsIngredientChecked(requirement.SequenceNumber));

                item.PropertyChanged += OnIngredientPropertyChanged;
                Ingredients.Add(item);
            }
        }

        OnPropertyChanged(nameof(HasIngredients));
        OnPropertyChanged(nameof(CheckedIngredientCount));
        OnPropertyChanged(nameof(IngredientProgressText));
    }

    private void OnIngredientPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CookingIngredientItemViewModel.IsChecked)
            || sender is not CookingIngredientItemViewModel item)
        {
            return;
        }

        _sessions.SetIngredientChecked(item.SequenceNumber, item.IsChecked);
        OnPropertyChanged(nameof(CheckedIngredientCount));
        OnPropertyChanged(nameof(IngredientProgressText));
    }

    public bool CanGoPrevious => CurrentStep is { Ordinal: > 1 };

    public bool CanGoNext => CurrentStep is { } step && step.Ordinal < step.Total;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void NextStep() => MoveBy(+1);

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void PreviousStep() => MoveBy(-1);

    private void MoveBy(int delta)
    {
        if (CurrentStep is not { } current)
        {
            return;
        }

        var target = current.Ordinal - 1 + delta;   // Ordinal is one-based, Steps is zero-based

        if ((uint)target >= (uint)Steps.Count)
        {
            return;
        }

        // Don't set CurrentStep here. The store raises Changed and SyncFromStore moves the highlight,
        // so there is one path, and the position survives navigating away and back.
        _sessions.UpdateStep(Steps[target].Number);
    }

    // ---- readability -----------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepFontSize))]
    [NotifyPropertyChangedFor(nameof(TextSizeToggleLabel))]
    public partial bool IsLargeText { get; set; }

    public double StepFontSize => IsLargeText ? LargeStepFontSize : NormalStepFontSize;

    public string TextSizeToggleLabel => IsLargeText ? "Smaller text" : "Larger text";

    [RelayCommand]
    private void ToggleTextSize() => IsLargeText = !IsLargeText;

    // ---- stop / finish ---------------------------------------------------------------------

    /// <summary>
    /// True while the "stop cooking?" prompt is up. Leaving is free; *discarding* the session is
    /// the destructive act, so only that one asks.
    /// </summary>
    [ObservableProperty]
    public partial bool IsConfirmingStop { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; private set; } = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    /// <summary>Leaves the screen with the session intact, so coming back resumes it.</summary>
    [RelayCommand]
    private void Exit()
    {
        IsConfirmingStop = false;
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void RequestStop() => IsConfirmingStop = true;

    [RelayCommand]
    private void CancelStop() => IsConfirmingStop = false;

    /// <summary>Discards the session. Nothing is deducted — no write has happened at this point.</summary>
    [RelayCommand]
    private void ConfirmStop()
    {
        IsConfirmingStop = false;

        if (Session is { } session)
        {
            _logger.LogInformation(
                "Cooking session {SessionId} discarded from cooking mode without applying",
                session.SessionId);
        }

        _sessions.Clear();
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Reachable from any step, not just the last one — the user may well have cooked the last
    /// three steps from memory. Opens the confirmation dialog; nothing is written until it is confirmed.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanFinishCooking))]
    private void FinishCooking()
    {
        if (Session is not { } session)
        {
            return;
        }

        ErrorMessage = string.Empty;

        Finish.Prepare(session);
        FinishDialogRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Called by the page after the dialog closed with the pantry updated. The session is cleared only
    /// now, so the cooking screen never flips to "no recipe" underneath an open dialog.
    /// </summary>
    public void CompleteFinishing()
    {
        _sessions.Clear();
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool CanFinishCooking() => Session is not null;

    // ---- lifecycle -------------------------------------------------------------------------

    public void OnNavigatedTo(object? parameter)
    {
        // The parameter is a key, not the session: the store owns the object so that Back and
        // forward restore the step position instead of rebuilding a fresh view model's state.
        var session = parameter switch
        {
            Guid sessionId when sessionId != Guid.Empty => _sessions.Get(sessionId),
            _ => _sessions.Current,
        };

        Load(session);
    }

    private void Load(CookingSessionRequest? session)
    {
        Attach();

        Session = session;
        IsSessionMissing = session is null;
        ErrorMessage = string.Empty;
        IsConfirmingStop = false;

        BuildSteps();
        BuildIngredients();
        SyncFromStore();

        if (session is null)
        {
            _logger.LogWarning("Cooking mode opened with no active session");
            Release();
            return;
        }

        _logger.LogDebug(
            "Cooking mode showing session {SessionId} ({StepCount} steps)",
            session.SessionId, session.Steps.Count);

        KeepScreenAwake();
    }

    private void BuildSteps()
    {
        Steps.Clear();

        if (Session is not { } session)
        {
            CurrentStep = null;
            OnPropertyChanged(nameof(HasSteps));
            return;
        }

        var ordered = session.OrderedSteps;

        for (var i = 0; i < ordered.Count; i++)
        {
            Steps.Add(new CookingStepViewModel(ordered[i], i + 1, ordered.Count));
        }

        OnPropertyChanged(nameof(HasSteps));
    }

    /// <summary>
    /// Pulls the cursor from the store. COOK-03's <c>Next</c>/<c>Previous</c>/<c>GoToStep</c> call
    /// <c>_sessions.UpdateStep</c> and then let the <c>Changed</c> event land back here, so there is
    /// exactly one path that moves the highlight.
    /// </summary>
    private void SyncFromStore()
    {
        CurrentStepNumber = _sessions.CurrentStepNumber;

        var current = Steps.FirstOrDefault(s => s.Number == CurrentStepNumber) ?? Steps.FirstOrDefault();

        foreach (var step in Steps)
        {
            step.IsCurrent = ReferenceEquals(step, current);
        }

        CurrentStep = current;
    }

    private void Attach()
    {
        if (_attached)
        {
            return;
        }

        _sessions.Changed += OnSessionStoreChanged;
        _attached = true;
    }

    private void OnSessionStoreChanged(object? sender, EventArgs e)
    {
        // Every mutation reaches the store from the UI thread in this app, so no marshalling is
        // needed here. If a background caller is ever added, it marshals — not this handler.
        var current = Session is { } session ? _sessions.Get(session.SessionId) : _sessions.Current;

        if (current is null)
        {
            Session = null;
            IsSessionMissing = true;
            BuildSteps();
            BuildIngredients();
            SyncFromStore();
            Release();
            return;
        }

        if (!ReferenceEquals(current, Session))
        {
            Session = current;
            BuildSteps();
            BuildIngredients();
        }

        SyncFromStore();
    }

    private void KeepScreenAwake()
    {
        if (_awake is not null)
        {
            return;
        }

        try
        {
            _awake = _screen.KeepAwake();
        }
        catch (Exception ex)
        {
            // A dimming screen is an annoyance; a crash in cooking mode is not acceptable.
            _logger.LogWarning(ex, "Could not keep the display awake for cooking mode");
        }
    }

    /// <summary>
    /// Called by the page from <c>OnNavigatedFrom</c>. <see cref="INavigationAware"/> has no
    /// counterpart to <see cref="OnNavigatedTo"/>, and the display request must be released when
    /// the user leaves rather than whenever the transient view model is collected.
    /// </summary>
    public void Detach()
    {
        if (_attached)
        {
            _sessions.Changed -= OnSessionStoreChanged;
            _attached = false;
        }

        Release();
    }

    private void Release()
    {
        var awake = _awake;
        _awake = null;
        awake?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();

        GC.SuppressFinalize(this);
    }
}