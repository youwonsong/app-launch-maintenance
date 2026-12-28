namespace CellSight.Core.Inspection;

/// <summary>Position of the coated band in every image column, in pixel-centre coordinates.</summary>
public sealed record CoatingEdges(double[] Top, double[] Bottom, double[] CoatingLevel)
{
    public CoatingWidth Width => new(Statistics.Median(Top), Statistics.Median(Bottom));
}

/// <summary>
/// Finds where the dark coating meets the bright foil. Each column gets its own half-way grey
/// level, so uneven light does not move the edge; interpolating between the two pixels around the
/// crossing gives sub-pixel positions.
/// </summary>
public static class CoatingLocator
{
    private const int FoilRows = 8;
    private const int ColumnHalfWindow = 6;

    /// <exception cref="InspectionException">The image has no dark band between two bright strips.</exception>
    public static CoatingEdges Locate(GrayImage image)
    {
        int width = image.Width, height = image.Height;
        if (height < 4 * FoilRows)
            throw new InspectionException($"An image {height} rows high is too small to hold a coated band.");

        var top = new double[width];
        var bottom = new double[width];
        var level = new double[width];
        var middle = height / 2;

        for (var x = 0; x < width; x++)
        {
            // The middle fifth of the image is always coating, the outermost rows always foil.
            var coating = MedianOfWindow(image, x, middle - height / 10, middle + height / 10);
            var foilTop = MedianOfWindow(image, x, 0, FoilRows);
            var foilBottom = MedianOfWindow(image, x, height - FoilRows, height);
            if (Math.Min(foilTop, foilBottom) < coating * 1.3 + 5)
                throw new InspectionException($"No coated band between foil strips at column {x}.");

            level[x] = coating;
            top[x] = Crossing(image, x, (foilTop + coating) / 2, start: 0, step: 1, end: middle);
            bottom[x] = Crossing(image, x, (foilBottom + coating) / 2, start: height - 1, step: -1, end: middle);
        }
        return new CoatingEdges(top, bottom, level);
    }

    private static double Crossing(GrayImage image, int x, double level, int start, int step, int end)
    {
        double previous = image.Pixels[start * image.Width + x];
        for (var y = start + step; y != end; y += step)
        {
            double value = image.Pixels[y * image.Width + x];
            if (value < level)
                return previous < level ? y : y - step * (level - value) / (previous - value);
            previous = value;
        }
        throw new InspectionException($"No coating edge found in column {x}.");
    }

    private static double MedianOfWindow(GrayImage image, int column, int fromRow, int toRow)
    {
        Span<int> histogram = stackalloc int[256];
        var left = Math.Max(0, column - ColumnHalfWindow);
        var right = Math.Min(image.Width - 1, column + ColumnHalfWindow);
        for (var y = fromRow; y < toRow; y++)
            for (var x = left; x <= right; x++)
                histogram[image.Pixels[y * image.Width + x]]++;

        var remaining = (toRow - fromRow) * (right - left + 1) / 2;
        for (var value = 0; value < 256; value++)
            if ((remaining -= histogram[value]) < 0)
                return value;
        return 255;
    }
}

/// <summary>The image cannot be inspected. Never treat this as a pass.</summary>
public sealed class InspectionException(string message) : Exception(message);
