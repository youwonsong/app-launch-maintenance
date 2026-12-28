namespace CellSight.Core.Inspection;

/// <summary>How suspicious each pixel is, on the scale of the inspector that made it.</summary>
public sealed record ScoreMap(int Width, int Height, float[] Values);

/// <summary>A connected group of pixels at or above the threshold.</summary>
public sealed record Finding(int X, int Y, int Width, int Height, int Area, double PeakScore);

/// <summary>Coating width in pixels, measured to a fraction of a pixel.</summary>
public sealed record CoatingWidth(double TopEdge, double BottomEdge)
{
    public double Pixels => BottomEdge - TopEdge;
    public double Millimetres(double mmPerPixel) => Pixels * mmPerPixel;
}

/// <summary>
/// Everything an inspector measured, before anyone decides pass or fail. Keeping the threshold
/// out of it lets an operator move the threshold without running the inspection again.
/// </summary>
public sealed record Analysis(double Score, ScoreMap Map)
{
    public bool IsRejectedAt(double threshold) => Score >= threshold;
}

/// <summary>An inspection algorithm. A HALCON-based one would be another implementation.</summary>
public interface IInspector
{
    string Name { get; }
    Analysis Analyze(GrayImage image);
}
