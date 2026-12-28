using System.Net;
using FluentModbus;

namespace CellSight.Core.Line;

/// <summary>
/// The registers shared with the PLC over Modbus TCP. Every station has its own block of ten.
/// The PLC writes the sheet number when a sheet is under the camera; the PC answers with the verdict
/// and the number of the sheet that it belongs to.
/// </summary>
public static class PlcRegisters
{
    public const int BlockSize = 10;
    public const int SheetAtCamera = 0;
    public const int VerdictCode = 1;
    public const int VerdictSheet = 2;

    /// <summary>Registers hold 16 bits, so the PLC counts 1 to this number and starts again.</summary>
    public const int LastSheet = 30_000;

    public static int Address(int station, int register) => station * BlockSize + register;
}

/// <summary>The PC's side of the link for one station. Works the same with a real PLC's address.</summary>
public sealed class PlcLink(IPEndPoint plc, int station) : IDisposable
{
    private const int UnitId = 0;
    private readonly ModbusTcpClient _client = new() { ConnectTimeout = 1000, ReadTimeout = 1000, WriteTimeout = 1000 };

    public void Connect() => _client.Connect(plc, ModbusEndianness.BigEndian);

    /// <summary>Number of the sheet under the camera; 0 before the first one.</summary>
    public int ReadSheetAtCamera() =>
        _client.ReadHoldingRegisters<short>(UnitId, PlcRegisters.Address(station, PlcRegisters.SheetAtCamera), 1)[0];

    /// <summary>Sends verdict and sheet number in one message, so the PLC never sees a mismatched pair.</summary>
    public void SendVerdict(int sheet, Verdict verdict) =>
        _client.WriteMultipleRegisters(
            UnitId, PlcRegisters.Address(station, PlcRegisters.VerdictCode), new[] { (short)verdict, (short)sheet });

    public void Dispose() => _client.Dispose();
}
