using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.Services;

public sealed class CookingSessionStore : ICookingSessionStore
{
    /// <summary>
    /// How many applied session ids are remembered in memory. This is only COOK-09's cheap first
    /// layer — the ledger row is the durable guarantee — so a small bound is correct.
    /// </summary>
    private const int AppliedHistoryLimit = 32;

    private readonly object _gate = new();
    private readonly HashSet<Guid> _applied = [];
    private readonly Queue<Guid> _appliedOrder = new();
    private readonly HashSet<int> _checkedIngredients = [];
    private readonly ILogger<CookingSessionStore> _logger;

    private CookingSessionRequest? _current;
    private int _currentStepNumber = 1;

    public CookingSessionStore(ILogger<CookingSessionStore> logger) => _logger = logger;

    public CookingSessionRequest? Current
    {
        get { lock (_gate) { return _current; } }
    }

    public int CurrentStepNumber
    {
        get { lock (_gate) { return _currentStepNumber; } }
    }

    public bool IsCurrentApplied
    {
        get
        {
            lock (_gate)
            {
                return _current is not null && _applied.Contains(_current.SessionId);
            }
        }
    }

    public event EventHandler? Changed;

    public void Start(CookingSessionRequest session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var errors = CookingContractValidation.ValidateSession(session);

        if (errors.Count > 0)
        {
            throw new ArgumentException(
                $"Invalid cooking session: {string.Join("; ", errors)}", nameof(session));
        }

        lock (_gate)
        {
            _current = session;
            _currentStepNumber = session.HasSteps ? session.OrderedSteps[0].Number : 1;
            _checkedIngredients.Clear();
        }

        _logger.LogInformation(
            "Cooking session {SessionId} started for recipe {RecipeId} ({Origin}): {IngredientCount} ingredients, {StepCount} steps",
            session.SessionId, session.RecipeId, session.Origin,
            session.Ingredients.Count, session.Steps.Count);

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public CookingSessionRequest? Get(Guid sessionId)
    {
        lock (_gate)
        {
            return _current is not null && _current.SessionId == sessionId ? _current : null;
        }
    }

    public void UpdateStep(int stepNumber)
    {
        bool changed;

        lock (_gate)
        {
            if (_current is null)
            {
                return;
            }

            var clamped = Clamp(_current, stepNumber);
            changed = clamped != _currentStepNumber;
            _currentStepNumber = clamped;
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsIngredientChecked(int sequenceNumber)
    {
        lock (_gate)
        {
            return _checkedIngredients.Contains(sequenceNumber);
        }
    }

    public void SetIngredientChecked(int sequenceNumber, bool isChecked)
    {
        lock (_gate)
        {
            // Ignore numbers that aren't in the current session, so the set can't collect stray entries.
            if (_current is null || !_current.Ingredients.Any(i => i.SequenceNumber == sequenceNumber))
            {
                return;
            }

            if (isChecked)
            {
                _checkedIngredients.Add(sequenceNumber);
            }
            else
            {
                _checkedIngredients.Remove(sequenceNumber);
            }
        }
    }

    public void MarkApplied(Guid sessionId)
    {
        if (sessionId == Guid.Empty)
        {
            return;
        }

        lock (_gate)
        {
            if (!_applied.Add(sessionId))
            {
                return;
            }

            _appliedOrder.Enqueue(sessionId);

            while (_appliedOrder.Count > AppliedHistoryLimit)
            {
                _applied.Remove(_appliedOrder.Dequeue());
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool WasApplied(Guid sessionId)
    {
        lock (_gate)
        {
            return _applied.Contains(sessionId);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_current is null)
            {
                return;
            }

            _current = null;
            _currentStepNumber = 1;
            _checkedIngredients.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static int Clamp(CookingSessionRequest session, int stepNumber)
    {
        if (!session.HasSteps)
        {
            return 1;
        }

        var steps = session.OrderedSteps;

        // Clamp to a real step number rather than an index: step numbers are positive and unique
        // but not guaranteed contiguous.
        return steps.Any(s => s.Number == stepNumber)
            ? stepNumber
            : stepNumber < steps[0].Number
                ? steps[0].Number
                : steps[^1].Number;
    }
}