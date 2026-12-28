namespace CellSight.Core.Monitoring;

public enum RateAlarm
{
    None,
    AboveControlLimit,
    LongRunAboveBaseline,
}

public sealed record RatePoint(int Index, int Rejected, int Size, double UpperLimit, RateAlarm Alarm)
{
    public double Rate => (double)Rejected / Size;
}

/// <summary>
/// A p-chart: groups sheets into lots and raises an alarm when a lot's reject rate is too high to be
/// chance (above baseline + 3 sigma) or when eight lots in a row sit above the baseline.
/// </summary>
public sealed class RejectRateMonitor
{
    private const int RunLength = 8;
    private readonly List<RatePoint> _points = [];
    private int _seen;
    private int _rejected;
    private int _run;

    public RejectRateMonitor(double baseline, int lotSize)
    {
        if (baseline is <= 0 or >= 1)
            throw new ArgumentOutOfRangeException(nameof(baseline));
        ArgumentOutOfRangeException.ThrowIfLessThan(lotSize, 1);
        (Baseline, LotSize) = (baseline, lotSize);
        UpperLimit = Math.Min(1, baseline + 3 * Math.Sqrt(baseline * (1 - baseline) / lotSize));
    }

    public double Baseline { get; }
    public int LotSize { get; }
    public double UpperLimit { get; }
    public IReadOnlyList<RatePoint> Points => _points;

    /// <summary>Adds one sheet. Returns the finished point when it completes a lot, otherwise null.</summary>
    public RatePoint? Add(bool rejected)
    {
        _seen++;
        if (rejected) _rejected++;
        if (_seen < LotSize)
            return null;

        var rate = (double)_rejected / LotSize;
        _run = rate > Baseline ? _run + 1 : 0;
        var alarm = rate > UpperLimit ? RateAlarm.AboveControlLimit
            : _run >= RunLength ? RateAlarm.LongRunAboveBaseline
            : RateAlarm.None;
        var point = new RatePoint(_points.Count, _rejected, LotSize, UpperLimit, alarm);
        _points.Add(point);
        (_seen, _rejected) = (0, 0);
        return point;
    }
}
