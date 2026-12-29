using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace CellSight.App.Controls;

/// <summary>What both charts share: a plot area with a percentage axis, text, and a hover readout.</summary>
public abstract class ChartBase : Control
{
    private Point? _pointer;

    protected Rect Plot => new(44, 10, Math.Max(1, Bounds.Width - 56), Math.Max(1, Bounds.Height - 38));
    protected abstract double MaximumRate { get; }

    /// <summary>The pointer's place along the x-axis, 0 to 1, or null when it is not over the plot.</summary>
    protected double? Hover => _pointer is { } p && Plot.Contains(p) ? (p.X - Plot.X) / Plot.Width : null;

    protected double RateToY(double rate) => Plot.Bottom - Math.Min(rate / MaximumRate, 1) * Plot.Height;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    protected void DrawAxes(DrawingContext context, string xTitle)
    {
        context.FillRectangle(Palette.Surface, new Rect(Bounds.Size)); // also makes the whole area hoverable
        var pen = new Pen(Palette.Grid);
        for (var i = 0; i <= 2; i++)
        {
            var rate = MaximumRate * i / 2;
            var y = RateToY(rate);
            context.DrawLine(pen, new Point(Plot.X, y), new Point(Plot.Right, y));
            var label = Label(rate.ToString("P0", CultureInfo.InvariantCulture), Palette.MutedText);
            context.DrawText(label, new Point(Plot.X - label.Width - 6, y - label.Height / 2));
        }
        var title = Label(xTitle, Palette.MutedText);
        context.DrawText(title, new Point(Plot.Center.X - title.Width / 2, Bounds.Height - title.Height - 2));
    }

    protected void DrawReadout(DrawingContext context, double x, params string[] lines)
    {
        context.DrawLine(new Pen(Palette.MutedText), new Point(x, Plot.Y), new Point(x, Plot.Bottom));
        var text = Label(string.Join('\n', lines), Palette.Text);
        var width = text.Width + 16;
        var left = x + 8 + width <= Plot.Right ? x + 8 : x - 8 - width;
        var box = new Rect(left, Plot.Y + 4, width, text.Height + 10);
        context.DrawRectangle(Brush.Parse("#2b2b2b"), new Pen(Palette.Grid), box, 4, 4);
        context.DrawText(text, box.Position + new Vector(8, 5));
    }

    protected static FormattedText Label(string text, IBrush brush) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), 11, brush);
}
