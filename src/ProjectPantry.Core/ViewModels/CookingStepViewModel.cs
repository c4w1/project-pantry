using CommunityToolkit.Mvvm.ComponentModel;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// One instruction in the step rail. Observable because <see cref="IsCurrent"/> changes as the
/// cursor moves; the text itself never changes during a session.
/// </summary>
public partial class CookingStepViewModel : ObservableObject
{
    public CookingStepViewModel(RecipeStep step, int ordinal, int total)
    {
        Number = step.Number;
        Text = step.Text;
        Ordinal = ordinal;
        Total = total;
    }

    /// <summary>The contract step number. Positive and unique, but not guaranteed contiguous.</summary>
    public int Number { get; }

    /// <summary>One-based position in render order. This is what the user is shown.</summary>
    public int Ordinal { get; }

    public int Total { get; }

    public string Text { get; }

    public string Label => $"Step {Ordinal}";

    public string PositionText => $"Step {Ordinal} of {Total}";

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}