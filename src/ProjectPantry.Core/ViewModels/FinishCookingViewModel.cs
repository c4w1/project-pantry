using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Cooking;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// COOK-08. Backs the "what did you use?" dialog opened by Finish cooking. It builds one
/// <see cref="ConsumptionLineViewModel"/> per ingredient that has an amount, and on confirm sends
/// what the user left ticked to <see cref="ICookingConsumptionService"/>.
///
/// Leaving the screen is not its job: <see cref="ApplyAsync"/> only reports whether the pantry was
/// updated, and <see cref="CookingModeViewModel"/> clears the session and exits once the dialog has closed.
/// </summary>
public partial class FinishCookingViewModel : ViewModelBase
{
    private readonly ICookingConsumptionService _consumption;
    private readonly ICookingSessionStore _sessions;
    private readonly ILogger<FinishCookingViewModel> _logger;

    private CookingSessionRequest? _session;

    public FinishCookingViewModel(
        ICookingConsumptionService consumption,
        ICookingSessionStore sessions,
        ILogger<FinishCookingViewModel> logger)
    {
        _consumption = consumption;
        _sessions = sessions;
        _logger = logger;
    }

    public ObservableCollection<ConsumptionLineViewModel> Lines { get; } = [];

    public bool HasLines => Lines.Count > 0;

    [ObservableProperty]
    public partial string RecipeTitle { get; private set; } = string.Empty;

    /// <summary>Mentions ingredients with no set amount ("salt, to taste"), which are never deducted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoAmountNote))]
    public partial string NoAmountNote { get; private set; } = string.Empty;

    public bool HasNoAmountNote => !string.IsNullOrEmpty(NoAmountNote);

    /// <summary>True while the pantry is being updated, so a second click can't start a second apply.</summary>
    [ObservableProperty]
    public partial bool IsApplying { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; private set; } = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    /// <summary>Rebuilds the dialog's rows from the session. Call it each time the dialog is about to open.</summary>
    public void Prepare(CookingSessionRequest session)
    {
        ArgumentNullException.ThrowIfNull(session);

        _session = session;
        RecipeTitle = session.RecipeTitle;
        ErrorMessage = string.Empty;

        Lines.Clear();

        foreach (var requirement in session.Ingredients.OrderBy(r => r.SequenceNumber))
        {
            if (requirement.HasQuantity)
            {
                Lines.Add(new ConsumptionLineViewModel(requirement));
            }
        }

        var withoutAmount = session.Ingredients.Count(r => !r.HasQuantity);

        NoAmountNote = withoutAmount switch
        {
            0 => string.Empty,
            1 => "1 ingredient has no set amount and won't change your pantry.",
            _ => $"{withoutAmount} ingredients have no set amount and won't change your pantry."
        };

        OnPropertyChanged(nameof(HasLines));
    }

    /// <summary>
    /// Deducts what is ticked. Returns true when the session is now applied, including "nothing to
    /// deduct" and "already applied". Returns false, with <see cref="ErrorMessage"/> set, when the
    /// dialog should stay open.
    /// </summary>
    public async Task<bool> ApplyAsync(CancellationToken cancellationToken = default)
    {
        if (_session is not { } session || IsApplying)
        {
            return false;
        }

        IsApplying = true;
        ErrorMessage = string.Empty;

        try
        {
            var entries = Lines
                .Where(l => l.EffectiveQuantity >= CookingDefaults.MinimumDeductibleQuantity)
                .Select(l => new ConsumptionEntry(l.SequenceNumber, l.IngredientName, l.Unit, l.EffectiveQuantity))
                .ToList();

            var confirmation = new CookingConsumptionConfirmation(
                session.SessionId, session.RecipeId, entries, DateTimeOffset.UtcNow);

            var result = await _consumption.ApplyAsync(confirmation, cancellationToken);

            switch (result.Status)
            {
                case CookingConsumptionStatus.Applied:
                case CookingConsumptionStatus.AlreadyApplied:
                case CookingConsumptionStatus.NothingToApply:
                    _sessions.MarkApplied(session.SessionId);
                    return true;

                case CookingConsumptionStatus.IdempotencyConflict:
                    ErrorMessage = "This cooking session was already saved with different amounts.";
                    return false;

                case CookingConsumptionStatus.ValidationFailed:
                    ErrorMessage = "One of those amounts doesn't look right. Please check them and try again.";
                    return false;

                default:
                    ErrorMessage = "Your pantry couldn't be updated, and nothing was changed. Please try again.";
                    return false;
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            // The service already turns storage failures into a result; this is the backstop.
            _logger.LogError(ex, "Finishing cooking session {SessionId} failed unexpectedly", session.SessionId);
            ErrorMessage = "Your pantry couldn't be updated, and nothing was changed. Please try again.";
            return false;
        }
        finally
        {
            IsApplying = false;
        }
    }
}
