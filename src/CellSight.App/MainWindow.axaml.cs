using Avalonia.Controls;
using Avalonia.Threading;
using CellSight.Presentation;

namespace CellSight.App;

public sealed partial class MainWindow : Window
{
    private readonly DispatcherTimer _camera = new() { Interval = TimeSpan.FromMilliseconds(20) };

    public MainWindow()
    {
        InitializeComponent();
        _camera.Tick += (_, _) =>
        {
            if (DataContext is MainViewModel { IsLineRunning: true } viewModel)
                viewModel.InspectNextSheet();
        };
        _camera.Start();
        Closed += (_, _) => _camera.Stop();
    }

    public void ShowStartupError(string message) => Status.Text = $"CellSight could not start: {message}";
}
