using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace CellSight.Presentation;

public sealed record TestSet(string Split, string Title);

/// <summary>
/// The page for studying single sheets and choosing a threshold. It knows nothing about Avalonia, so it
/// is tested without a window and could sit behind a WPF one.
/// </summary>
public sealed partial class AnalysisViewModel : ObservableObject
{
    public const double MmPerPixel = 0.05;
    public const double NominalWidthMm = 10.0;
    public const double WidthToleranceMm = 0.20;

    private readonly EvaluationReport _report;

    private AnalysisViewModel(
        Recipe recipe, IReadOnlyList<IInspector> inspectors, IReadOnlyList<SampleViewModel> samples, EvaluationReport report)
    {
        (Recipe, _report) = (recipe, report);
        Inspectors = inspectors;
        Samples = samples;
        _selectedInspector = inspectors[^1];
        TestSets = new TestSet[] { new("test", "Normal light"), new("test_shifted", "Light has drifted") }
            .Where(t => report.Inspectors[0].Splits.Any(s => s.Split == t.Split)).ToList();
        _selectedTestSet = TestSets[0];
        _selectedSample = samples[0];
        _threshold = RecommendedThreshold;
        Refresh();
    }

    public Recipe Recipe { get; }
    public IReadOnlyList<IInspector> Inspectors { get; }
    public IReadOnlyList<SampleViewModel> Samples { get; }
    public IReadOnlyList<TestSet> TestSets { get; }

    [ObservableProperty] private IInspector _selectedInspector;
    [ObservableProperty] private TestSet _selectedTestSet;
    [ObservableProperty] private SampleViewModel _selectedSample;
    [ObservableProperty] private double _threshold;
    [ObservableProperty] private bool _showHeatMap = true;

    // Derived from the selection and the threshold by Refresh().
    [ObservableProperty] private IReadOnlyList<Finding> _findings = [];
    [ObservableProperty] private OperatingCurve? _curve;
    [ObservableProperty] private string _escapeText = "";
    [ObservableProperty] private string _overkillText = "";
    [ObservableProperty] private bool _isRejected;
    [ObservableProperty] private string _decisionText = "";
    [ObservableProperty] private string _scoreText = "";
    [ObservableProperty] private string _widthText = "";
    [ObservableProperty] private string _healthText = "";
    [ObservableProperty] private bool _needsCameraCheck;

    public double RecommendedThreshold => Report(SelectedInspector).Threshold;
    public double MaximumThreshold => RecommendedThreshold * 2.5;
    public ScoreMap? CurrentMap => SelectedSample.Analyses[SelectedInspector]?.Map;
    public string RecommendationText =>
        $"Recommended {RecommendedThreshold:F2}: lets through at most {_report.TargetEscapeRate:P0} of defects on the validation set";

    /// <summary>Loads and analyses every sample off the calling thread.</summary>
    public static Task<AnalysisViewModel> CreateAsync(
        Recipe recipe, IReadOnlyList<IInspector> inspectors, string samplesFolder, EvaluationReport report,
        ILogger log) => Task.Run(() =>
    {
        var samples = LabelledDataset.Load(samplesFolder).Select(item => Analyze(item, recipe, inspectors, log)).ToList();
        return new AnalysisViewModel(recipe, inspectors, samples, report);
    });

    private static SampleViewModel Analyze(LabelledImage item, Recipe recipe, IReadOnlyList<IInspector> inspectors, ILogger log)
    {
        var image = GrayImage.Load(item.Path);
        CoatingWidth? width = null;
        if (recipe.Rules.HasFoilEdges)
        {
            try
            {
                width = CoatingLocator.Locate(image).Width;
            }
            catch (InspectionException e)
            {
                log.Warning(e, "Coating width not measurable in {File}", item.FileName);
            }
        }

        var sample = new SampleViewModel(item, image) { Width = width, Health = ImageHealthCheck.Measure(image, recipe.Health) };
        foreach (var inspector in inspectors)
        {
            try
            {
                sample.Analyses[inspector] = inspector.Analyze(image);
            }
            catch (InspectionException e)
            {
                log.Warning(e, "{Inspector} could not inspect {File}", inspector.Name, item.FileName);
                sample.Analyses[inspector] = null;
            }
        }
        return sample;
    }

    [RelayCommand]
    private void UseRecommendedThreshold() => Threshold = RecommendedThreshold;

    partial void OnSelectedInspectorChanged(IInspector value)
    {
        // The two inspectors score on different scales, so a threshold never carries over.
        OnPropertyChanged(nameof(MaximumThreshold));
        OnPropertyChanged(nameof(RecommendedThreshold));
        OnPropertyChanged(nameof(RecommendationText));
        Threshold = RecommendedThreshold;
        Refresh();
    }

    partial void OnSelectedTestSetChanged(TestSet value) => Refresh();
    partial void OnSelectedSampleChanged(SampleViewModel value) => Refresh();
    partial void OnThresholdChanged(double value) => Refresh();

    private void Refresh()
    {
        foreach (var sample in Samples)
            sample.Decide(SelectedInspector, Threshold);

        Curve = Report(SelectedInspector).Curve(SelectedTestSet.Split);
        var point = Curve.At(Threshold);
        EscapeText = $"{point.EscapeRate:P1}  ({point.Escapes} of {point.Defective} defective passed)";
        OverkillText = $"{point.OverkillRate:P1}  ({point.Overkill} of {point.Good} good rejected)";

        var analysis = SelectedSample.Analyses[SelectedInspector];
        IsRejected = analysis?.IsRejectedAt(Threshold) ?? true;
        NeedsCameraCheck = !SelectedSample.Health.IsTrustworthy;
        HealthText = NeedsCameraCheck ? string.Join(", ", SelectedSample.Health.Problems) : "OK";
        DecisionText = NeedsCameraCheck ? "⚠ CHECK CAMERA" : analysis is null ? "✕ CANNOT INSPECT" : IsRejected ? "✕ REJECT" : "✓ PASS";
        ScoreText = analysis is null ? "" : $"Score {analysis.Score:F2}, threshold {Threshold:F2}. Actually: {SelectedSample.Truth}";
        Findings = analysis is null ? [] : FindingExtractor.Extract(analysis.Map, Threshold);
        WidthText = SelectedSample.Width is { } width ? DescribeWidth(width.Millimetres(MmPerPixel)) : "not measurable";
        OnPropertyChanged(nameof(CurrentMap));
    }

    private static string DescribeWidth(double mm) =>
        $"{mm:F3} mm ({(Math.Abs(mm - NominalWidthMm) <= WidthToleranceMm ? "within" : "OUTSIDE")} {NominalWidthMm:F1} ± {WidthToleranceMm:F1})";

    private InspectorReport Report(IInspector inspector) => _report.Inspectors.Single(r => r.Inspector == inspector.Name);
}
