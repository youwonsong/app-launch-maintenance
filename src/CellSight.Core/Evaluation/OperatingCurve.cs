namespace CellSight.Core.Evaluation;

public sealed record ScoredSample(string File, string Label, double Score)
{
    public const string GoodLabel = "good";
    public bool IsDefective => Label != GoodLabel;
}

/// <summary>
/// Error counts at one threshold. An escape is a defective part that passed; overkill is a good
/// part that was rejected.
/// </summary>
public sealed record OperatingPoint(double Threshold, int Escapes, int Defective, int Overkill, int Good)
{
    public double EscapeRate => Defective == 0 ? 0 : (double)Escapes / Defective;
    public double OverkillRate => Good == 0 ? 0 : (double)Overkill / Good;
}

/// <summary>Escapes and overkill of one set of scored samples at any threshold.</summary>
public sealed class OperatingCurve
{
    private readonly double[] _good;
    private readonly double[] _defective;

    public OperatingCurve(IEnumerable<ScoredSample> samples)
    {
        var groups = samples.ToLookup(s => s.IsDefective, s => s.Score);
        _good = groups[false].Order().ToArray();
        _defective = groups[true].Order().ToArray();
        if (_good.Length == 0 || _defective.Length == 0)
            throw new ArgumentException("A curve needs both good and defective samples.", nameof(samples));
    }

    /// <summary>Counts at one threshold. A score equal to the threshold is a reject.</summary>
    public OperatingPoint At(double threshold) => new(
        threshold,
        CountBelow(_defective, threshold), _defective.Length,
        _good.Length - CountBelow(_good, threshold), _good.Length);

    /// <summary>
    /// The highest threshold, and so the least overkill, that lets through no more than the given
    /// share of defective samples.
    /// </summary>
    public OperatingPoint ForEscapeRate(double maximum)
    {
        if (maximum is < 0 or >= 1)
            throw new ArgumentOutOfRangeException(nameof(maximum));
        // Rejecting the sample at this index leaves exactly `allowed` samples below it.
        var allowed = (int)Math.Floor(maximum * _defective.Length + 1e-9);
        return At(_defective[allowed]);
    }

    private static int CountBelow(double[] sorted, double value)
    {
        int low = 0, high = sorted.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (sorted[middle] < value) low = middle + 1;
            else high = middle;
        }
        return low;
    }
}
