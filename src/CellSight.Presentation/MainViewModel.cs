using System.Collections.ObjectModel;
using CellSight.Core;
using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Monitoring;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace CellSight.Presentation;

public sealed record TestSet(string Split, string Title);

/// <summary>
/// State and commands of the main window. It knows nothing about Avalonia, so it is tested without a
/// window and could sit behind a WPF one.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public const double MmPerPixel = 0.05;
    public const double NominalWidthMm = 10.0;
    public const double WidthToleranceMm = 0.20;
    public const double NormalDefectRate = 0.04;
    public const double RaisedDefectRate = 0.16;
    private const int LotSize = 50;

    private readonly EvaluationReport _report;
    private readonly ResultStore _store;
    private readonly ILogger _log;
    private readonly Random _random;
    private RejectRateMonitor _monitor = NewMonitor();

    private MainViewModel(
        IReadOnlyList<IInspector> inspectors, IReadOnlyList<SampleViewModel> samples,
        EvaluationReport report, ResultStore store, ILogger log, Random random)
    {
        (_report, _store, _log, _random) = (report, store, log, random);
        Inspectors = inspectors;
        Samples = samples;
        _selectedInspector = inspectors[^1];
        _selectedTestSet = TestSets[0];
        _selectedSample = samples[0];
        _threshold = RecommendedThreshold;
        Refresh();
    }

    public IReadOnlyList<IInspector> Inspectors { get; }
    public IReadOnlyList<SampleViewModel> Samples { get; }
    public IReadOnlyList<TestSet> TestSets { get; } =
        [new("test", "Normal light"), new("test_shifted", "Light has drifted")];
    public ObservableCollection<RatePoint> Rates { get; } = [];

    [ObservableProperty] private IInspector _selectedInspector;
    [ObservableProperty] private TestSet _selectedTestSet;
    [ObservableProperty] private SampleViewModel _selectedSample;
    [ObservableProperty] private double _threshold;
    [ObservableProperty] private bool _showHeatMap = true;
    [ObservableProperty] private bool _defectRateRaised;
    [ObservableProperty] private bool _isLineRunning;
    [ObservableProperty] private string _alarmText = "";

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

    public double Baseline => _monitor.Baseline;
    public double UpperLimit => _monitor.UpperLimit;
    public double RecommendedThreshold => Report(SelectedInspector).Threshold;
    public double MaximumThreshold => RecommendedThreshold * 2.5;
    public ScoreMap? CurrentMap => SelectedSample.Analyses[SelectedInspector]?.Map;
    public string RecommendationText =>
        $"Recommended {RecommendedThreshold:F2}: lets through at most {_report.TargetEscapeRate:P0} of defects on the validation set";

    /// <summary>Loads and analyses every sample off the calling thread.</summary>
    public static Task<MainViewModel> CreateAsync(
        IReadOnlyList<IInspector> inspectors, string samplesFolder, EvaluationReport report,
        ResultStore store, ILogger log, Random? random = null) => Task.Run(() =>
    {
        var samples = LabelledDataset.Load(samplesFolder).Select(item => Analyze(item, inspectors, log)).ToList();
        return new MainViewModel(inspectors, samples, report, store, log, random ?? new Random());
    });

    private static SampleViewModel Analyze(LabelledImage item, IReadOnlyList<IInspector> inspectors, ILogger log)
    {
        var image = GrayImage.Load(item.Path);
        CoatingWidth? width = null;
        try
        {
            width = CoatingLocator.Locate(image).Width;
        }
        catch (InspectionException e)
        {
            log.Warning(e, "Coating width not measurable in {File}", item.FileName);
        }

        var sample = new SampleViewModel(item, image) { Width = width, Health = ImageHealthCheck.Measure(image) };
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

    [RelayCommand]
    private void ToggleLine() => IsLineRunning = !IsLineRunning;

    [RelayCommand]
    private void ResetLine()
    {
        IsLineRunning = false;
        DefectRateRaised = false;
        _monitor = NewMonitor();
        Rates.Clear();
        AlarmText = "";
    }

    /// <summary>Simulates one sheet passing the camera. The view calls this from its timer.</summary>
    public void InspectNextSheet()
    {
        var defective = _random.NextDouble() < (DefectRateRaised ? RaisedDefectRate : NormalDefectRate);
        var candidates = Samples.Where(s => s.Health.IsTrustworthy && s.IsDefective == defective).ToList();
        var sample = candidates[_random.Next(candidates.Count)];
        var rejected = sample.Decide(SelectedInspector, Threshold);

        _store.Add(new InspectionRecord(
            DateTimeOffset.UtcNow, sample.FileName, SelectedInspector.Name,
            sample.Analyses[SelectedInspector]?.Score ?? double.PositiveInfinity, Threshold, rejected,
            sample.Width?.Millimetres(MmPerPixel)));

        if (_monitor.Add(rejected) is not { } point)
            return;
        Rates.Add(point);
        _log.Information("Lot {Lot}: {Rejected} of {Size} rejected at threshold {Threshold}",
            point.Index + 1, point.Rejected, point.Size, Threshold);
        if (point.Alarm == RateAlarm.None)
            return;

        AlarmText = point.Alarm == RateAlarm.AboveControlLimit
            ? $"⚠ Lot {point.Index + 1}: {point.Rate:P0} rejected, above the {point.UpperLimit:P0} control limit"
            : $"⚠ Lot {point.Index + 1}: eight lots in a row above the {Baseline:P0} baseline";
        _log.Warning("Reject rate alarm {Alarm} at lot {Lot}", point.Alarm, point.Index + 1);
    }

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

    private static RejectRateMonitor NewMonitor() => new(NormalDefectRate, LotSize);
}
