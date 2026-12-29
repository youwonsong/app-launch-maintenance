using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;

namespace CellSight.Core.Line;

/// <param name="Label">What is really on the sheet. Only a simulated camera knows.</param>
public sealed record Frame(GrayImage Image, string? Label);

public sealed class CameraException(string message) : Exception(message);

/// <summary>A webcam or an industrial camera would be another implementation.</summary>
public interface ICamera
{
    /// <exception cref="CameraException">No image could be taken.</exception>
    Frame Capture();
}

/// <summary>Plays back sample sheets, and can be told to misbehave the way real cameras and lights do.</summary>
public sealed class SimulatedCamera : ICamera
{
    public const double NormalDefectRate = 0.04;
    public const double RaisedDefectRate = 0.20;

    private readonly Frame[] _good;
    private readonly Frame[] _defective;
    private readonly Random _random;

    public SimulatedCamera(string samplesFolder, HealthLimits limits, Random random)
    {
        var frames = LabelledDataset.Load(samplesFolder)
            .Select(item => new Frame(GrayImage.Load(item.Path), item.Label))
            .Where(frame => ImageHealthCheck.Measure(frame.Image, limits).IsTrustworthy)
            .ToLookup(frame => frame.Label != ScoredSample.GoodLabel);
        (_good, _defective, _random) = (frames[false].ToArray(), frames[true].ToArray(), random);
    }

    // Set by the user interface while the station's own task calls Capture.
    public volatile bool MoreDefects;
    public volatile bool LightIsDim;
    public volatile bool Disconnected;

    public Frame Capture()
    {
        if (Disconnected)
            throw new CameraException("The camera does not answer.");
        var pool = _random.NextDouble() < (MoreDefects ? RaisedDefectRate : NormalDefectRate) ? _defective : _good;
        var frame = pool[_random.Next(pool.Length)];
        if (!LightIsDim)
            return frame;
        var dimmed = Array.ConvertAll(frame.Image.Pixels, p => (byte)(p * 0.7));
        return frame with { Image = new GrayImage(frame.Image.Width, frame.Image.Height, dimmed) };
    }
}
