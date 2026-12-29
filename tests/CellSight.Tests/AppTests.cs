using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using CellSight.App;
using CellSight.Core.Data;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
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
    private readonly string _photos = Directory.CreateTempSubdirectory("cellsight").FullName;

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_photos, recursive: true);
    }

    private Task<MainViewModel> Create() =>
        MainViewModel.CreateAsync(TestSheets.Assets, _photos, _store, TestSheets.Silent, new Random(3));

    [Fact]
    public async Task Moving_the_threshold_changes_the_decision_without_a_new_inspection()
    {
        using var main = await Create();
        var page = main.Analyses[0];
        var map = page.CurrentMap;
        page.Threshold = 0;
        Assert.True(page.IsRejected);
        page.Threshold = 1000;
        Assert.False(page.IsRejected);
        Assert.Empty(page.Findings);
        Assert.Same(map, page.CurrentMap);
    }

    [Fact]
    public async Task Changing_the_inspector_loads_its_own_threshold()
    {
        using var main = await Create();
        var page = main.Analyses[0];
        page.Threshold = 0.123;
        page.SelectedInspector = page.Inspectors[0];
        Assert.Equal(page.RecommendedThreshold, page.Threshold);
    }

    [Fact]
    public async Task Sheets_in_drifted_light_ask_for_a_camera_check()
    {
        using var main = await Create();
        foreach (var page in main.Analyses.Where(a => a.Recipe.Rules.HasFoilEdges))
            Assert.Equal(4, page.Samples.Count(s => s.Verdict == "Check camera")); // the four that synth.py appends
    }

    [Fact]
    public void An_unplugged_camera_raises_one_alarm_and_clears_when_it_is_back()
    {
        var camera = new SimulatedCamera(TestSheets.CoaterSamples, new HealthLimits(), new Random(1));
        var station = new StationViewModel("Coater", camera, 0.04, _store, TestSheets.Silent);
        for (var sheet = 1; sheet <= 3; sheet++)
            station.Show(new StationResult(sheet, Verdict.CheckCamera, null, null, 0.5, 1, "unplugged"));
        Assert.Contains("since sheet 1", station.AlarmText);
        station.Show(new StationResult(4, Verdict.Pass, camera.Capture(), null, 0.5, 1, ""));
        Assert.Empty(station.AlarmText);
    }

    [Fact]
    public void A_lot_with_too_many_rejects_raises_an_alarm()
    {
        var camera = new SimulatedCamera(TestSheets.CoaterSamples, new HealthLimits(), new Random(1));
        var station = new StationViewModel("Coater", camera, 0.04, _store, TestSheets.Silent);
        for (var sheet = 1; sheet <= 50; sheet++)
            station.Show(new StationResult(
                sheet, sheet <= 10 ? Verdict.Reject : Verdict.Pass, camera.Capture(), null, 0.5, 1, ""));
        Assert.Contains("Lot 1: 20 % rejected", station.AlarmText);
    }

    /// <summary>
    /// Runs the real window with both stations, breaks the light on one, and stops the line again.
    /// Set CELLSIGHT_SCREENSHOTS to a folder to keep pictures of both pages.
    /// </summary>
    [AvaloniaFact]
    public async Task Window_shows_the_running_line()
    {
        using var main = await Create();
        var window = new MainWindow { DataContext = main };
        window.Show();
        var pictures = Environment.GetEnvironmentVariable("CELLSIGHT_SCREENSHOTS");

        await main.ToggleLineCommand.ExecuteAsync(null);
        if (pictures is { Length: > 0 })
            await Until.True(() => main.Stations[0].Rates.Count >= 4, seconds: 90);
        else
            await Until.True(() => _store.Count("Coater", Verdict.Pass) > 3 && _store.Count("Roll press", Verdict.Pass) > 3);

        main.Stations[1].DimLight = true;
        await Until.True(() => main.Stations[1].AlarmText.Contains("light level"));
        Assert.True(_store.Count("Roll press", Verdict.CheckCamera) >= 3);
        Assert.Empty(main.LineError);
        Keep("line.png");

        await main.StopAsync();
        Assert.False(main.IsRunning);
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.SelectedIndex = 1;
        main.Analyses[0].SelectedSample = main.Analyses[0].Samples.First(s => s.Truth == "scratch");
        Keep("threshold.png");
        tabs.SelectedIndex = 2;
        Keep("webcam.png");
        main.Products.SelectedProduct = main.Products.Products.Single(p => p.Name == ProductLibrary.SampleProduct);
        await main.Products.Studying;
        main.Products.SelectedPhoto = main.Products.Photos.First(p => p.Verdict == "Reject");
        tabs.SelectedIndex = 3;
        Keep("parameters.png");
        window.Close();

        void Keep(string file)
        {
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (pictures is { Length: > 0 })
                frame.Save(Path.Combine(pictures, file), PngBitmapEncoderOptions.Default);
        }
    }
}
