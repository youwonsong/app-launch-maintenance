using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using CellSight.Core.Inspection;
using CellSight.Core.Line;

namespace CellSight.Tests;

public class LineTests
{
    [Theory]
    [InlineData(Verdict.Pass, false)]
    [InlineData(Verdict.Reject, true)]
    [InlineData(Verdict.CheckCamera, true)]
    public void Gate_acts_on_the_right_sheet(Verdict verdict, bool diverted)
    {
        var gate = new RejectGate(sheetsFromCamera: 2);
        Assert.Null(gate.SheetAtCamera(1));
        gate.Report(1, verdict);
        Assert.Null(gate.SheetAtCamera(2));
        var move = gate.SheetAtCamera(3)!;
        Assert.Equal((1, diverted), (move.Sheet, move.Diverted));
    }

    [Fact]
    public void Gate_diverts_a_sheet_without_an_answer()
    {
        var gate = new RejectGate(1);
        gate.Report(2, Verdict.Pass); // an answer for another sheet does not count
        Assert.True(gate.SheetAtCamera(2)!.Diverted);
        Assert.False(gate.SheetAtCamera(3)!.Diverted);
    }

    [Fact]
    public void A_dark_image_asks_for_a_camera_check_instead_of_a_reject()
    {
        var sheet = TestSheets.Flat();
        var dark = new GrayImage(sheet.Width, sheet.Height, Array.ConvertAll(sheet.Pixels, p => (byte)(p * 0.7)));
        Assert.Equal(Verdict.Pass, Judgement.Of(sheet, new HealthLimits(), new RuleInspector(), 1).Verdict);
        Assert.Equal(Verdict.CheckCamera, Judgement.Of(dark, new HealthLimits(), new RuleInspector(), 1).Verdict);
    }

    private sealed class FakeCamera : ICamera
    {
        public volatile bool Broken;
        public Frame Capture() => Broken ? throw new CameraException("unplugged") : new Frame(TestSheets.Flat(), "good");
    }

    /// <summary>Camera, inspection, Modbus TCP, PLC and gate together.</summary>
    [Fact]
    public async Task Sheets_pass_the_gate_until_the_camera_breaks()
    {
        var address = FreeAddress();
        var camera = new FakeCamera();
        using var plc = new VirtualPlc(address, stations: 1, TimeSpan.FromMilliseconds(100));
        var station = new InspectionStation(
            Recipe.All[0], camera, new RuleInspector(), 1, () => new PlcLink(address, 0), TestSheets.Silent);
        var moves = new ConcurrentQueue<GateMove>();
        plc.GateMoved += (_, move) => moves.Enqueue(move);

        using var stop = new CancellationTokenSource();
        var line = Task.WhenAll(Task.Run(() => station.RunAsync(stop.Token)), Task.Run(() => plc.RunAsync(stop.Token)));
        await Until(() => moves.Any(m => !m.Diverted));
        camera.Broken = true;
        await Until(() => moves.Any(m => m.Reason == "camera"));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => line);
    }

    [Fact]
    public async Task Without_a_PC_every_sheet_is_diverted()
    {
        using var plc = new VirtualPlc(FreeAddress(), stations: 1, TimeSpan.FromMilliseconds(20));
        var moves = new ConcurrentQueue<GateMove>();
        plc.GateMoved += (_, move) => moves.Enqueue(move);
        using var stop = new CancellationTokenSource();
        var running = Task.Run(() => plc.RunAsync(stop.Token));
        await Until(() => moves.Count >= 5);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.All(moves, m => Assert.Equal((true, "no answer"), (m.Diverted, m.Reason)));
    }

    private static IPEndPoint FreeAddress()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return (IPEndPoint)probe.LocalEndpoint;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Nothing happened within 15 seconds.");
            await Task.Delay(10);
        }
    }
}
