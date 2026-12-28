using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace CellSight.Presentation;

/// <param name="IsMoving">The sheet is still being moved, so the picture is only shown and not judged.</param>
/// <param name="Judgement">Null when moving, and while there are too few photos to judge with.</param>
public sealed record LivePicture(GrayImage Image, bool IsMoving, Judgement? Judgement, double Threshold);

/// <summary>
/// The page for a real webcam. The camera runs all the time; when a sheet lies still it is judged once, and
/// that picture stays until something moves. Good and defective pictures can be saved to teach the threshold.
/// </summary>
public sealed partial class WebcamViewModel(TaughtPhotos photos, Func<int, IWebcam> openCamera, ILogger log)
    : ObservableObject, IDisposable
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    private CancellationTokenSource? _stop;
    private Task _running = Task.CompletedTask;
    private volatile Teaching? _teaching = photos.Teaching;
    private volatile bool _lockRequested;
    private volatile bool _inspectionRequested;
    private GrayImage? _saved;

    public IReadOnlyList<int> CameraNumbers { get; } = [0, 1, 2, 3];

    [ObservableProperty] private int _cameraNumber;
    [ObservableProperty] private bool _saveAsTest;
    [ObservableProperty] private string _status = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LockCommand), nameof(InspectNowCommand))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveGoodCommand), nameof(SaveDefectCommand))]
    private LivePicture? _latest;

    [ObservableProperty] private IReadOnlyList<Finding> _findings = [];
    [ObservableProperty] private string _verdictText = "Camera is off";
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private bool _isRejected;
    [ObservableProperty] private bool _needsCameraCheck = true; // only a pass may look green

    // A picture can be saved once; two copies of the same photo would teach nothing.
    private bool CanSave => Latest is { IsMoving: false } && Latest.Image != _saved;

    public string TeachingText => Describe(test: false);
    public string TestText => Describe(test: true);

    [RelayCommand]
    private async Task ToggleCamera()
    {
        if (IsRunning)
        {
            await StopAsync();
            return;
        }
        (Status, _lockRequested, _inspectionRequested, IsRunning) = ("", false, false, true);
        _stop = new CancellationTokenSource();
        _running = RunAsync(CameraNumber, _stop.Token);
    }

    private async Task RunAsync(int number, CancellationToken stop)
    {
        // The camera is read on a background task; properties may only change on the caller's thread.
        var pictures = new Progress<LivePicture>(Show);
        var locks = new Progress<LockResult>(Show);
        try
        {
            await Task.Run(() => WatchAsync(number, pictures, locks, stop), stop);
        }
        catch (OperationCanceledException)
        {
            // The normal way to stop.
        }
        catch (Exception e)
        {
            log.Error(e, "Webcam {Number} stopped", number);
            Status = $"⚠ {e.Message}";
        }
        finally
        {
            // An old "pass" must not stay on the screen.
            (IsRunning, Latest, Findings) = (false, null, []);
            (VerdictText, DetailText, IsRejected, NeedsCameraCheck) = ("Camera is off", "", false, true);
        }
    }

    private async Task WatchAsync(
        int number, IProgress<LivePicture> pictures, IProgress<LockResult> locks, CancellationToken stop)
    {
        using var camera = openCamera(number);
        var trigger = new StillnessTrigger();
        while (true)
        {
            // Only this task may touch the camera, so the button merely leaves a request.
            if (_lockRequested)
            {
                _lockRequested = false;
                locks.Report(camera.LockLightAndFocus());
            }
            var image = camera.Capture().Image;
            var state = trigger.Next(image);
            if (_inspectionRequested || state == SheetState.JustStopped)
            {
                _inspectionRequested = false;
                pictures.Report(Inspect(image));
            }
            else if (state == SheetState.Moving)
                pictures.Report(new LivePicture(image, IsMoving: true, null, 0));
            await Task.Delay(Pause, stop);
        }
    }

    private LivePicture Inspect(GrayImage image) => _teaching is { } teaching
        ? new LivePicture(image, false,
            Judgement.Of(image, teaching.Health, photos.Inspector, teaching.Threshold), teaching.Threshold)
        : new LivePicture(image, false, null, 0);

    private void Show(LivePicture picture)
    {
        if (!IsRunning)
            return; // a last picture that arrived after the camera stopped
        Latest = picture;
        var judgement = picture.Judgement;
        IsRejected = judgement?.Verdict == Verdict.Reject;
        NeedsCameraCheck = picture.IsMoving || judgement is null or { Verdict: Verdict.CheckCamera };
        Findings = IsRejected && judgement?.Analysis is { } analysis
            ? FindingExtractor.Extract(analysis.Map, picture.Threshold)
            : [];
        VerdictText = judgement?.Verdict switch
        {
            null when picture.IsMoving => "… MOVING",
            null => "NOT TAUGHT YET",
            Verdict.Pass => "✓ PASS",
            Verdict.Reject => "✕ REJECT",
            _ => "⚠ CHECK CAMERA",
        };
        DetailText = judgement switch
        {
            null when picture.IsMoving => "Hold the sheet still. It is inspected when it stops.",
            null => $"Save at least {TaughtPhotos.MinimumPerKind} good and {TaughtPhotos.MinimumPerKind} defective teaching photos.",
            { Analysis: { } a } => $"Score {a.Score:F2}, threshold {picture.Threshold:F2}",
            _ => string.Join(", ", judgement.Health.Problems),
        };
    }

    private void Show(LockResult result) => Status =
        (result.Light ? "Light is locked. " : "⚠ This camera does not let the program lock its light. ")
        + (result.Focus ? "Focus is locked." : "Focus cannot be locked, which is fine if the camera has no autofocus.");

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Lock() => _lockRequested = true;

    /// <summary>For a light that flickers so much that the picture never counts as still.</summary>
    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void InspectNow() => _inspectionRequested = true;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void SaveGood() => Save(defective: false);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void SaveDefect() => Save(defective: true);

    private void Save(bool defective) => ChangePhotos(() =>
    {
        photos.Add(Latest!.Image, defective, SaveAsTest);
        _saved = Latest.Image;
    });

    [RelayCommand(CanExecute = nameof(CanRemoveLast))]
    private void RemoveLast() => ChangePhotos(() =>
    {
        photos.RemoveLast();
        _saved = null; // so that it can be saved again under the right label
    });

    private bool CanRemoveLast => photos.CanRemoveLast;

    private void ChangePhotos(Action change)
    {
        try
        {
            change();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Error(e, "The webcam photos could not be changed");
            Status = $"⚠ {e.Message}";
        }
        _teaching = photos.Teaching;
        OnPropertyChanged(nameof(TeachingText));
        OnPropertyChanged(nameof(TestText));
        RemoveLastCommand.NotifyCanExecuteChanged();
        SaveGoodCommand.NotifyCanExecuteChanged();
        SaveDefectCommand.NotifyCanExecuteChanged();
    }

    private string Describe(bool test)
    {
        var text = $"{photos.Count(test, defective: false)} good, {photos.Count(test, defective: true)} defective";
        return photos.Errors(test) is { } errors
            ? $"{text}\n{errors.Escapes} of {errors.Defective} defective would pass\n{errors.Overkill} of {errors.Good} good would be rejected"
            : text;
    }

    public async Task StopAsync()
    {
        _stop?.Cancel();
        await _running;
    }

    public void Dispose() => _stop?.Cancel();
}
