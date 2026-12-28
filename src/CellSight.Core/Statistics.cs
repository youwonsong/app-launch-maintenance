namespace CellSight.Core;

public static class Statistics
{
    /// <summary>Upper median: the element at index n/2 after sorting.</summary>
    public static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
            throw new ArgumentException("The median of nothing is undefined.", nameof(values));
        return sorted[sorted.Length / 2];
    }

    /// <summary>95% Wilson interval for a proportion. Stays sensible for small counts and for zero.</summary>
    public static (double Low, double High) WilsonInterval(int hits, int total)
    {
        if (total <= 0)
            return (0, 1);
        const double z = 1.96;
        double p = (double)hits / total, z2 = z * z;
        var centre = (p + z2 / (2 * total)) / (1 + z2 / total);
        var half = z / (1 + z2 / total) * Math.Sqrt(p * (1 - p) / total + z2 / (4.0 * total * total));
        return (Math.Max(0, centre - half), Math.Min(1, centre + half));
    }
}
