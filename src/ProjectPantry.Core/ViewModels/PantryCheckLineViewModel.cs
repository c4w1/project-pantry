using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.ViewModels;

/// <summary>One "Is this the same item?" suggestion, with its yes and no buttons.</summary>
public sealed class PantryFuzzyChoiceViewModel
{
    public PantryFuzzyChoiceViewModel(PantryMatchChoice choice, Action<PantryMatchChoice, bool> onDecision)
    {
        Choice = choice;
        ConfirmLabel = $"Yes, use {choice.PantryName}";
        RejectLabel = "No, different item";
        ConfirmCommand = new RelayCommand(() => onDecision(choice, true));
        RejectCommand = new RelayCommand(() => onDecision(choice, false));
    }

    public PantryMatchChoice Choice { get; }

    public string ConfirmLabel { get; }

    public string RejectLabel { get; }

    public IRelayCommand ConfirmCommand { get; }

    public IRelayCommand RejectCommand { get; }
}

/// <summary>Display state for one row of the pantry check. Immutable: the list is rebuilt on every check.</summary>
public sealed class PantryCheckLineViewModel
{
    public PantryCheckLineViewModel(PantryCheckLine line, Action<PantryMatchChoice, bool> onDecision)
    {
        Line = line;
        Title = line.NeedText.Length == 0 ? line.RecipeName : $"{line.NeedText} {line.RecipeName}";
        StatusText = $"{Glyph(line.Status)} {line.Summary}";
        DetailText = line.Detail;
        IsShortage = line.IsShortage;
        NeedsAttention = line.IsShortage || line.IsNotice;
        Choices = line.Candidates
            .Select(candidate => new PantryFuzzyChoiceViewModel(new PantryMatchChoice(line.RecipeName, candidate), onDecision))
            .ToList();
    }

    public PantryCheckLine Line { get; }

    /// <summary>"3 Eggs", "250 g Flour", or just "Salt" when there is no amount.</summary>
    public string Title { get; }

    /// <summary>Short verdict with a leading symbol, e.g. "⚠ Short by 1".</summary>
    public string StatusText { get; }

    public string DetailText { get; }

    public bool IsShortage { get; }

    public bool NeedsAttention { get; }

    public IReadOnlyList<PantryFuzzyChoiceViewModel> Choices { get; }

    public bool HasChoices => Choices.Count > 0;

    private static string Glyph(PantryLineStatus status) => status switch
    {
        PantryLineStatus.Enough => "✓",
        PantryLineStatus.Short => "⚠",
        PantryLineStatus.NotInPantry => "✗",
        PantryLineStatus.NeedsConfirmation => "?",
        PantryLineStatus.CannotCompare => "≠",
        _ => "•",
    };
}
