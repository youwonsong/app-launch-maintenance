using System.Collections.ObjectModel;
using CellSight.Core;
using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
using CellSight.Core.Monitoring;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace CellSight.Presentation;

/// <summary>What the operator sees of one station while the line runs.</summary>
public sealed partial class StationViewModel : ObservableObject
{
    private const int LotSize = 50;
    private const int CameraFaultsBeforeAlarm = 3;
    private const int TimesKept = 200;

    private readonly SimulatedCamera _camera;
    private readonly ResultStore _store;
    private readonly ILogger _log;
    private readonly RejectRateMonitor _monitor;
    private readonly Queue<double> _times = new();
    private int _passed, _rejected, _held, _escapes, _overkill, _diverted, _cameraFaultsInARow;

    /// <param name="expectedRejectRate">What a healthy line rejects, defects and overkill together.</param>
    public StationViewModel(string name, SimulatedCamera camera, double expectedRejectRate, ResultStore store, ILogger log)
    {
        (Name, _camera, _store, _log) = (name, camera, store, log);
        _monitor = new RejectRateMonitor(expectedRejectRate, LotSize);
    }

    public string Name { get; }
    public ObservableCollection<RatePoint> Rates { get; } = [];
    public double Baseline => _monitor.Baseline;
    public double UpperLimit => _monitor.UpperLimit;

    // Faults that the operator can switch on to see how the line reacts.
    [ObservableProperty] private bool _moreDefects;
    [ObservableProperty] private bool _dimLight;
    [ObservableProperty] private bool _cameraUnplugged;

    [ObservableProperty] private StationResult? _latest;
    [ObservableProperty] private IReadOnlyList<Finding> _findings = [];
    [ObservableProperty] private string _verdictText = "Waiting for the first sheet";
    [ObservableProperty] private bool _isRejected;
    [ObservableProperty] private bool _needsCameraCheck;
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private string _truthText = "";
    [ObservableProperty] private string _timeText = "";
    [ObservableProperty] private string _gateText = "Gate: no sheet yet";
    [ObservableProperty] private string _alarmText = "";

    partial void OnMoreDefectsChanged(bool value) => _camera.MoreDefects = value;
    partial void OnDimLightChanged(bool value) => _camera.LightIsDim = value;
    partial void OnCameraUnpluggedChanged(bool value) => _camera.Disconnected = value;

    public void Show(StationResult result)
    {
        Latest = result;
        Findings = result.Verdict == Verdict.Reject && result.Judgement?.Analysis is { } analysis
            ? FindingExtractor.Extract(analysis.Map, result.Threshold)
            : [];
        IsRejected = result.Verdict == Verdict.Reject;
        NeedsCameraCheck = result.Verdict == Verdict.CheckCamera;
        VerdictText = result.Verdict switch
        {
            Verdict.Pass => $"✓ PASS  sheet {result.Sheet}",
            Verdict.Reject => $"✕ REJECT  sheet {result.Sheet}",
            _ => $"⚠ CHECK CAMERA  sheet {result.Sheet}",
        };

        Count(result);
        Watch(result);
        _store.Add(new InspectionRecord(
            DateTimeOffset.UtcNow, Name, result.Sheet, result.Verdict, result.Judgement?.Analysis?.Score,
            result.Threshold, result.Milliseconds, result.Note));
    }

    public void Show(GateMove move)
    {
        if (move.Diverted) _diverted++;
        GateText = $"Gate: sheet {move.Sheet} {(move.Diverted ? $"diverted ({move.Reason})" : "through")}, {_diverted} diverted so far";
        if (move.Reason == "no answer")
            _log.Warning("{Station}: no verdict in time for sheet {Sheet}, diverted", Name, move.Sheet);
    }

    private void Count(StationResult result)
    {
        var defective = result.Frame?.Label != ScoredSample.GoodLabel;
        switch (result.Verdict)
        {
            case Verdict.Pass:
                _passed++;
                if (defective) _escapes++;
                break;
            case Verdict.Reject:
                _rejected++;
                if (!defective) _overkill++;
                break;
            default:
                _held++;
                break;
        }
        CountText = $"{_passed} passed, {_rejected} rejected, {_held} held for a camera check";
        TruthText = $"Against the labels: {_escapes} escapes, {_overkill} overkill";

        _times.Enqueue(result.Milliseconds);
        if (_times.Count > TimesKept) _times.Dequeue();
        TimeText = $"Verdict sent in {Statistics.Median(_times):F0} ms (median), {_times.Max():F0} ms (slowest of last {_times.Count})";
    }

    private void Watch(StationResult result)
    {
        if (result.Verdict == Verdict.CheckCamera)
        {
            // Held sheets say nothing about the product, so they stay out of the reject rate.
            if (++_cameraFaultsInARow == CameraFaultsBeforeAlarm)
                Raise($"⚠ Camera or light fault since sheet {result.Sheet - CameraFaultsBeforeAlarm + 1}: {result.Note}");
            return;
        }
        if (_cameraFaultsInARow >= CameraFaultsBeforeAlarm)
            AlarmText = "";
        _cameraFaultsInARow = 0;

        if (_monitor.Add(result.Verdict == Verdict.Reject) is not { } lot)
            return;
        Rates.Add(lot);
        if (lot.Alarm == RateAlarm.None)
            AlarmText = "";
        else
            Raise(lot.Alarm == RateAlarm.AboveControlLimit
                ? $"⚠ Lot {lot.Index + 1}: {lot.Rate:P0} rejected, above the {lot.UpperLimit:P0} control limit"
                : $"⚠ Lot {lot.Index + 1}: eight lots in a row above the {Baseline:P0} baseline");
    }

    private void Raise(string text)
    {
        AlarmText = text;
        _log.Warning("{Station}: {Alarm}", Name, text);
    }
}
