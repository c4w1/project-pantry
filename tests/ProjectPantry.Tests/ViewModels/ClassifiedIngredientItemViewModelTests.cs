using ProjectPantry.Core.Models;
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.ViewModels;

namespace ProjectPantry.Tests.ViewModels;

public sealed class ClassifiedIngredientItemViewModelTests
{
    private static readonly ReceiptIngredientEntry Cheddar = new(Guid.NewGuid(), "KRFT SHRD CHDR 8OZ",
        ReceiptIngredientStatus.Classified, "Cheddar Cheese", "Cheddar Cheese", 8m, MeasurementUnit.Ounce,
        OcrLineSequenceNumber: 1, ClassificationConfidence: 0.85m, IncludeInInventory: true);

    private static readonly ReceiptIngredientEntry Pepper = new(Guid.NewGuid(), "PEPPER",
        ReceiptIngredientStatus.Uncertain, SuggestedIngredientName: "Bell Peppers", ClassificationConfidence: 0.60m);

    private static readonly ReceiptIngredientEntry Towels = new(Guid.NewGuid(), "KS PAPER TOWEL 12RL",
        ReceiptIngredientStatus.NonFood, Quantity: 12m, Unit: MeasurementUnit.Count, ClassificationConfidence: 0.95m);

    [Fact]
    public void A_learned_line_says_so_instead_of_showing_a_match_percentage()
    {
        var learned = new ClassifiedIngredientItemViewModel(Cheddar with
        {
            MatchKind = IngredientMatchKind.Learned,
            ClassificationConfidence = 1m
        });
        var matched = new ClassifiedIngredientItemViewModel(Cheddar with { MatchKind = IngredientMatchKind.Phrase });

        Assert.Equal(ClassifiedIngredientItemViewModel.LearnedText, learned.ConfidenceText);

        var read = new ClassifiedIngredientItemViewModel(Cheddar with { MatchKind = IngredientMatchKind.AiReader, ClassificationConfidence = 1m });
        Assert.Equal("Read by AI", read.ConfidenceText);
        Assert.Equal("85% match", matched.ConfidenceText.Replace(" %", "%"));
    }

    [Fact]
    public void UnitOptions_start_with_no_unit_then_list_every_unit_with_readable_labels()
    {
        var options = new ClassifiedIngredientItemViewModel(Cheddar).UnitOptions;

        Assert.Equal(new UnitOption(null, "No unit"), options[0]);
        Assert.Equal(Enum.GetValues<MeasurementUnit>().Length + 1, options.Count);
        Assert.Equal("Fluid Ounce", options.Single(option => option.Unit == MeasurementUnit.FluidOunce).ToString());
    }

    [Fact]
    public void Quantity_and_unit_start_from_the_receipt()
    {
        var withQuantity = new ClassifiedIngredientItemViewModel(Cheddar);
        var without = new ClassifiedIngredientItemViewModel(Pepper);

        Assert.Equal(8d, withQuantity.QuantityValue);
        Assert.Equal(MeasurementUnit.Ounce, withQuantity.SelectedUnit.Unit);
        Assert.True(double.IsNaN(without.QuantityValue));
        Assert.Null(without.SelectedUnit.Unit);
        Assert.False(withQuantity.HasQuantityError);
        Assert.False(without.HasQuantityError);
        Assert.Same(withQuantity.UnitOptions.Single(option => option.Unit == MeasurementUnit.Ounce), withQuantity.SelectedUnit);
    }

    [Theory]
    [InlineData(2.0, null, "Enter both a quantity and a unit, or neither.")]
    [InlineData(double.NaN, MeasurementUnit.Pound, "Enter both a quantity and a unit, or neither.")]
    [InlineData(0.0, MeasurementUnit.Pound, "Quantity must be more than zero.")]
    [InlineData(-1.0, MeasurementUnit.Pound, "Quantity must be more than zero.")]
    [InlineData(double.PositiveInfinity, MeasurementUnit.Pound, "Quantity must be more than zero.")]
    [InlineData(2.5, MeasurementUnit.Pound, "")]
    [InlineData(double.NaN, null, "")]
    public void Quantity_and_unit_must_be_a_valid_pair(double quantity, MeasurementUnit? unit, string error)
    {
        var item = new ClassifiedIngredientItemViewModel(Cheddar);

        item.QuantityValue = quantity;
        item.SelectedUnit = item.UnitOptions.Single(option => option.Unit == unit);

        Assert.Equal(error, item.QuantityErrorText);
        Assert.Equal(error.Length > 0, item.HasQuantityError);
    }

    [Fact]
    public void A_cleared_unit_selection_is_treated_as_no_unit()
    {
        var item = new ClassifiedIngredientItemViewModel(Pepper);

        item.SelectedUnit = null!;   // what a ComboBox can do while its template is recycled

        Assert.False(item.HasQuantityError);
    }

    [Fact]
    public void Correcting_the_quantity_of_a_matched_line_records_a_user_correction()
    {
        var item = new ClassifiedIngredientItemViewModel(Cheddar);
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.QuantityValue = 2;
        item.SelectedUnit = item.UnitOptions.Single(option => option.Unit == MeasurementUnit.Pound);
        var entry = item.ToEntry();

        Assert.Equal("Changed by you", item.StatusText);
        Assert.Contains(nameof(item.HasQuantityError), changed);
        Assert.Equal(ReceiptIngredientStatus.UserCorrected, entry.Status);
        Assert.Equal("Cheddar Cheese", entry.IngredientName);
        Assert.Equal("Cheddar Cheese", entry.SuggestedIngredientName);
        Assert.Equal(2m, entry.Quantity);
        Assert.Equal(MeasurementUnit.Pound, entry.Unit);
        Assert.Empty(ReceiptContractValidation.ValidateIngredient(entry));
    }

    [Fact]
    public void Clearing_the_quantity_and_unit_removes_them()
    {
        var item = new ClassifiedIngredientItemViewModel(Cheddar);

        item.QuantityValue = double.NaN;
        item.SelectedUnit = item.UnitOptions[0];
        var entry = item.ToEntry();

        Assert.Null(entry.Quantity);
        Assert.Null(entry.Unit);
        Assert.Equal(ReceiptIngredientStatus.UserCorrected, entry.Status);
        Assert.Empty(ReceiptContractValidation.ValidateIngredient(entry));
    }

    [Fact]
    public void An_unchanged_matched_line_stays_classified()
    {
        var entry = new ClassifiedIngredientItemViewModel(Cheddar).ToEntry();

        Assert.Equal(Cheddar, entry);
    }

    [Fact]
    public void Adding_a_quantity_to_an_uncertain_line_still_needs_confirmation()
    {
        var item = new ClassifiedIngredientItemViewModel(Pepper);
        item.QuantityValue = 3;
        item.SelectedUnit = item.UnitOptions.Single(option => option.Unit == MeasurementUnit.Count);

        Assert.True(item.NeedsDecision);
        Assert.Equal(ReceiptIngredientStatus.Uncertain, item.ToEntry().Status);

        item.ConfirmCommand.Execute(null);
        var entry = item.ToEntry();

        Assert.Equal(ReceiptIngredientStatus.UserCorrected, entry.Status);
        Assert.Equal(3m, entry.Quantity);
        Assert.Equal(MeasurementUnit.Count, entry.Unit);
    }

    private static readonly string[] Known =
        ["Cheddar Cheese", "Sharp Cheddar", "Bell Peppers", "Black Pepper", "Red Peppers", "Pepper Jack Cheese",
         "Peppermint", "Green Peppers", "Jalapeno Peppers", "Sweet Peppers", "Ghost Peppers", "Banana Peppers", "Milk"];

    [Fact]
    public void Typing_suggests_known_names_starting_with_the_text_first()
    {
        var item = new ClassifiedIngredientItemViewModel(Pepper, Known);

        item.IngredientName = "pepp";

        Assert.Equal(ClassifiedIngredientItemViewModel.MaxNameSuggestions, item.NameSuggestions.Count);
        Assert.Equal(["Pepper Jack Cheese", "Peppermint"], item.NameSuggestions.Take(2));
        Assert.All(item.NameSuggestions, name => Assert.Contains("pepp", name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Suggestions_leave_out_the_name_already_typed_and_clear_for_empty_text()
    {
        var item = new ClassifiedIngredientItemViewModel(Cheddar, Known);

        item.IngredientName = "cheddar cheese";
        Assert.DoesNotContain("Cheddar Cheese", item.NameSuggestions);

        item.IngredientName = "chedd";
        Assert.Equal(["Cheddar Cheese", "Sharp Cheddar"], item.NameSuggestions);

        item.IngredientName = " ";
        Assert.Empty(item.NameSuggestions);
    }

    [Fact]
    public void Without_known_names_there_are_no_suggestions()
    {
        var item = new ClassifiedIngredientItemViewModel(Pepper);

        item.IngredientName = "pep";

        Assert.Empty(item.NameSuggestions);
    }

    [Fact]
    public void Picking_a_candidate_fills_the_name_and_the_choices_hide_once_decided()
    {
        var item = new ClassifiedIngredientItemViewModel(Pepper, Known, ["Bell Peppers", "Black Pepper", "black pepper", " "]);

        Assert.Equal(["Bell Peppers", "Black Pepper"], item.Candidates.Select(candidate => candidate.Name));
        Assert.True(item.ShowCandidates);

        item.Candidates[1].PickCommand.Execute(null);
        Assert.Equal("Black Pepper", item.IngredientName);
        Assert.True(item.NeedsDecision);   // picking is a correction, not yet a confirmation

        item.ConfirmCommand.Execute(null);
        Assert.False(item.ShowCandidates);
        Assert.Equal("Black Pepper", item.ToEntry().IngredientName);
    }

    [Fact]
    public void Lines_without_candidates_show_no_choices()
    {
        Assert.False(new ClassifiedIngredientItemViewModel(Pepper, Known).ShowCandidates);
    }

    [Fact]
    public void Non_food_lines_offer_this_is_food_and_nothing_else_does()
    {
        Assert.True(new ClassifiedIngredientItemViewModel(Towels).CanMarkAsFood);
        Assert.False(new ClassifiedIngredientItemViewModel(Cheddar).CanMarkAsFood);
        Assert.False(new ClassifiedIngredientItemViewModel(Pepper).CanMarkAsFood);
    }

    [Fact]
    public void Marking_a_non_food_line_as_food_makes_it_editable_and_requires_a_decision()
    {
        var item = new ClassifiedIngredientItemViewModel(Towels);

        item.MarkAsFoodCommand.Execute(null);

        Assert.False(item.IsNonFood);
        Assert.False(item.CanMarkAsFood);
        Assert.True(item.IsNameEditable);
        Assert.True(item.NeedsDecision);
        Assert.Equal("Paper Towel", item.IngredientName);   // cleaned receipt text as a starting point
        Assert.Equal("Marked as food: check the ingredient, then confirm", item.StatusText);
    }

    [Fact]
    public void A_confirmed_food_override_becomes_a_user_correction()
    {
        var item = new ClassifiedIngredientItemViewModel(Towels with { ReceiptDescription = "KS SEAWEED SNACK 12CT" });
        item.MarkAsFoodCommand.Execute(null);
        item.IngredientName = "Seaweed Snacks";

        item.ConfirmCommand.Execute(null);
        var entry = item.ToEntry();

        Assert.Equal(ReceiptIngredientStatus.UserCorrected, entry.Status);
        Assert.Equal("Seaweed Snacks", entry.IngredientName);
        Assert.True(entry.IncludeInInventory);
        Assert.Equal(12m, entry.Quantity);
        Assert.Empty(ReceiptContractValidation.ValidateIngredient(entry));
    }

    [Fact]
    public void Excluding_a_food_override_keeps_the_line_non_food()
    {
        var item = new ClassifiedIngredientItemViewModel(Towels);
        item.MarkAsFoodCommand.Execute(null);

        item.ExcludeCommand.Execute(null);
        var entry = item.ToEntry();

        Assert.False(item.NeedsDecision);
        Assert.Equal(ReceiptIngredientStatus.NonFood, entry.Status);
        Assert.Null(entry.IngredientName);
        Assert.False(entry.IncludeInInventory);
        Assert.Empty(ReceiptContractValidation.ValidateIngredient(entry));
    }

    [Fact]
    public void Marking_as_food_does_nothing_for_food_lines()
    {
        var item = new ClassifiedIngredientItemViewModel(Cheddar);

        item.MarkAsFoodCommand.Execute(null);

        Assert.False(item.IsMarkedAsFood);
        Assert.False(item.NeedsDecision);
    }

    [Fact]
    public void Correcting_the_quantity_of_a_non_food_line_keeps_it_non_food()
    {
        var item = new ClassifiedIngredientItemViewModel(Towels);
        item.QuantityValue = 6;

        var entry = item.ToEntry();

        Assert.Equal(ReceiptIngredientStatus.NonFood, entry.Status);
        Assert.Equal(6m, entry.Quantity);
        Assert.False(entry.IncludeInInventory);
        Assert.Empty(ReceiptContractValidation.ValidateIngredient(entry));
    }
}
