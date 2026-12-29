using Avalonia.Controls;

namespace CellSight.App;

public sealed partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    public void ShowStartupError(string message) => Status.Text = $"CellSight could not start: {message}";
}
