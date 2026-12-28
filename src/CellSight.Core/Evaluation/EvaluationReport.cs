using System.Text.Json;

namespace CellSight.Core.Evaluation;

public sealed record SplitScores(string Split, IReadOnlyList<ScoredSample> Samples);

/// <summary>Scores of one inspector on every split, with the threshold chosen on validation only.</summary>
public sealed record InspectorReport(
    string Inspector, double Threshold, double MedianMilliseconds, IReadOnlyList<SplitScores> Splits)
{
    public const string ValidationSplit = "validation";

    public OperatingCurve Curve(string split) => new(Splits.Single(s => s.Split == split).Samples);
}

public sealed record EvaluationReport(double TargetEscapeRate, IReadOnlyList<InspectorReport> Inspectors)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static EvaluationReport Load(string path) =>
        JsonSerializer.Deserialize<EvaluationReport>(File.ReadAllText(path), Options)
        ?? throw new InvalidDataException($"'{path}' holds no evaluation report.");

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}
