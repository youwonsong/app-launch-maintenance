using System.Diagnostics;
using CellSight.Core;
using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;

const double MmPerPixel = 0.05;
const double TargetEscapeRate = 0.01;
string[] splits = [InspectorReport.ValidationSplit, "test", "test_shifted"];

if (args is not ["evaluate", var dataFolder, var modelPath, var reportPath])
{
    Console.Error.WriteLine("Usage: cellsight evaluate <data folder> <model.onnx> <report.json>");
    return 2;
}

using var network = new OnnxInspector(modelPath);
var datasets = splits.Select(split => (split, images: LabelledDataset.Load(Path.Combine(dataFolder, split))
    .Select(item => (item, image: GrayImage.Load(item.Path))).ToList())).ToList();

var reports = new List<InspectorReport>();
foreach (IInspector inspector in new IInspector[] { new RuleInspector(), network })
{
    var milliseconds = new List<double>();
    var scores = datasets.Select(d => new SplitScores(d.split, d.images.Select(x =>
    {
        var start = Stopwatch.GetTimestamp();
        var score = inspector.Analyze(x.image).Score;
        milliseconds.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return new ScoredSample(x.item.FileName, x.item.Label, score);
    }).ToList())).ToList();

    // The threshold comes from validation alone, so the test numbers stay honest.
    var threshold = new OperatingCurve(scores[0].Samples).ForEscapeRate(TargetEscapeRate).Threshold;
    var report = new InspectorReport(inspector.Name, threshold, Statistics.Median(milliseconds), scores);
    reports.Add(report);

    Console.WriteLine($"\n{inspector.Name}: threshold {threshold:F3}, median {report.MedianMilliseconds:F1} ms per image");
    foreach (var split in splits)
    {
        var point = report.Curve(split).At(threshold);
        Console.WriteLine($"  {split,-13} escapes {Rate(point.Escapes, point.Defective)}   overkill {Rate(point.Overkill, point.Good)}");
    }
    foreach (var group in scores.Single(s => s.Split == "test").Samples.Where(s => s.IsDefective).GroupBy(s => s.Label).OrderBy(g => g.Key))
        Console.WriteLine($"    test {group.Key,-12} missed {group.Count(s => s.Score < threshold)} of {group.Count()}");
}

Console.WriteLine("\nCoating width, measured minus true:");
foreach (var (split, images) in datasets)
{
    var errors = images
        .Select(x => CoatingLocator.Locate(x.image).Width.Millimetres(MmPerPixel) - x.item.CoatingWidthMm)
        .Select(e => e * 1000).ToList();
    var mean = errors.Average();
    var deviation = Math.Sqrt(errors.Average(e => (e - mean) * (e - mean)));
    Console.WriteLine($"  {split,-13} mean {mean:F2} um, standard deviation {deviation:F2} um, worst {errors.Max(Math.Abs):F2} um");
}

Console.WriteLine("\nImage health check, sheets flagged before inspection:");
foreach (var (split, images) in datasets)
{
    var health = images.Select(x => ImageHealthCheck.Measure(x.image)).ToList();
    Console.WriteLine($"  {split,-13} flagged {Rate(health.Count(h => !h.IsTrustworthy), health.Count)}   "
        + $"ranges: light {Range(h => h.LightLevel)}, shading {Range(h => h.Shading)}, "
        + $"blur {Range(h => h.EdgeBlurPixels)}, noise {Range(h => h.Noise)}");

    string Range(Func<ImageHealth, double> value) => $"{health.Min(value):F2}-{health.Max(value):F2}";
}

new EvaluationReport(TargetEscapeRate, reports).Save(reportPath);
Console.WriteLine($"\nWrote {reportPath}");
return 0;

static string Rate(int hits, int total)
{
    var (low, high) = Statistics.WilsonInterval(hits, total);
    return $"{hits,3}/{total} = {100.0 * hits / total:F1}% (95% CI {100 * low:F1}-{100 * high:F1}%)";
}
