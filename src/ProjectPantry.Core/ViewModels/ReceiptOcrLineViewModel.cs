using CommunityToolkit.Mvvm.ComponentModel;

namespace ProjectPantry.Core.ViewModels;

/// <summary>A user-reviewable OCR line. Editing Text never changes the original receipt image.</summary>
public partial class ReceiptOcrLineViewModel : ViewModelBase
{
    public ReceiptOcrLineViewModel(int sequenceNumber, string text, decimal? confidence)
    {
        SequenceNumber = sequenceNumber;
        Text = text;
        Confidence = confidence;
    }

    public int SequenceNumber { get; }

    [ObservableProperty]
    public partial string Text { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfidenceText))]
    [NotifyPropertyChangedFor(nameof(IsLowConfidence))]
    public partial decimal? Confidence { get; set; }

    public bool IsLowConfidence => !Confidence.HasValue || Confidence < 0.70m;

    public string ConfidenceText => Confidence is decimal confidence
        ? $"{confidence:P0} confidence"
        : "Confidence unavailable";
}
