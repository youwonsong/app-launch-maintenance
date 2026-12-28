using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CellSight.Core;
using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Presentation;

namespace CellSight.App;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CellSight");
            Directory.CreateDirectory(folder);
            var log = Logs.ToFolder(Path.Combine(folder, "logs"));
            var store = new ResultStore(Path.Combine(folder, "results.db"));
            var assets = Path.Combine(AppContext.BaseDirectory, "assets");
            var network = new OnnxInspector(Path.Combine(assets, "defectnet.onnx"));

            var window = new MainWindow();
            desktop.MainWindow = window;
            desktop.Exit += (_, _) =>
            {
                network.Dispose();
                store.Dispose();
                log.Dispose();
            };
            _ = LoadAsync();

            async Task LoadAsync()
            {
                try
                {
                    window.DataContext = await MainViewModel.CreateAsync(
                        [new RuleInspector(), network], Path.Combine(assets, "samples"),
                        EvaluationReport.Load(Path.Combine(assets, "evaluation.json")), store, log);
                }
                catch (Exception e)
                {
                    log.Fatal(e, "Start-up failed");
                    window.ShowStartupError(e.Message);
                }
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
