using OpenCvSharp;

namespace CellSight.Core.Inspection;

public static class FindingExtractor
{
    /// <summary>Groups the pixels at or above the threshold into findings, worst first.</summary>
    public static IReadOnlyList<Finding> Extract(ScoreMap map, double threshold)
    {
        var mask = new byte[map.Values.Length];
        for (var i = 0; i < mask.Length; i++)
            mask[i] = map.Values[i] >= threshold ? (byte)255 : (byte)0;

        using var binary = Mat.FromPixelData(map.Height, map.Width, MatType.CV_8UC1, mask);
        using var labels = new Mat();
        using var stats = new Mat();
        using var centroids = new Mat();
        var count = Cv2.ConnectedComponentsWithStats(binary, labels, stats, centroids);

        var peaks = new float[count];
        Array.Fill(peaks, float.MinValue);
        labels.GetArray(out int[] labelOf);
        for (var i = 0; i < labelOf.Length; i++)
            peaks[labelOf[i]] = Math.Max(peaks[labelOf[i]], map.Values[i]);

        return Enumerable.Range(1, count - 1) // label 0 is the background
            .Select(i => new Finding(
                stats.At<int>(i, (int)ConnectedComponentsTypes.Left),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Top),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Width),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Height),
                stats.At<int>(i, (int)ConnectedComponentsTypes.Area),
                peaks[i]))
            .OrderByDescending(f => f.PeakScore)
            .ToList();
    }
}
