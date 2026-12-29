using OpenCvSharp;

namespace CellSight.Core.Inspection;

/// <summary>An 8-bit single-channel image, stored row by row.</summary>
public sealed class GrayImage
{
    public GrayImage(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0 || pixels.Length != width * height)
            throw new ArgumentException($"{pixels.Length} pixels do not fill a {width}x{height} image.");
        (Width, Height, Pixels) = (width, height, pixels);
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    /// <summary>Upper median, as in Statistics.Median, but counted instead of sorted, which is much faster.</summary>
    public byte MedianLevel()
    {
        Span<int> histogram = stackalloc int[256];
        foreach (var pixel in Pixels)
            histogram[pixel]++;
        var remaining = Pixels.Length / 2;
        var level = 0;
        while ((remaining -= histogram[level]) >= 0)
            level++;
        return (byte)level;
    }

    public static GrayImage Load(string path)
    {
        // Decoding from bytes also works for non-ASCII paths on Windows, where imread does not.
        using var mat = Cv2.ImDecode(File.ReadAllBytes(path), ImreadModes.Grayscale);
        if (mat.Empty())
            throw new InvalidDataException($"'{path}' is not an image that OpenCV can read.");
        return FromMat(mat);
    }

    /// <param name="mat">8-bit, one channel.</param>
    public static GrayImage FromMat(Mat mat)
    {
        mat.GetArray(out byte[] pixels);
        return new GrayImage(mat.Cols, mat.Rows, pixels);
    }

    public void SavePng(string path)
    {
        using var mat = Mat.FromPixelData(Height, Width, MatType.CV_8UC1, Pixels);
        Cv2.ImEncode(".png", mat, out var bytes);
        File.WriteAllBytes(path, bytes);
    }
}
