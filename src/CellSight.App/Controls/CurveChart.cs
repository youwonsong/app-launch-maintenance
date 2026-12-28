using Avalonia;
using Avalonia.Media;
using CellSight.Core.Evaluation;

namespace CellSight.App.Controls;

/// <summary>Escape and overkill rate at every threshold, with a marker at the current one.</summary>
public sealed class CurveChart : ChartBase
{
    private const int Steps = 200;

    public static readonly StyledProperty<OperatingCurve?> CurveProperty = AvaloniaProperty.Register<CurveChart, OperatingCurve?>(nameof(Curve));
    public static readonly StyledProperty<double> ThresholdProperty = AvaloniaProperty.Register<CurveChart, double>(nameof(Threshold));
    public static readonly StyledProperty<double> MaximumThresholdProperty = AvaloniaProperty.Register<CurveChart, double>(nameof(MaximumThreshold), 1);

    static CurveChart() => AffectsRender<CurveChart>(CurveProperty, ThresholdProperty, MaximumThresholdProperty);

    public OperatingCurve? Curve { get => GetValue(CurveProperty); set => SetValue(CurveProperty, value); }
    public double Threshold { get => GetValue(ThresholdProperty); set => SetValue(ThresholdProperty, value); }
    public double MaximumThreshold { get => GetValue(MaximumThresholdProperty); set => SetValue(MaximumThresholdProperty, value); }

    protected override double MaximumRate => 0.2;

    public override void Render(DrawingContext context)
    {
        DrawAxes(context, "Threshold");
        if (Curve is not { } curve)
            return;

        var points = Enumerable.Range(0, Steps + 1).Select(i => curve.At(MaximumThreshold * i / Steps)).ToList();
        DrawLine(p => p.OverkillRate, Palette.Overkill);
        DrawLine(p => p.EscapeRate, Palette.Escape);

        var now = curve.At(Threshold);
        var x = ThresholdToX(Threshold);
        context.DrawLine(new Pen(Palette.Text, 1, DashStyle.Dash), new Point(x, Plot.Y), new Point(x, Plot.Bottom));
        DrawDot(now.OverkillRate, Palette.Overkill);
        DrawDot(now.EscapeRate, Palette.Escape);

        if (Hover is { } hover)
        {
            var p = curve.At(hover * MaximumThreshold);
            DrawReadout(context, ThresholdToX(p.Threshold),
                $"Threshold {p.Threshold:F2}", $"Overkill {p.OverkillRate:P1}", $"Escapes {p.EscapeRate:P1}");
        }

        void DrawLine(Func<OperatingPoint, double> rate, IBrush brush)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(new Point(ThresholdToX(0), RateToY(rate(points[0]))), false);
                foreach (var p in points.Skip(1))
                    path.LineTo(new Point(ThresholdToX(p.Threshold), RateToY(rate(p))));
                path.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(brush, 2, lineJoin: PenLineJoin.Round), geometry);
        }

        void DrawDot(double rate, IBrush brush) =>
            context.DrawEllipse(brush, new Pen(Palette.Surface, 2), new Point(x, RateToY(rate)), 6, 6);
    }

    private double ThresholdToX(double threshold) => Plot.X + threshold / MaximumThreshold * Plot.Width;
}
