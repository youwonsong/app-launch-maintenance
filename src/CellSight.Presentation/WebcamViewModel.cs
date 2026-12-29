using CellSight.Core.Inspection;
using CellSight.Core.Line;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace CellSight.Presentation;

/// <param name="IsMoving">The sheet is still being moved, so the picture is only shown and not judged.</param>
/// <param name="Judgement">Null when moving, and while there are too few photos to judge with.</param>
public sealed record LivePicture(GrayImage Image, bool IsMoving, Judgement? Judgement, IReadOnlyList<Finding> Findings, PixelArea? Area);

/// <summary>
/// The page for a real webcam. The camera runs all the time; when a sheet lies still it is judged once, and
/// that picture stays until something moves. Good and defective pictures can be saved with the product.
/// </summary>
public sealed partial class WebcamViewModel(ProductsViewModel products, Func<int, IWebcam> openCamera, ILogger log)
    : ObservableObject, IDisposable
{
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    private CancellationTokenSource? _stop;
    private Task _running = Task.CompletedTask;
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

    public ProductsViewModel Products { get; } = products;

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
        GrayImage? inspected = null;
        ProductInspector? usedInspector = null;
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
            var inspector = Products.Inspector;
            if (_inspectionRequested || state == SheetState.JustStopped)
            {
                _inspectionRequested = false;
                inspected = image;
                pictures.Report(Inspect(image, usedInspector = inspector));
            }
            else if (state == SheetState.Moving)
            {
                inspected = null;
                pictures.Report(new LivePicture(image, IsMoving: true, null, [], inspector?.Parameters.AreaIn(image)));
            }
            else if (inspected is not null && inspector != usedInspector)
                pictures.Report(Inspect(inspected, usedInspector = inspector)); // a parameter has changed
            await Task.Delay(Pause, stop);
        }
    }

    private static LivePicture Inspect(GrayImage image, ProductInspector? inspector)
    {
        var judgement = inspector?.Judge(image);
        return new LivePicture(image, false, judgement, judgement is null ? [] : inspector!.Findings(judgement),
            inspector?.Parameters.AreaIn(image));
    }

    private void Show(LivePicture picture)
    {
        if (!IsRunning)
            return; // a last picture that arrived after the camera stopped
        Latest = picture;
        var judgement = picture.Judgement;
        IsRejected = judgement?.Verdict == Verdict.Reject;
        NeedsCameraCheck = picture.IsMoving || judgement is null or { Verdict: Verdict.CheckCamera };
        Findings = picture.Findings;
        VerdictText = picture.IsMoving ? "… MOVING" : ProductsViewModel.Verdict(judgement);
        DetailText = picture.IsMoving
            ? "Hold the sheet still. It is inspected when it stops."
            : ProductsViewModel.Detail(judgement, picture.Findings);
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

    private void Save(bool defective)
    {
        if (Products.Add(Latest!.Image, defective, SaveAsTest))
            _saved = Latest.Image;
        NotifySaveCommands();
    }

    [RelayCommand]
    private void RemoveLast()
    {
        if (Products.RemoveLast())
            _saved = null; // so that it can be saved again under the right label
        NotifySaveCommands();
    }

    private void NotifySaveCommands()
    {
        SaveGoodCommand.NotifyCanExecuteChanged();
        SaveDefectCommand.NotifyCanExecuteChanged();
    }

    public async Task StopAsync()
    {
        _stop?.Cancel();
        await _running;
    }

    public void Dispose() => _stop?.Cancel();
}
