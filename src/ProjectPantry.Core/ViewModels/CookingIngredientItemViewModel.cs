using CommunityToolkit.Mvvm.ComponentModel;
using ProjectPantry.Core.Models.Cooking;

namespace ProjectPantry.Core.ViewModels;

/// <summary>
/// COOK-04. One row of the cooking-mode ingredient checklist.
///
/// <see cref="IsChecked"/> is display state only: it records "I have this out / I've added it" while
/// cooking. It never decides what is deducted from the pantry. That is a separate choice
/// (IncludeInConsumption) made on the COOK-08 confirmation sheet.
///
/// The row is a plain view model. <see cref="CookingModeViewModel"/> listens for IsChecked changes and
/// saves them to the session store, so ticks survive leaving and returning to cooking mode.
/// </summary>
public sealed partial class CookingIngredientItemViewModel : ViewModelBase
{
    public CookingIngredientItemViewModel(RecipeIngredientRequirement requirement, bool isChecked)
    {
        ArgumentNullException.ThrowIfNull(requirement);

        SequenceNumber = requirement.SequenceNumber;
        DisplayText = requirement.DisplayText;
        IsOptional = requirement.IsOptional;
        IsChecked = isChecked;
    }

    public int SequenceNumber { get; }

    /// <summary>What the user reads. Shown verbatim, never parsed.</summary>
    public string DisplayText { get; }

    public bool IsOptional { get; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }
}