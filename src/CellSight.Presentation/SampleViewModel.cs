using CellSight.Core.Data;
using CellSight.Core.Inspection;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CellSight.Presentation;

/// <summary>One sheet in the list, with the analyses already made for it.</summary>
public sealed partial class SampleViewModel(LabelledImage source, GrayImage image) : ObservableObject
{
    public LabelledImage Source { get; } = source;
    public GrayImage Image { get; } = image;
    public string FileName => Source.FileName;
    public string Truth => Source.Label.Replace('_', ' ');
    public bool IsDefective => Source.Label != Core.Evaluation.ScoredSample.GoodLabel;

    /// <summary>Null means that the inspector could not handle the image, which counts as a reject.</summary>
    public Dictionary<IInspector, Analysis?> Analyses { get; } = [];
    public CoatingWidth? Width { get; init; }
    public required ImageHealth Health { get; init; }

    [ObservableProperty] private string _verdict = "";
    [ObservableProperty] private bool _isWrong;

    public bool Decide(IInspector inspector, double threshold)
    {
        var rejected = Analyses[inspector]?.IsRejectedAt(threshold) ?? true;
        if (!Health.IsTrustworthy)
        {
            (Verdict, IsWrong) = ("Check camera", false);
            return rejected;
        }
        Verdict = (rejected, IsDefective) switch
        {
            (true, true) => "Reject",
            (false, false) => "Pass",
            (true, false) => "Overkill",
            (false, true) => "Escape",
        };
        IsWrong = rejected != IsDefective;
        return rejected;
    }
}
