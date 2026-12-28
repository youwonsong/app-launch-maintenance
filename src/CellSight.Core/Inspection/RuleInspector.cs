using System.Runtime.InteropServices;
using OpenCvSharp;

namespace CellSight.Core.Inspection;

/// <summary>
/// Limits of the hand-written rules. Contrast is a fraction of the coating's own grey level, so the
/// limits do not depend on how bright the light is. They were tuned on the validation set. A score of 1 means "exactly at the limit".
/// </summary>
public sealed record RuleLimits
{
    public double SpotContrast { get; init; } = 0.215;
    public double LineContrast { get; init; } = 0.115;
    public double EdgeDeviationPixels { get; init; } = 1.5;

    /// <summary>Scratches are bright because they expose foil. Cracks are dark.</summary>
    public bool FindDarkLines { get; init; }

    /// <summary>False when the camera sees coating only: then there are no edges to check.</summary>
    public bool HasFoilEdges { get; init; } = true;
}

/// <summary>
/// Classical inspection: flatten the coating, then look for compact spots, thin lines and
/// coating edges that leave their straight path.
/// </summary>
public sealed class RuleInspector(RuleLimits? limits = null) : IInspector
{
    private const int EdgeMargin = 4;
    private const int LineLength = 21;
    private const int LineAngles = 12;

    private readonly RuleLimits _limits = limits ?? new RuleLimits();

    public string Name => "Rules (OpenCV)";

    public Analysis Analyze(GrayImage image)
    {
        if (!_limits.HasFoilEdges)
        {
            var surface = new float[image.Width * image.Height];
            var level = Statistics.Median(image.Pixels.Select(p => (double)p));
            ScoreSurface(image, Enumerable.Repeat(level, image.Width).ToArray(), 0, image.Height - 1, surface);
            return new Analysis(surface.Max(), new ScoreMap(image.Width, image.Height, surface));
        }

        var edges = CoatingLocator.Locate(image);
        var nominal = edges.Width;
        var firstRow = (int)Math.Ceiling(nominal.TopEdge) + EdgeMargin;
        var lastRow = (int)Math.Floor(nominal.BottomEdge) - EdgeMargin;
        if (lastRow - firstRow < LineLength)
            throw new InspectionException("The coated band is too narrow to inspect.");

        var map = new float[image.Width * image.Height];
        ScoreSurface(image, edges.CoatingLevel, firstRow, lastRow, map);
        ScoreEdges(image, edges, nominal, map);
        return new Analysis(map.Max(), new ScoreMap(image.Width, image.Height, map));
    }

    private void ScoreSurface(GrayImage image, double[] coatingLevel, int firstRow, int lastRow, float[] map)
    {
        using var contrast = Flatten(image, coatingLevel, firstRow, lastRow);

        using var smooth = new Mat();
        Cv2.GaussianBlur(contrast, smooth, new Size(0, 0), 0.8);
        using var spots = new Mat();
        Cv2.Absdiff(smooth, Scalar.All(0), spots);

        using var lines = new Mat(contrast.Size(), MatType.CV_32FC1, Scalar.All(0));
        for (var i = 0; i < LineAngles; i++)
        {
            using var kernel = LineKernel(Math.PI * i / LineAngles);
            using var response = new Mat();
            Cv2.Filter2D(contrast, response, -1, kernel, borderType: BorderTypes.Reflect101);
            if (_limits.FindDarkLines)
                Cv2.Absdiff(response, Scalar.All(0), response);
            Cv2.Max(lines, response, lines);
        }

        spots.GetArray(out float[] spotValues);
        lines.GetArray(out float[] lineValues);
        var offset = firstRow * image.Width;
        for (var i = 0; i < spotValues.Length; i++)
            map[offset + i] = (float)Math.Max(
                spotValues[i] / _limits.SpotContrast, lineValues[i] / _limits.LineContrast);
    }

    /// <summary>Relative deviation from the local coating level, without coating streaks or slow shading.</summary>
    private static Mat Flatten(GrayImage image, double[] coatingLevel, int firstRow, int lastRow)
    {
        int width = image.Width, height = lastRow - firstRow + 1;
        var values = new float[width * height];
        var row = new double[width];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
                row[x] = image.Pixels[(y + firstRow) * width + x] / Math.Max(coatingLevel[x], 1) - 1;
            var streak = Statistics.Median(row);
            for (var x = 0; x < width; x++)
                values[y * width + x] = (float)(row[x] - streak);
        }

        using var raw = Mat.FromPixelData(height, width, MatType.CV_32FC1, values);
        using var background = new Mat();
        Cv2.GaussianBlur(raw, background, new Size(0, 0), 14);
        var result = new Mat();
        Cv2.Subtract(raw, background, result);
        return result;
    }

    /// <summary>Averages along a line and subtracts the average of the two lines beside it.</summary>
    private static Mat LineKernel(double angle)
    {
        const int half = LineLength / 2;
        const double sideOffset = 4;
        var weights = new float[LineLength * LineLength];
        double dx = Math.Cos(angle), dy = Math.Sin(angle);
        for (var t = -half; t <= half; t++)
        {
            Add(t * dx, t * dy, 1.0 / LineLength);
            Add(t * dx - sideOffset * dy, t * dy + sideOffset * dx, -0.5 / LineLength);
            Add(t * dx + sideOffset * dy, t * dy - sideOffset * dx, -0.5 / LineLength);
        }

        var kernel = new Mat(LineLength, LineLength, MatType.CV_32FC1);
        Marshal.Copy(weights, 0, kernel.Data, weights.Length);
        return kernel;

        void Add(double x, double y, double weight)
        {
            var column = Math.Clamp((int)Math.Round(x) + half, 0, LineLength - 1);
            var row = Math.Clamp((int)Math.Round(y) + half, 0, LineLength - 1);
            weights[row * LineLength + column] += (float)weight;
        }
    }

    private void ScoreEdges(GrayImage image, CoatingEdges edges, CoatingWidth nominal, float[] map)
    {
        for (var x = 0; x < image.Width; x++)
        {
            Mark(x, nominal.TopEdge, edges.Top[x]);
            Mark(x, nominal.BottomEdge, edges.Bottom[x]);
        }

        void Mark(int x, double expected, double actual)
        {
            var score = (float)(Math.Abs(actual - expected) / _limits.EdgeDeviationPixels);
            var from = (int)Math.Round(Math.Min(expected, actual));
            var to = (int)Math.Round(Math.Max(expected, actual));
            for (var y = from; y <= to; y++)
                map[y * image.Width + x] = Math.Max(map[y * image.Width + x], score);
        }
    }
}
