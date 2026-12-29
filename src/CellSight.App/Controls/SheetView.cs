using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CellSight.Core.Inspection;

namespace CellSight.App.Controls;

/// <summary>Shows a sheet, the pixels near or above the threshold in colour, and a box per finding.</summary>
public sealed class SheetView : Control
{
    public static readonly StyledProperty<GrayImage?> ImageProperty = AvaloniaProperty.Register<SheetView, GrayImage?>(nameof(Image));
    public static readonly StyledProperty<ScoreMap?> MapProperty = AvaloniaProperty.Register<SheetView, ScoreMap?>(nameof(Map));
    public static readonly StyledProperty<double> ThresholdProperty = AvaloniaProperty.Register<SheetView, double>(nameof(Threshold));
    public static readonly StyledProperty<bool> ShowHeatMapProperty = AvaloniaProperty.Register<SheetView, bool>(nameof(ShowHeatMap));
    public static readonly StyledProperty<IReadOnlyList<Finding>?> FindingsProperty = AvaloniaProperty.Register<SheetView, IReadOnlyList<Finding>?>(nameof(Findings));

    public static readonly StyledProperty<PixelArea?> AreaProperty = AvaloniaProperty.Register<SheetView, PixelArea?>(nameof(Area));

    private Bitmap? _bitmap;

    static SheetView() => AffectsRender<SheetView>(ImageProperty, MapProperty, ThresholdProperty, ShowHeatMapProperty, FindingsProperty, AreaProperty);

    public GrayImage? Image { get => GetValue(ImageProperty); set => SetValue(ImageProperty, value); }
    public ScoreMap? Map { get => GetValue(MapProperty); set => SetValue(MapProperty, value); }
    public double Threshold { get => GetValue(ThresholdProperty); set => SetValue(ThresholdProperty, value); }
    public bool ShowHeatMap { get => GetValue(ShowHeatMapProperty); set => SetValue(ShowHeatMapProperty, value); }
    public IReadOnlyList<Finding>? Findings { get => GetValue(FindingsProperty); set => SetValue(FindingsProperty, value); }

    /// <summary>The inspected part of the picture. A frame is drawn when it is not the whole picture.</summary>
    public PixelArea? Area { get => GetValue(AreaProperty); set => SetValue(AreaProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != FindingsProperty && change.Property != AreaProperty && change.Property != BoundsProperty)
            _bitmap = null; // rebuilt on the next render
    }

    public override void Render(DrawingContext context)
    {
        if (Image is not { } image)
            return;
        _bitmap ??= Compose(image);

        var scale = Math.Min(Bounds.Width / image.Width, Bounds.Height / image.Height);
        var size = new Size(image.Width * scale, image.Height * scale);
        var origin = new Point((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2);
        context.DrawImage(_bitmap, new Rect(origin, size));

        if (Area is { } area && (area.Width < image.Width || area.Height < image.Height))
            context.DrawRectangle(null, new Pen(Palette.Overkill, 1.5, DashStyle.Dash), new Rect(
                origin.X + area.X * scale, origin.Y + area.Y * scale, area.Width * scale, area.Height * scale));

        var pen = new Pen(Palette.Alarm, 2);
        foreach (var f in Findings ?? [])
        {
            const int padding = 4;
            context.DrawRectangle(null, pen, new Rect(
                origin.X + (f.X - padding) * scale, origin.Y + (f.Y - padding) * scale,
                (f.Width + 2 * padding) * scale, (f.Height + 2 * padding) * scale), 3, 3);
        }
    }

    private WriteableBitmap Compose(GrayImage image)
    {
        var pixels = new byte[image.Pixels.Length * 4];
        var map = ShowHeatMap && Map?.Values.Length == image.Pixels.Length && Threshold > 0 ? Map.Values : null;
        for (var i = 0; i < image.Pixels.Length; i++)
        {
            double gray = image.Pixels[i];
            // Colour fades in from half the threshold and is at full strength when it is reached.
            var strength = map is null ? 0 : Math.Clamp(map[i] / Threshold * 2 - 1, 0, 1) * 0.7;
            pixels[i * 4] = (byte)(gray + (36 - gray) * strength);
            pixels[i * 4 + 1] = (byte)(gray + (102 - gray) * strength);
            pixels[i * 4 + 2] = (byte)(gray + (231 - gray) * strength);
            pixels[i * 4 + 3] = 255;
        }

        var bitmap = new WriteableBitmap(
            new PixelSize(image.Width, image.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var target = bitmap.Lock();
        for (var y = 0; y < image.Height; y++)
            Marshal.Copy(pixels, y * image.Width * 4, target.Address + y * target.RowBytes, image.Width * 4);
        return bitmap;
    }
}
