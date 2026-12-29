using System.Net;
using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace CellSight.Presentation;

/// <summary>Builds the whole program from the recipes and starts and stops the line.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    // 1502 instead of Modbus' usual 502, which needs administrator rights on Linux.
    private static readonly IPEndPoint PlcAddress = new(IPAddress.Loopback, 1502);
    private static readonly TimeSpan Cycle = TimeSpan.FromMilliseconds(250);

    private readonly ILogger _log;
    private readonly List<OnnxInspector> _networks = [];
    private readonly List<InspectionStation> _line = [];
    private CancellationTokenSource? _stop;
    private Task _running = Task.CompletedTask;

    private MainViewModel(ProductsViewModel products, ILogger log)
    {
        (Products, _log) = (products, log);
        Webcam = new WebcamViewModel(products, number => new Webcam(number), log);
    }

    public ProductsViewModel Products { get; }
    public WebcamViewModel Webcam { get; }

    public List<StationViewModel> Stations { get; } = [];
    public List<AnalysisViewModel> Analyses { get; } = [];

    [ObservableProperty] private AnalysisViewModel? _selectedAnalysis;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _lineError = "";

    /// <param name="assets">Holds models/ and data/, laid out as in the repository.</param>
    /// <param name="products">Folder for the user's products and photos. Created when it is missing.</param>
    public static async Task<MainViewModel> CreateAsync(
        string assets, string products, ResultStore store, ILogger log, Random random)
    {
        var library = await Task.Run(() => new ProductLibrary(products, Path.Combine(assets, "data", "coated_surface", "samples")));
        var main = new MainViewModel(new ProductsViewModel(library, log), log);
        await main.Products.Studying;
        for (var i = 0; i < Recipe.All.Count; i++)
        {
            var (recipe, station) = (Recipe.All[i], i);
            var samples = Path.Combine(assets, "data", recipe.Id, "samples");
            var report = EvaluationReport.Load(Path.Combine(assets, "models", recipe.Id + ".json"));
            var network = new OnnxInspector(Path.Combine(assets, "models", recipe.Id + ".onnx"));
            main._networks.Add(network);
            main.Analyses.Add(await AnalysisViewModel.CreateAsync(
                recipe, [new RuleInspector(recipe.Rules), network], samples, report, log));

            var camera = new SimulatedCamera(samples, recipe.Health, random);
            var networkReport = report.Inspectors.Single(r => r.Inspector == network.Name);
            var threshold = networkReport.Threshold;
            var overkill = networkReport.Curve(InspectorReport.ValidationSplit).At(threshold).OverkillRate;
            const double defects = SimulatedCamera.NormalDefectRate;
            var expectedRejectRate = defects + (1 - defects) * overkill;
            main._line.Add(new InspectionStation(
                recipe, camera, network, threshold, () => new PlcLink(PlcAddress, station), log));
            main.Stations.Add(new StationViewModel(recipe.Name, camera, expectedRejectRate, store, log));
        }
        main.SelectedAnalysis = main.Analyses[0];
        return main;
    }

    [RelayCommand]
    private async Task ToggleLine()
    {
        if (IsRunning)
            await StopAsync();
        else
            Start();
    }

    private void Start()
    {
        VirtualPlc plc;
        try
        {
            plc = new VirtualPlc(PlcAddress, _line.Count, Cycle);
        }
        catch (System.Net.Sockets.SocketException e)
        {
            _log.Error(e, "The virtual PLC could not start");
            LineError = $"The virtual PLC could not start: {e.Message}";
            return;
        }

        LineError = "";
        IsRunning = true;
        _stop = new CancellationTokenSource();
        _running = RunAsync(plc, _stop.Token);
    }

    private async Task RunAsync(VirtualPlc plc, CancellationToken stop)
    {
        // Stations and PLC work on background tasks; view models may only change on the caller's thread.
        var results = new Progress<(int Station, StationResult Result)>(x => Stations[x.Station].Show(x.Result));
        var moves = new Progress<(int Station, GateMove Move)>(x => Stations[x.Station].Show(x.Move));
        plc.GateMoved += (station, move) => ((IProgress<(int, GateMove)>)moves).Report((station, move));

        var subscriptions = _line.Select((_, i) => (Action<StationResult>)(
            result => ((IProgress<(int, StationResult)>)results).Report((i, result)))).ToList();
        for (var i = 0; i < _line.Count; i++)
            _line[i].Inspected += subscriptions[i];
        try
        {
            await Task.WhenAll(_line.Select(s => Task.Run(() => s.RunAsync(stop), stop))
                .Append(Task.Run(() => plc.RunAsync(stop), stop)));
        }
        catch (OperationCanceledException)
        {
            // The normal way to stop.
        }
        catch (Exception e)
        {
            _log.Error(e, "The line stopped");
            LineError = $"The line stopped: {e.Message}";
            _stop?.Cancel();
        }
        finally
        {
            for (var i = 0; i < _line.Count; i++)
                _line[i].Inspected -= subscriptions[i];
            plc.Dispose();
            IsRunning = false;
        }
    }

    public async Task StopAsync()
    {
        _stop?.Cancel();
        await _running;
    }

    public void Dispose()
    {
        _stop?.Cancel();
        Webcam.Dispose();
        foreach (var network in _networks)
            network.Dispose();
    }
}
