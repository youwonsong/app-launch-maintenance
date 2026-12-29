using CellSight.Core.Inspection;

namespace CellSight.Core.Line;

/// <summary>
/// Judges pictures of one product by its parameters. The limits are in the parameters themselves, so the
/// threshold is always 1: "exactly at a limit".
/// </summary>
public sealed class ProductInspector(InspectionParameters parameters) : IInspector
{
    public const double Threshold = 1;
    private const int SearchSteps = 12;

    private readonly RuleInspector _rules = new(new RuleLimits
    {
        SpotContrast = parameters.SpotContrast,
        LineContrast = parameters.LineContrast,
        FindDarkLines = true,
        HasFoilEdges = false,
    });

    private readonly HealthLimits _health = new()
    {
        HasFoilEdges = false,
        FlagTooBright = true,
        LevelTolerance = parameters.LightTolerance,
        ReferenceLevel = Math.Max(1, parameters.NormalGray), // a black picture must not become the normal one
    };

    public InspectionParameters Parameters { get; } = parameters;
    public string Name => "Rules with the product's parameters";

    /// <summary>Checks the light and judges the sheet, both only inside the inspection area.</summary>
    public Judgement Judge(GrayImage image)
    {
        var area = Parameters.AreaIn(image);
        var judgement = Judgement.Of(Cut(image, area), _health, this, Threshold);
        return judgement.Analysis is { } analysis
            ? judgement with { Analysis = analysis with { Map = Uncut(analysis.Map, area, image) } }
            : judgement;
    }

    /// <summary>How suspicious the inspection area is, whatever the light. For choosing limits.</summary>
    public double ScoreOf(GrayImage image) => Analyze(Cut(image, Parameters.AreaIn(image))).Score;

    public int LevelOf(GrayImage image) => Cut(image, Parameters.AreaIn(image)).MedianLevel();

    /// <summary>The defects of a judged picture, worst first. Empty exactly when the sheet passes.</summary>
    public IReadOnlyList<Finding> Findings(Judgement judgement) =>
        judgement.Analysis is { } analysis ? BigFindings(analysis.Map, Threshold) : [];

    public Analysis Analyze(GrayImage image)
    {
        var map = _rules.Analyze(image).Map;
        for (var i = 0; i < map.Values.Length; i++)
        {
            double gray = image.Pixels[i];
            if (gray > Parameters.MaximumGray)
                map.Values[i] = Math.Max(map.Values[i], (float)(gray / Math.Max(1, Parameters.MaximumGray)));
            else if (gray < Parameters.MinimumGray)
                map.Values[i] = Math.Max(map.Values[i], (float)(2 - gray / Parameters.MinimumGray));
        }
        return new Analysis(Score(map), map);
    }

    /// <summary>
    /// The highest threshold at which a big enough defect is still found. Marks only grow when the threshold
    /// falls, so it can be found by halving. Trying 1 first makes score and findings agree exactly.
    /// </summary>
    private double Score(ScoreMap map)
    {
        double low = 0, high = map.Values.Max();
        if (BigFindings(map, high).Count > 0)
            return high;
        var next = high > Threshold ? Threshold : high / 2;
        for (var i = 0; i < SearchSteps; i++)
        {
            if (BigFindings(map, next).Count > 0) low = next;
            else high = next;
            next = (low + high) / 2;
        }
        return low;
    }

    private List<Finding> BigFindings(ScoreMap map, double threshold) =>
        FindingExtractor.Extract(map, threshold).Where(Parameters.IsBigEnough).ToList();

    private static GrayImage Cut(GrayImage image, PixelArea area)
    {
        var pixels = new byte[area.Width * area.Height];
        for (var y = 0; y < area.Height; y++)
            Array.Copy(image.Pixels, (area.Y + y) * image.Width + area.X, pixels, y * area.Width, area.Width);
        return new GrayImage(area.Width, area.Height, pixels);
    }

    private static ScoreMap Uncut(ScoreMap map, PixelArea area, GrayImage image)
    {
        var values = new float[image.Pixels.Length];
        for (var y = 0; y < area.Height; y++)
            Array.Copy(map.Values, y * area.Width, values, (area.Y + y) * image.Width + area.X, area.Width);
        return new ScoreMap(image.Width, image.Height, values);
    }
}
