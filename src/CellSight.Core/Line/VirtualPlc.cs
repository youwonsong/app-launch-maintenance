using System.Net;
using FluentModbus;

namespace CellSight.Core.Line;

/// <summary>
/// Stands in for the PLC: moves a sheet under each camera once per cycle and works the reject gates.
/// It is a real Modbus TCP server, so the rest of the program cannot tell the difference.
/// </summary>
public sealed class VirtualPlc : IDisposable
{
    private const int SheetsFromCameraToGate = 3;
    private readonly ModbusTcpServer _server = new() { EnableRaisingEvents = false };
    private readonly RejectGate[] _gates;
    private readonly int[] _sheets;
    private readonly int[] _lastAnswered;
    private readonly TimeSpan _cycle;

    public VirtualPlc(IPEndPoint address, int stations, TimeSpan cycle)
    {
        _cycle = cycle;
        _gates = Enumerable.Range(0, stations).Select(_ => new RejectGate(SheetsFromCameraToGate)).ToArray();
        _sheets = new int[stations];
        _lastAnswered = new int[stations];
        _server.Start(address);
    }

    /// <summary>Station number and what its gate just did. Raised on the PLC's own task.</summary>
    public event Action<int, GateMove>? GateMoved;

    public async Task RunAsync(CancellationToken stop)
    {
        using var clock = new PeriodicTimer(TimeSpan.FromMilliseconds(5));
        var nextMove = DateTime.UtcNow + _cycle;
        while (await clock.WaitForNextTickAsync(stop))
        {
            for (var station = 0; station < _gates.Length; station++)
                ReadVerdict(station);
            if (DateTime.UtcNow < nextMove)
                continue;
            nextMove += _cycle;
            for (var station = 0; station < _gates.Length; station++)
                MoveLine(station);
        }
    }

    private void ReadVerdict(int station)
    {
        Verdict verdict;
        int sheet;
        lock (_server.Lock)
        {
            var registers = _server.GetHoldingRegisters();
            verdict = (Verdict)registers.GetBigEndian<short>(PlcRegisters.Address(station, PlcRegisters.VerdictCode));
            sheet = registers.GetBigEndian<short>(PlcRegisters.Address(station, PlcRegisters.VerdictSheet));
        }
        if (sheet == _lastAnswered[station])
            return;
        _lastAnswered[station] = sheet;
        _gates[station].Report(sheet, verdict);
    }

    private void MoveLine(int station)
    {
        var sheet = _sheets[station] = _sheets[station] % PlcRegisters.LastSheet + 1;
        lock (_server.Lock)
            _server.GetHoldingRegisters().SetBigEndian(PlcRegisters.Address(station, PlcRegisters.SheetAtCamera), (short)sheet);
        if (_gates[station].SheetAtCamera(sheet) is { } move)
            GateMoved?.Invoke(station, move);
    }

    public void Dispose() => _server.Dispose();
}
