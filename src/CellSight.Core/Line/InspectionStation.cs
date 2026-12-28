using System.Diagnostics;
using System.Net.Sockets;
using CellSight.Core.Inspection;
using Serilog;

namespace CellSight.Core.Line;

/// <param name="Frame">Null when the camera gave no image.</param>
/// <param name="Milliseconds">From seeing the sheet number to having sent the verdict.</param>
public sealed record StationResult(
    int Sheet, Verdict Verdict, Frame? Frame, Judgement? Judgement, double Threshold, double Milliseconds, string Note);

/// <summary>
/// One camera position on the line. Its loop is the whole story of the program:
/// wait for a sheet, take a picture, judge it, tell the PLC, report the result.
/// </summary>
public sealed class InspectionStation(
    Recipe recipe, ICamera camera, IInspector inspector, double threshold, Func<PlcLink> openLink, ILogger log)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(1);

    public Recipe Recipe { get; } = recipe;

    /// <summary>Raised on the station's own task after every sheet.</summary>
    public event Action<StationResult>? Inspected;

    /// <summary>Runs until stopped. Losing the PLC is logged and followed by a new attempt to connect.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        while (true)
        {
            try
            {
                using var plc = openLink();
                plc.Connect();
                log.Information("{Station}: connected to the PLC", Recipe.Name);
                await InspectSheetsAsync(plc, stop);
            }
            catch (Exception e) when (e is IOException or SocketException or TimeoutException)
            {
                log.Error(e, "{Station}: lost the PLC, trying again", Recipe.Name);
                await Task.Delay(RetryInterval, stop);
            }
        }
    }

    private async Task InspectSheetsAsync(PlcLink plc, CancellationToken stop)
    {
        var last = plc.ReadSheetAtCamera(); // this one may be half way past the camera already
        while (true)
        {
            await Task.Delay(PollInterval, stop);
            var sheet = plc.ReadSheetAtCamera();
            if (sheet == last)
                continue;
            last = sheet;

            var start = Stopwatch.GetTimestamp();
            var result = Inspect(sheet);
            plc.SendVerdict(sheet, result.Verdict);
            Inspected?.Invoke(result with { Milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds });
        }
    }

    private StationResult Inspect(int sheet)
    {
        try
        {
            var frame = camera.Capture();
            var judgement = Judgement.Of(frame.Image, Recipe.Health, inspector, threshold);
            return new StationResult(sheet, judgement.Verdict, frame, judgement, threshold, 0,
                string.Join(", ", judgement.Health.Problems));
        }
        catch (CameraException e)
        {
            log.Warning(e, "{Station}: no image of sheet {Sheet}", Recipe.Name, sheet);
            return new StationResult(sheet, Verdict.CheckCamera, null, null, threshold, 0, e.Message);
        }
    }
}
