using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using CellSight.Core;
using CellSight.Core.Data;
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
            var store = new ResultStore(Path.Combine(folder, "line.db"));
            var assets = Path.Combine(AppContext.BaseDirectory, "assets");

            var window = new MainWindow();
            desktop.MainWindow = window;
            desktop.Exit += (_, _) =>
            {
                (window.DataContext as MainViewModel)?.Dispose();
                store.Dispose();
                log.Dispose();
            };
            _ = LoadAsync();

            async Task LoadAsync()
            {
                try
                {
                    window.DataContext = await MainViewModel.CreateAsync(
                        assets, Path.Combine(folder, "webcam"), store, log, new Random());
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
