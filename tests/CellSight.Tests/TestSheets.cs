using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
using Serilog;

namespace CellSight.Tests;

internal static class TestSheets
{
    public static string Assets => Path.Combine(AppContext.BaseDirectory, "assets");
    public static string CoaterModel => Path.Combine(Assets, "models", "coater.onnx");
    public static string CoaterSamples => Path.Combine(Assets, "data", "coater", "samples");
    public static string PhotoSamples => Path.Combine(Assets, "data", "coated_surface", "samples");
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

/// <summary>Black paper with some grain, as a webcam would see it. A hole lets the light behind it through.</summary>
internal static class Paper
{
    public const int HoleSize = 4;

    public static GrayImage Picture(int seed, bool hole = false, double light = 1, byte holeLevel = 150)
    {
        var random = new Random(seed);
        var pixels = new byte[Webcam.Width * Webcam.Height];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)(light * (50 + random.Next(-3, 4)));
        var (left, top) = (random.Next(30, 340), random.Next(30, 210));
        for (var y = top; hole && y < top + HoleSize; y++)
            for (var x = left; x < left + HoleSize; x++)
                pixels[y * Webcam.Width + x] = holeLevel;
        return new GrayImage(Webcam.Width, Webcam.Height, pixels);
    }

    public static void Teach(Product product)
    {
        for (var i = 0; i < ProductStudy.MinimumPerKind; i++)
        {
            product.Add(Picture(i), ScoredSample.GoodLabel, test: false);
            product.Add(Picture(100 + i, hole: true), Product.DefectLabel, test: false);
        }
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
