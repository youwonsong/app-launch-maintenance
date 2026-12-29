using CellSight.Core.Inspection;

namespace CellSight.Core.Line;

/// <summary>The answer for one sheet. The numbers are the codes sent to the PLC.</summary>
public enum Verdict
{
    None = 0,
    Pass = 1,
    Reject = 2,
    CheckCamera = 3,
}

public sealed record Judgement(Verdict Verdict, ImageHealth Health, Analysis? Analysis)
{
    /// <summary>Checks the camera first, then the sheet. Every problem on the way ends in "not a pass".</summary>
    public static Judgement Of(GrayImage image, HealthLimits limits, IInspector inspector, double threshold)
    {
        var health = ImageHealthCheck.Measure(image, limits);
        if (!health.IsTrustworthy)
            return new Judgement(Verdict.CheckCamera, health, null);
        try
        {
            var analysis = inspector.Analyze(image);
            return new Judgement(analysis.IsRejectedAt(threshold) ? Verdict.Reject : Verdict.Pass, health, analysis);
        }
        catch (InspectionException)
        {
            return new Judgement(Verdict.Reject, health, null);
        }
    }
}
