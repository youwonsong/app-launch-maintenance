namespace CellSight.Core.Inspection;

/// <summary>A rectangle of pixels.</summary>
public sealed record PixelArea(int X, int Y, int Width, int Height);

/// <summary>
/// Everything an operator can set for one product that is inspected with the rules on a surface without
/// edges. The defaults suit no product in particular; the user's own photos set the contrast limits.
/// </summary>
public sealed record InspectionParameters
{
    /// <summary>Take the contrast limits and the normal light level from the teaching photos.</summary>
    public bool Automatic { get; init; } = true;

    /// <summary>Difference from the surroundings that makes a spot or a line a defect, as a fraction of their grey level.</summary>
    public double SpotContrast { get; init; } = 0.2;
    public double LineContrast { get; init; } = 0.1;

    /// <summary>Grey levels (GV) outside this range are a defect, whatever surrounds them.</summary>
    public int MinimumGray { get; init; }
    public int MaximumGray { get; init; } = 255;

    /// <summary>Only a mark that reaches all three sizes, in pixels, is a defect.</summary>
    public int MinimumWidth { get; init; } = 1;
    public int MinimumHeight { get; init; } = 1;
    public int MinimumArea { get; init; } = 1;

    /// <summary>Borders of the picture that are not inspected, as fractions of its width or height.</summary>
    public double SkipLeft { get; init; }
    public double SkipTop { get; init; }
    public double SkipRight { get; init; }
    public double SkipBottom { get; init; }

    /// <summary>Median grey level of a good sheet in normal light, and how far it may drift.</summary>
    public int NormalGray { get; init; } = 60;
    public double LightTolerance { get; init; } = 0.2;

    public PixelArea AreaIn(GrayImage image)
    {
        var left = (int)(Border(SkipLeft) * image.Width);
        var top = (int)(Border(SkipTop) * image.Height);
        return new PixelArea(left, top,
            image.Width - left - (int)(Border(SkipRight) * image.Width),
            image.Height - top - (int)(Border(SkipBottom) * image.Height));

        // The file can be edited by hand. Some picture must be left to inspect.
        static double Border(double fraction) => Math.Clamp(fraction, 0, 0.45);
    }

    public bool IsBigEnough(Finding finding) =>
        finding.Width >= MinimumWidth && finding.Height >= MinimumHeight && finding.Area >= MinimumArea;
}
