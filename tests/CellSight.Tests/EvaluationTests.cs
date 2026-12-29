using CellSight.Core;
using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Line;
using CellSight.Core.Monitoring;

namespace CellSight.Tests;

public class EvaluationTests
{
    private static OperatingCurve Curve(double[] good, double[] defective) => new(
        good.Select(s => new ScoredSample("", "good", s)).Concat(defective.Select(s => new ScoredSample("", "scratch", s))));

    [Fact]
    public void Counts_escapes_and_overkill_and_rejects_a_score_equal_to_the_threshold()
    {
        var point = Curve(good: [0.1, 0.5, 0.6], defective: [0.4, 0.5, 0.9]).At(0.5);
        Assert.Equal((1, 3, 2, 3), (point.Escapes, point.Defective, point.Overkill, point.Good));
    }

    [Theory]
    [InlineData(0, 0.4, 0)]
    [InlineData(0.34, 0.5, 1)]
    public void Picks_the_highest_threshold_within_the_escape_limit(double limit, double threshold, int escapes)
    {
        var point = Curve(good: [0.1], defective: [0.4, 0.5, 0.9]).ForEscapeRate(limit);
        Assert.Equal((threshold, escapes), (point.Threshold, point.Escapes));
    }

    [Fact]
    public void Tied_scores_do_not_break_the_escape_limit() =>
        Assert.Equal(0, Curve(good: [0.1], defective: [0.4, 0.4, 0.4, 0.9]).ForEscapeRate(0.5).Escapes);

    [Fact]
    public void Wilson_interval_matches_published_values()
    {
        var (low, high) = Statistics.WilsonInterval(0, 10);
        Assert.Equal(0, low, 1e-9);
        Assert.Equal(0.2775, high, 1e-3);
    }

    [Fact]
    public void Monitor_alarms_only_above_the_control_limit()
    {
        var monitor = new RejectRateMonitor(baseline: 0.04, lotSize: 50); // limit 12.3%, so 7 of 50 alarms
        Assert.Equal(RateAlarm.None, AddLot(monitor, 6).Alarm);
        Assert.Equal(RateAlarm.AboveControlLimit, AddLot(monitor, 7).Alarm);
    }

    [Fact]
    public void Monitor_alarms_on_the_eighth_lot_in_a_row_above_baseline()
    {
        var monitor = new RejectRateMonitor(0.04, 50);
        var alarms = Enumerable.Range(0, 8).Select(_ => AddLot(monitor, 3).Alarm).ToList();
        Assert.All(alarms.Take(7), a => Assert.Equal(RateAlarm.None, a));
        Assert.Equal(RateAlarm.LongRunAboveBaseline, alarms[7]);
    }

    private static RatePoint AddLot(RejectRateMonitor monitor, int rejected) =>
        Enumerable.Range(0, monitor.LotSize).Select(i => monitor.Add(i < rejected)).ToList()[^1]!;

    [Fact]
    public void Store_keeps_results_after_reopening()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "results.db");
            using (var store = new ResultStore(path))
            {
                store.Add(new InspectionRecord(DateTimeOffset.UtcNow, "Coater", 1, Verdict.Reject, 0.9, 0.5, 12, ""));
                store.Add(new InspectionRecord(DateTimeOffset.UtcNow, "Coater", 2, Verdict.CheckCamera, null, 0.5, 3, "dark"));
            }
            using var reopened = new ResultStore(path);
            Assert.Equal(1, reopened.Count("Coater", Verdict.Reject));
            Assert.Equal(0, reopened.Count("Roll press", Verdict.Reject));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
