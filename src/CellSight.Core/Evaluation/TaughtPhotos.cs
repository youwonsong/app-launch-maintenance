using CellSight.Core.Data;
using CellSight.Core.Inspection;

namespace CellSight.Core.Evaluation;

/// <summary>What the user's own photos taught: when to reject, and how bright a normal picture is.</summary>
public sealed record Teaching(double Threshold, HealthLimits Health);

/// <summary>
/// The user's own photos, in two folders. Teaching photos set the threshold and the normal light level.
/// Test photos only measure the result, so the numbers stay honest.
/// </summary>
public sealed class TaughtPhotos
{
    public const string DefectLabel = "defect";
    public const int MinimumPerKind = 10;
    private const double TargetEscapeRate = 0.01;
    private const double LevelTolerance = 0.2;

    private sealed record Photo(LabelledImage Item, double Score, double Level);

    private readonly string _folder;
    private readonly Dictionary<bool, List<Photo>> _photos = [];
    private readonly Stack<bool> _added = new();

    public TaughtPhotos(string folder)
    {
        _folder = folder;
        foreach (var test in new[] { false, true })
        {
            Directory.CreateDirectory(Path.Combine(Folder(test), "images"));
            _photos[test] = !File.Exists(Path.Combine(Folder(test), "labels.csv")) ? [] : LabelledDataset.Load(Folder(test))
                .Where(item => File.Exists(item.Path)) // the user may have deleted a bad photo by hand
                .Select(item => Measure(item, GrayImage.Load(item.Path))).ToList();
        }
        Teach();
    }

    /// <summary>The same rules as on the line, set to find bright and dark marks on a surface without edges.</summary>
    public IInspector Inspector { get; } = new RuleInspector(new RuleLimits { FindDarkLines = true, HasFoilEdges = false });

    /// <summary>Null until there are enough teaching photos.</summary>
    public Teaching? Teaching { get; private set; }

    public bool CanRemoveLast => _added.Count > 0;

    public int Count(bool test, bool defective) => _photos[test].Count(p => IsDefective(p) == defective);

    /// <summary>Errors at the taught threshold. Null until the set holds good and defective photos.</summary>
    public OperatingPoint? Errors(bool test) =>
        Teaching is null || Count(test, false) == 0 || Count(test, true) == 0 ? null : Curve(test).At(Teaching.Threshold);

    public void Add(GrayImage image, bool defective, bool test)
    {
        var name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png";
        var item = new LabelledImage(
            Path.Combine(Folder(test), "images", name), defective ? DefectLabel : ScoredSample.GoodLabel, null);
        image.SavePng(item.Path);
        _photos[test].Add(Measure(item, image));
        _added.Push(test);
        SaveAndTeach(test);
    }

    /// <summary>Takes back the last photo added since the start, for a click on the wrong button.</summary>
    public void RemoveLast()
    {
        var test = _added.Pop();
        var last = _photos[test][^1];
        _photos[test].RemoveAt(_photos[test].Count - 1);
        SaveAndTeach(test);
        File.Delete(last.Item.Path);
    }

    private void SaveAndTeach(bool test)
    {
        LabelledDataset.SaveLabels(Folder(test), _photos[test].Select(p => p.Item));
        Teach();
    }

    private void Teach()
    {
        if (Count(false, false) < MinimumPerKind || Count(false, true) < MinimumPerKind)
        {
            Teaching = null;
            return;
        }
        // With few photos the next defect may well be fainter than the faintest one taught. So when there
        // is a gap between good and defective, the threshold goes in the middle of it.
        var catchesDefects = Curve(false).ForEscapeRate(TargetEscapeRate).Threshold;
        var worstGood = _photos[false].Where(p => !IsDefective(p)).Max(p => p.Score);
        Teaching = new Teaching(
            Math.Min(catchesDefects, (catchesDefects + worstGood) / 2),
            new HealthLimits
            {
                HasFoilEdges = false,
                FlagTooBright = true,
                LevelTolerance = LevelTolerance,
                // A completely black picture must not become the normal one.
                ReferenceLevel = Math.Max(1, Statistics.Median(_photos[false].Where(p => !IsDefective(p)).Select(p => p.Level))),
            });
    }

    private Photo Measure(LabelledImage item, GrayImage image) => new(
        item, Inspector.Analyze(image).Score, Statistics.Median(image.Pixels.Select(p => (double)p)));

    private OperatingCurve Curve(bool test) =>
        new(_photos[test].Select(p => new ScoredSample(p.Item.FileName, p.Item.Label, p.Score)));

    private string Folder(bool test) => Path.Combine(_folder, test ? "test" : InspectorReport.ValidationSplit);

    private static bool IsDefective(Photo photo) => photo.Item.Label != ScoredSample.GoodLabel;
}
