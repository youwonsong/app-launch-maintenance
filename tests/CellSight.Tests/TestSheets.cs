using CellSight.Core.Inspection;
using Serilog;

namespace CellSight.Tests;

internal static class TestSheets
{
    public static string Assets => Path.Combine(AppContext.BaseDirectory, "assets");
    public static string CoaterModel => Path.Combine(Assets, "models", "coater.onnx");
    public static string CoaterSamples => Path.Combine(Assets, "data", "coater", "samples");
    public static readonly ILogger Silent = new LoggerConfiguration().CreateLogger();

    /// <summary>A flat sheet: foil at 190, coating at 70, edges at the given sub-pixel rows.</summary>
    public static GrayImage Flat(double top = 28, double bottom = 228, Action<byte[], int>? draw = null)
    {
        const int width = 384, height = 256;
        var pixels = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var coating = Math.Clamp(y + 0.5 - top, 0, 1) * Math.Clamp(bottom - y + 0.5, 0, 1);
            Array.Fill(pixels, (byte)Math.Round(190 + (70 - 190) * coating), y * width, width);
        }
        draw?.Invoke(pixels, width);
        return new GrayImage(width, height, pixels);
    }
}

internal static class Until
{
    public static async Task True(Func<bool> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Nothing happened in time.");
            await Task.Delay(20);
        }
    }
}
