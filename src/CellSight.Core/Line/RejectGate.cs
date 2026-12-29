namespace CellSight.Core.Line;

/// <summary>What happened when a sheet reached the gate.</summary>
public sealed record GateMove(int Sheet, bool Diverted, string Reason);

/// <summary>
/// The PLC's rule for the reject gate, which stands a few sheets after the camera. A sheet goes
/// through only with a pass for exactly that sheet; a missing or late answer diverts it.
/// </summary>
public sealed class RejectGate(int sheetsFromCamera)
{
    private readonly Dictionary<int, Verdict> _waiting = [];

    public void Report(int sheet, Verdict verdict) => _waiting[sheet] = verdict;

    /// <summary>Call when a sheet arrives at the camera. Returns the move for the sheet now at the gate.</summary>
    public GateMove? SheetAtCamera(int sheet)
    {
        var atGate = sheet - sheetsFromCamera;
        if (atGate < 1)
            return null;
        _waiting.Remove(atGate, out var verdict);
        return verdict switch
        {
            Verdict.Pass => new GateMove(atGate, false, "pass"),
            Verdict.Reject => new GateMove(atGate, true, "defect"),
            Verdict.CheckCamera => new GateMove(atGate, true, "camera"),
            _ => new GateMove(atGate, true, "no answer"),
        };
    }
}
