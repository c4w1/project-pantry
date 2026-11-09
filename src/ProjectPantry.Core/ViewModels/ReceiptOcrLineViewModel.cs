using CommunityToolkit.Mvvm.ComponentModel;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.ViewModels;

/// <summary>A user-reviewable OCR line. Editing Text never changes the original receipt image.</summary>
public partial class ReceiptOcrLineViewModel : ViewModelBase
{
    public const string ReadByAiText = "Read by AI";

    public ReceiptOcrLineViewModel(int sequenceNumber, string text, decimal? confidence, ReceiptLineReading? reading = null)
    {
        SequenceNumber = sequenceNumber;
        Text = text;
        Confidence = confidence;
        Reading = reading;
    }

    public int SequenceNumber { get; }

    /// <summary>What the AI reader understood this line to be. The parser stops using it once the text is edited.</summary>
    public ReceiptLineReading? Reading { get; }

    [ObservableProperty]
    public partial string Text { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfidenceText))]
    [NotifyPropertyChangedFor(nameof(IsLowConfidence))]
    public partial decimal? Confidence { get; set; }

    /// <summary>The AI reader gives no confidence, which isn't a reason to doubt its lines: its prices are checked against the subtotal.</summary>
    public bool IsLowConfidence => Reading is null && (!Confidence.HasValue || Confidence < 0.70m);

    public string ConfidenceText => Reading is not null
        ? ReadByAiText
        : Confidence is decimal confidence
            ? $"{confidence:P0} confidence"
            : "Confidence unavailable";
}
