using CellSight.Core.Data;
using CellSight.Core.Inspection;
using CellSight.Core.Line;

namespace CellSight.Core.Evaluation;

/// <summary>What one set of parameters does to all photos of a product.</summary>
/// <param name="Inspector">Null while automatic limits have too few teaching photos to go by.</param>
/// <param name="Judgements">Empty without an inspector.</param>
public sealed record ProductStudy(ProductInspector? Inspector, IReadOnlyDictionary<ProductPhoto, Judgement> Judgements)
{
    public const int MinimumPerKind = 10;
    private const double TargetEscapeRate = 0.01;
    private const double HighestContrast = 5; // what the parameter page can show

    public int Count(bool test, bool defective, Verdict verdict) =>
        Judgements.Count(j => j.Key.IsTest == test && j.Key.IsDefective == defective && j.Value.Verdict == verdict);

    public static ProductStudy Run(InspectionParameters parameters, IReadOnlyList<ProductPhoto> photos, CancellationToken stop)
    {
        if (parameters.Automatic)
        {
            var teaching = photos.Where(p => !p.IsTest).ToList();
            if (teaching.Count(p => p.IsDefective) < MinimumPerKind || teaching.Count(p => !p.IsDefective) < MinimumPerKind)
                return new ProductStudy(null, new Dictionary<ProductPhoto, Judgement>());
            parameters = Teach(parameters, teaching, stop);
        }
        var inspector = new ProductInspector(parameters);
        return new ProductStudy(inspector, ForEach(photos, stop, inspector.Judge));
    }

    private static InspectionParameters Teach(InspectionParameters parameters, List<ProductPhoto> teaching, CancellationToken stop)
    {
        // Without the grey level limits, because those are the user's own and are not scaled.
        var start = new InspectionParameters();
        var measuring = new ProductInspector(parameters with
        {
            SpotContrast = start.SpotContrast, LineContrast = start.LineContrast, MinimumGray = 0, MaximumGray = 255,
        });
        var scores = ForEach(teaching, stop, measuring.ScoreOf);
        var catchesDefects = new OperatingCurve(scores.Select(s => new ScoredSample(s.Key.Item.FileName, s.Key.Item.Label, s.Value)))
            .ForEscapeRate(TargetEscapeRate).Threshold;
        var worstGood = scores.Where(s => !s.Key.IsDefective).Max(s => s.Value);
        // With few photos the next defect may well be fainter than the faintest one taught. So when there
        // is a gap between good and defective, the limit goes in the middle of it.
        var limit = Math.Min(catchesDefects, (catchesDefects + worstGood) / 2);
        limit *= 0.9999; // rounding must not let the faintest taught defect pass

        return parameters with
        {
            SpotContrast = Math.Clamp(start.SpotContrast * limit, 0.001, HighestContrast),
            LineContrast = Math.Clamp(start.LineContrast * limit, 0.001, HighestContrast),
            NormalGray = (int)Statistics.Median(teaching.Where(p => !p.IsDefective).Select(p => (double)measuring.LevelOf(p.Image))),
        };
    }

    private static Dictionary<ProductPhoto, T> ForEach<T>(IReadOnlyList<ProductPhoto> photos, CancellationToken stop, Func<GrayImage, T> work) =>
        photos.AsParallel().WithCancellation(stop).Select(p => (p, result: work(p.Image))).ToDictionary(x => x.p, x => x.result);
}
