using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Cooking;
using ProjectPantry.Core.Models.Recipes;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// The "Pantry check" panel on the recipe detail page. It only reads: it asks
/// <see cref="IPantryAvailabilityService"/> how the pantry compares with the scaled recipe and shows the
/// answer. Nothing here deducts anything from the pantry.
/// <para>
/// A failed check hides the panel and is logged; the recipe page keeps working, the same failure-tolerant
/// posture as the other optional lookups.
/// </para>
/// </summary>
public sealed partial class PantryCheckViewModel : ViewModelBase
{
    private const int DebounceMilliseconds = 250;

    private readonly IPantryAvailabilityService _availability;
    private readonly ILogger<PantryCheckViewModel> _logger;

    // Answers to "is this the same item?", kept for this visit to the page only.
    private readonly List<PantryMatchChoice> _confirmed = [];
    private readonly List<PantryMatchChoice> _rejected = [];

    private IReadOnlyList<RecipeIngredientDto> _ingredients = [];
    private int _baseServings = 1;
    private double _targetServings = 1;
    private CancellationTokenSource? _cancellation;

    public PantryCheckViewModel(IPantryAvailabilityService availability, ILogger<PantryCheckViewModel> logger)
    {
        _availability = availability;
        _logger = logger;
    }

    public ObservableCollection<PantryCheckLineViewModel> Lines { get; } = [];

    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    [ObservableProperty]
    public partial bool HasShortages { get; set; }

    [ObservableProperty]
    public partial bool HasNotices { get; set; }

    [ObservableProperty]
    public partial bool IsAllClear { get; set; }

    [ObservableProperty]
    public partial string HeadlineText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NoticeText { get; set; } = string.Empty;

    /// <summary>
    /// Re-checks the recipe. Call it when the recipe loads (<paramref name="immediate"/> true) and whenever
    /// the servings change. Rapid calls are debounced and only the latest one wins.
    /// </summary>
    public Task RefreshAsync(
        IReadOnlyList<RecipeIngredientDto> ingredients,
        int baseServings,
        double targetServings,
        bool immediate = false)
    {
        _ingredients = ingredients;
        _baseServings = baseServings;
        _targetServings = targetServings;
        return RunAsync(immediate);
    }

    private async Task RunAsync(bool immediate)
    {
        _cancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        var token = cancellation.Token;

        try
        {
            if (!immediate)
            {
                await Task.Delay(DebounceMilliseconds, token);
            }

            var scale = _baseServings > 0 ? (decimal)_targetServings / _baseServings : 1m;
            var needs = _ingredients
                .Select((ingredient, index) => RecipeNeed.FromDto(index + 1, ingredient, scale))
                .ToList();

            if (needs.Count == 0)
            {
                Clear();
                return;
            }

            var options = new PantryCheckOptions(_confirmed.ToList(), _rejected.ToList());
            var result = await _availability.CheckAsync(needs, options, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            Apply(result);
        }
        catch (OperationCanceledException)
        {
            // A newer check replaced this one.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Pantry check failed for {IngredientCount} ingredients", _ingredients.Count);
            Clear();
        }
    }

    private void Apply(PantryCheckResult result)
    {
        Lines.Clear();
        foreach (var line in result.Lines)
        {
            Lines.Add(new PantryCheckLineViewModel(line, OnDecision));
        }

        IsVisible = Lines.Count > 0;
        HasShortages = result.HasShortages;
        HasNotices = result.HasNotices;
        IsAllClear = result.IsAllClear;

        var shortages = result.ShortageCount;
        HeadlineText = shortages switch
        {
            0 => string.Empty,
            1 => "1 ingredient is missing or short",
            _ => $"{shortages} ingredients are missing or short",
        };
        SubText = shortages == 0 ? string.Empty : "Checked against your pantry. Nothing is deducted until you finish cooking.";

        NoticeText = result.NoticeCount switch
        {
            0 => string.Empty,
            1 => "1 ingredient needs a quick look below.",
            _ => $"{result.NoticeCount} ingredients need a quick look below.",
        };
    }

    private void Clear()
    {
        Lines.Clear();
        IsVisible = false;
        HasShortages = false;
        HasNotices = false;
        IsAllClear = false;
        HeadlineText = string.Empty;
        SubText = string.Empty;
        NoticeText = string.Empty;
    }

    private void OnDecision(PantryMatchChoice choice, bool accepted)
    {
        _confirmed.RemoveAll(c => Same(c, choice));
        _rejected.RemoveAll(c => Same(c, choice));
        (accepted ? _confirmed : _rejected).Add(choice);

        // RunAsync handles its own errors, so there is nothing to observe on the discarded task.
        _ = RunAsync(immediate: true);
    }

    private static bool Same(PantryMatchChoice a, PantryMatchChoice b) =>
        string.Equals(a.RecipeName, b.RecipeName, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.PantryName, b.PantryName, StringComparison.OrdinalIgnoreCase);
}
