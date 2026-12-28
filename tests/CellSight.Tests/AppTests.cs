using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using CellSight.App;
using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Presentation;
using CellSight.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace CellSight.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class AppTests : IDisposable
{
    private readonly ResultStore _store = new(":memory:");
    private readonly OnnxInspector _network = new(Path.Combine(TestSheets.Assets, "defectnet.onnx"));

    public void Dispose()
    {
        _store.Dispose();
        _network.Dispose();
    }

    private Task<MainViewModel> Create() => MainViewModel.CreateAsync(
        [new RuleInspector(), _network], Path.Combine(TestSheets.Assets, "samples"),
        EvaluationReport.Load(Path.Combine(TestSheets.Assets, "evaluation.json")),
        _store, TestSheets.Silent, new Random(3));

    [Fact]
    public async Task Moving_the_threshold_changes_the_decision_without_a_new_inspection()
    {
        var viewModel = await Create();
        var map = viewModel.CurrentMap;
        viewModel.Threshold = 0;
        Assert.True(viewModel.IsRejected);
        viewModel.Threshold = 1000;
        Assert.False(viewModel.IsRejected);
        Assert.Empty(viewModel.Findings);
        Assert.Same(map, viewModel.CurrentMap);
    }

    [Fact]
    public async Task Changing_the_inspector_loads_its_own_threshold()
    {
        var viewModel = await Create();
        viewModel.Threshold = 0.123;
        viewModel.SelectedInspector = viewModel.Inspectors[0];
        Assert.Equal(viewModel.RecommendedThreshold, viewModel.Threshold);
    }

    [Fact]
    public async Task Line_stores_every_sheet_and_alarms_when_defects_rise()
    {
        var viewModel = await Create();
        viewModel.DefectRateRaised = true;
        for (var i = 0; i < 1000; i++)
            viewModel.InspectNextSheet();
        Assert.Equal(1000, _store.Count().Total);
        Assert.Equal(20, viewModel.Rates.Count);
        Assert.NotEmpty(viewModel.AlarmText);

        viewModel.ResetLineCommand.Execute(null);
        Assert.Empty(viewModel.Rates);
        Assert.Empty(viewModel.AlarmText);
    }

    [Fact]
    public async Task Sheets_in_drifted_light_ask_for_a_camera_check()
    {
        var viewModel = await Create();
        var drifted = viewModel.Samples.Where(s => s.Verdict == "Check camera").ToList();
        Assert.Equal(4, drifted.Count); // the four that synth.py appends
        viewModel.SelectedSample = drifted[0];
        Assert.Contains("CHECK CAMERA", viewModel.DecisionText);
    }

    /// <summary>Renders the real window. Set CELLSIGHT_SCREENSHOT to a path to keep the picture.</summary>
    [AvaloniaFact]
    public async Task Window_renders_with_data()
    {
        var viewModel = await Create();
        viewModel.SelectedSample = viewModel.Samples.First(s => s.Truth == "scratch");
        for (var i = 0; i < 1000; i++)
        {
            viewModel.DefectRateRaised = i >= 600;
            viewModel.InspectNextSheet();
        }

        var window = new MainWindow { DataContext = viewModel };
        window.Show();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("CELLSIGHT_SCREENSHOT") is { Length: > 0 } path)
            frame.Save(path, PngBitmapEncoderOptions.Default);
        window.Close();
    }
}
