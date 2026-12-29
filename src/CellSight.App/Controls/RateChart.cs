using System.Collections.Specialized;
using Avalonia;
using Avalonia.Media;
using CellSight.Core.Monitoring;

namespace CellSight.App.Controls;

/// <summary>Control chart of the reject rate per lot.</summary>
public sealed class RateChart : ChartBase
{
    private const int VisibleLots = 30;

    public static readonly StyledProperty<IReadOnlyList<RatePoint>?> PointsProperty = AvaloniaProperty.Register<RateChart, IReadOnlyList<RatePoint>?>(nameof(Points));
    public static readonly StyledProperty<double> BaselineProperty = AvaloniaProperty.Register<RateChart, double>(nameof(Baseline));
    public static readonly StyledProperty<double> UpperLimitProperty = AvaloniaProperty.Register<RateChart, double>(nameof(UpperLimit));

    static RateChart() => AffectsRender<RateChart>(PointsProperty, BaselineProperty, UpperLimitProperty);

    public IReadOnlyList<RatePoint>? Points { get => GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public double Baseline { get => GetValue(BaselineProperty); set => SetValue(BaselineProperty, value); }
    public double UpperLimit { get => GetValue(UpperLimitProperty); set => SetValue(UpperLimitProperty, value); }

    protected override double MaximumRate => UpperLimit > 0.3 ? 0.8 : 0.4;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PointsProperty)
            return;
        if (change.OldValue is INotifyCollectionChanged before) before.CollectionChanged -= OnPointsChanged;
        if (change.NewValue is INotifyCollectionChanged after) after.CollectionChanged += OnPointsChanged;
    }

    private void OnPointsChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        DrawAxes(context, "Lot of 50 sheets");
        DrawLevel(Baseline, $"baseline {Baseline:P0}", null);
        DrawLevel(UpperLimit, $"control limit {UpperLimit:P0}", DashStyle.Dash);

        var visible = (Points ?? []).TakeLast(VisibleLots).ToList();
        if (visible.Count == 0)
            return;
        var line = new Pen(Palette.MutedText, 2);
        for (var i = 1; i < visible.Count; i++)
            context.DrawLine(line, At(i - 1), At(i));
        for (var i = 0; i < visible.Count; i++)
        {
            var alarm = visible[i].Alarm != RateAlarm.None;
            context.DrawEllipse(alarm ? Palette.Alarm : Palette.Text, new Pen(Palette.Surface, 2), At(i), alarm ? 7 : 5, alarm ? 7 : 5);
        }

        if (Hover is { } hover)
        {
            var i = Math.Clamp((int)Math.Round(hover * (VisibleLots - 1)), 0, visible.Count - 1);
            var p = visible[i];
            DrawReadout(context, At(i).X, $"Lot {p.Index + 1}", $"{p.Rejected} of {p.Size} rejected ({p.Rate:P0})");
        }

        Point At(int i) => new(Plot.X + Plot.Width * i / (VisibleLots - 1), RateToY(visible[i].Rate));

        void DrawLevel(double rate, string name, IDashStyle? dash)
        {
            var y = RateToY(rate);
            context.DrawLine(new Pen(Palette.MutedText, 1, dash), new Point(Plot.X, y), new Point(Plot.Right, y));
            var label = Label(name, Palette.MutedText);
            context.DrawText(label, new Point(Plot.Right - label.Width, y - label.Height - 1));
        }
    }
}
