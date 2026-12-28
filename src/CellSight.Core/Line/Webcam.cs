using CellSight.Core.Inspection;
using OpenCvSharp;

namespace CellSight.Core.Line;

/// <summary>Which of the camera's automatic functions could be switched off.</summary>
public sealed record LockResult(bool Light, bool Focus);

public interface IWebcam : ICamera, IDisposable
{
    /// <summary>
    /// Holds exposure and focus at their present values. A camera that keeps correcting itself hides light
    /// faults and makes the same sheet score differently every time.
    /// </summary>
    LockResult LockLightAndFocus();
}

/// <summary>A USB or built-in camera.</summary>
public sealed class Webcam : IWebcam
{
    public const int Width = 384;
    public const int Height = 256;

    private readonly VideoCapture _capture;

    /// <param name="number">0 is the first camera of the PC, often the one built into a laptop.</param>
    /// <exception cref="CameraException">There is no such camera, or another program is using it.</exception>
    public Webcam(int number) : this(
        // With DirectShow, unlike Windows' newer interface, OpenCV can hold exposure and focus where they are.
        new VideoCapture(number, OperatingSystem.IsWindows() ? VideoCaptureAPIs.DSHOW : VideoCaptureAPIs.ANY))
    {
        _capture.Set(VideoCaptureProperties.FrameWidth, 1280);
        _capture.Set(VideoCaptureProperties.FrameHeight, 720);
        _capture.Set(VideoCaptureProperties.BufferSize, 1); // otherwise the picture lags behind the sheet
    }

    /// <summary>Tests pass a video file here.</summary>
    internal Webcam(VideoCapture capture)
    {
        _capture = capture;
        if (capture.IsOpened())
            return;
        capture.Dispose();
        throw new CameraException("No camera answers under this number, or another program is using it.");
    }

    public Frame Capture()
    {
        using var photo = new Mat();
        if (!_capture.Read(photo) || photo.Empty())
            throw new CameraException("The camera does not answer.");
        return new Frame(Prepare(photo), Label: null);
    }

    public LockResult LockLightAndFocus()
    {
        // The value that means "manual" depends on the driver: 0 for DirectShow, 1 for Linux.
        var manual = OperatingSystem.IsWindows() ? 0 : 1;
        return new LockResult(
            _capture.Set(VideoCaptureProperties.AutoExposure, manual),
            _capture.Set(VideoCaptureProperties.AutoFocus, 0));
    }

    /// <summary>Cuts the largest centred 3:2 area and shrinks it, which also averages away sensor noise.</summary>
    private static GrayImage Prepare(Mat photo)
    {
        var width = Math.Min(photo.Width, photo.Height * Width / Height);
        var height = width * Height / Width;
        using var middle = new Mat(photo, new Rect((photo.Width - width) / 2, (photo.Height - height) / 2, width, height));
        using var gray = new Mat();
        if (middle.Channels() == 1)
            middle.CopyTo(gray);
        else
            Cv2.CvtColor(middle, gray, ColorConversionCodes.BGR2GRAY);
        using var small = new Mat();
        Cv2.Resize(gray, small, new Size(Width, Height), interpolation: InterpolationFlags.Area);
        return GrayImage.FromMat(small);
    }

    public void Dispose() => _capture.Dispose();
}
