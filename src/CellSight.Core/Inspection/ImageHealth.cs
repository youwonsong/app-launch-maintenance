namespace CellSight.Core.Inspection;

/// <summary>What a camera in good order delivers. The defaults fit the synthetic sheets.</summary>
public sealed record HealthLimits
{
    /// <summary>Grey level of the foil, or of the coating when no foil is in view.</summary>
    public double ReferenceLevel { get; init; } = 188;
    public double LevelTolerance { get; init; } = 0.12;

    /// <summary>
    /// For pictures without foil: also flag a picture that is too bright. Only useful when the level was
    /// measured on this very camera and light. It then notices that the sheet is missing, too.
    /// </summary>
    public bool FlagTooBright { get; init; }
    public bool HasFoilEdges { get; init; } = true;
    public double MaximumShading { get; init; } = 0.15;
    public double MaximumEdgeBlurPixels { get; init; } = 1.05;
    public double MaximumNoise { get; init; } = 4.0;
}

/// <summary>
/// The state of the camera and the light, read from the sheet's own foil and edges.
/// </summary>
/// <param name="LightLevel">Brightness relative to the reference; 1 is nominal.</param>
/// <param name="Shading">Brightness change from the centre to the side of the image, as a fraction.</param>
/// <param name="EdgeBlurPixels">Sigma of the blur on the coating edge.</param>
/// <param name="Noise">Pixel-to-pixel noise in grey levels.</param>
/// <param name="Problems">What is out of limits, in words. Empty when the image can be trusted.</param>
public sealed record ImageHealth(
    double LightLevel, double Shading, double EdgeBlurPixels, double Noise, IReadOnlyList<string> Problems)
{
    public bool IsTrustworthy => Problems.Count == 0;
}

/// <summary>
/// Runs before the inspection. When the light or the camera has drifted, reject counts say more about
/// the camera than about the product, so the sheet should be flagged instead of judged.
/// </summary>
public static class ImageHealthCheck
{
    private const int FoilRows = 8;
    private const int WhiteLevel = 250;
    private const double MaximumWhiteShare = 0.9;

    public static ImageHealth Measure(GrayImage image, HealthLimits? limits = null)
    {
        limits ??= new HealthLimits();
        if (!limits.HasFoilEdges)
            return MeasureCoatingOnly(image, limits);

        CoatingEdges edges;
        try
        {
            edges = CoatingLocator.Locate(image);
        }
        catch (InspectionException e)
        {
            return new ImageHealth(0, 0, 0, 0, [$"No sheet visible: {e.Message}"]);
        }

        var foil = Enumerable.Range(0, image.Width).Select(x => FoilLevel(image, x)).ToArray();
        var level = Statistics.Median(foil);
        var quarter = image.Width / 4;
        var left = foil[..quarter].Average();
        var right = foil[^quarter..].Average();
        // The side quarters are centred at 3/4 of the way out, hence the factor to reach the border.
        var shading = Math.Abs(right - left) / (right + left) / 0.75;
        var light = level / limits.ReferenceLevel;
        var blur = EdgeBlur(image, edges);
        var noise = Noise(image, edges);

        var problems = new List<string>();
        if (Math.Abs(light - 1) > limits.LevelTolerance)
            problems.Add($"light level {Math.Abs(light - 1):P0} too {(light < 1 ? "low" : "high")}");
        if (shading > limits.MaximumShading)
            problems.Add($"uneven light ({shading:P0})");
        if (blur > limits.MaximumEdgeBlurPixels)
            problems.Add($"out of focus ({blur:F1} px)");
        if (noise > limits.MaximumNoise)
            problems.Add($"noisy image ({noise:F1} levels)");
        return new ImageHealth(light, shading, blur, noise, problems);
    }

    /// <summary>
    /// Without foil two faults are always certain: too dark, and so bright that nothing is visible. A picture
    /// that is partly white may simply show peeled coating. Focus and shading stay unmeasured (NaN).
    /// </summary>
    private static ImageHealth MeasureCoatingOnly(GrayImage image, HealthLimits limits)
    {
        var light = Statistics.Median(image.Pixels.Select(p => (double)p)) / limits.ReferenceLevel;
        var white = image.Pixels.Count(p => p >= WhiteLevel) / (double)image.Pixels.Length;
        string[] problems =
            light < 1 - limits.LevelTolerance ? [$"light level {1 - light:P0} too low"]
            : limits.FlagTooBright && light > 1 + limits.LevelTolerance ? [$"light level {light - 1:P0} too high, or no sheet in view"]
            : white > MaximumWhiteShare ? [$"overexposed ({white:P0} white)"]
            : [];
        return new ImageHealth(light, double.NaN, double.NaN, double.NaN, problems);
    }

    private static double FoilLevel(GrayImage image, int x)
    {
        double sum = 0;
        for (var y = 0; y < FoilRows; y++)
            sum += image.Pixels[y * image.Width + x] + image.Pixels[(image.Height - 1 - y) * image.Width + x];
        return sum / (2 * FoilRows);
    }

    /// <summary>
    /// The slope across a blurred step has the shape of the blur itself, so its spread is the blur's
    /// sigma. Averaging the columns first removes the noise; columns where the edge itself is chipped
    /// are left out, because that is a product defect and not a lens problem.
    /// </summary>
    private static double EdgeBlur(GrayImage image, CoatingEdges edges)
    {
        var sigmas = new List<double>();
        foreach (var (rows, direction) in new[] { (edges.Top, 1), (edges.Bottom, -1) })
        {
            var median = Statistics.Median(rows);
            var row = (int)Math.Round(median);
            const int reach = 6;
            if (row - reach < 0 || row + reach >= image.Height)
                continue;
            var straight = Enumerable.Range(0, image.Width).Where(x => Math.Abs(rows[x] - median) < 0.5).ToArray();
            var profile = new double[2 * reach + 1];
            for (var i = -reach; i <= reach; i++)
                profile[i + reach] = straight.Average(x => (double)image.Pixels[(row + direction * i) * image.Width + x]);

            double total = 0, mean = 0, square = 0;
            for (var i = 1; i < profile.Length; i++)
            {
                var slope = Math.Max(0, profile[i - 1] - profile[i]);
                if (slope < 0.02 * (profile[0] - profile[^1]))
                    continue; // foil texture, not the edge
                total += slope;
                mean += slope * i;
                square += slope * i * i;
            }
            mean /= total;
            sigmas.Add(Math.Sqrt(Math.Max(0, square / total - mean * mean)));
        }
        return sigmas.Count == 0 ? 0 : sigmas.Average();
    }

    /// <summary>
    /// Half the median absolute difference of diagonal second differences. The median ignores defects,
    /// and the double difference cancels streaks and shading.
    /// </summary>
    private static double Noise(GrayImage image, CoatingEdges edges)
    {
        var from = (int)edges.Width.TopEdge + 6;
        var to = (int)edges.Width.BottomEdge - 6;
        var differences = new List<double>();
        for (var y = from; y < to; y += 3)
            for (var x = 0; x + 5 < image.Width; x += 5)
            {
                int a = y * image.Width + x, b = a + 3 * image.Width;
                differences.Add(Math.Abs(image.Pixels[a] - image.Pixels[a + 4] - image.Pixels[b] + image.Pixels[b + 4]));
            }
        const double medianToSigma = 1.4826;
        return Statistics.Median(differences) * medianToSigma / 2;
    }
}
