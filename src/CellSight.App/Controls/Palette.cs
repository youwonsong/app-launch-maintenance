using Avalonia.Media;

namespace CellSight.App.Controls;

/// <summary>Colours of everything that is drawn by hand. Blue is always overkill, orange always escapes.</summary>
internal static class Palette
{
    public static readonly IBrush Overkill = Brush.Parse("#338ced");
    public static readonly IBrush Escape = Brush.Parse("#e76624");
    public static readonly IBrush Alarm = Brush.Parse("#eb6263");
    public static readonly IBrush Text = Brush.Parse("#efefef");
    public static readonly IBrush MutedText = Brush.Parse("#9c9c9c");
    public static readonly IBrush Grid = Brush.Parse("#333333");
    public static readonly IBrush Surface = Brush.Parse("#191919");
}
