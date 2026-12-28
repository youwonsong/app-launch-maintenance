using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace CellSight.Core.Inspection;

/// <summary>Runs the PyTorch network that training/train.py exported to ONNX.</summary>
public sealed class OnnxInspector : IInspector, IDisposable
{
    private readonly InferenceSession _session;
    private readonly int _height;
    private readonly int _width;

    public OnnxInspector(string modelPath)
    {
        _session = new InferenceSession(modelPath);
        var shape = _session.InputMetadata["image"].Dimensions; // batch, channel, height, width
        (_height, _width) = (shape[2], shape[3]);
        // The first run is many times slower than the rest. Better now than on the first sheet.
        Analyze(new GrayImage(_width, _height, new byte[_width * _height]));
    }

    public string Name => "Neural network (PyTorch)";

    public Analysis Analyze(GrayImage image)
    {
        if (image.Width != _width || image.Height != _height)
            throw new InspectionException(
                $"The network expects {_width}x{_height} images, not {image.Width}x{image.Height}.");

        var input = new DenseTensor<float>(Normalize(image), [1, 1, _height, _width]);
        using var outputs = _session.Run([NamedOnnxValue.CreateFromTensor("image", input)]);
        var probability = outputs[0].AsTensor<float>().ToArray();
        var map = Average3X3(probability, _width, _height);
        return new Analysis(map.Max(), new ScoreMap(_width, _height, map));
    }

    /// <summary>Must stay identical to normalize() in training/model.py. A test compares the two.</summary>
    public static float[] Normalize(GrayImage image)
    {
        var histogram = new int[256];
        foreach (var pixel in image.Pixels)
            histogram[pixel]++;
        int median = 0, seen = histogram[0];
        while (seen <= image.Pixels.Length / 2)
            seen += histogram[++median];

        var scale = Math.Max(median, 1f);
        return Array.ConvertAll(image.Pixels, p => p / scale - 1f);
    }

    /// <summary>Asks for agreement between neighbours, so one stray pixel cannot reject a sheet.</summary>
    private static float[] Average3X3(float[] values, int width, int height)
    {
        var result = new float[values.Length];
        for (var y = 1; y < height - 1; y++)
            for (var x = 1; x < width - 1; x++)
            {
                var sum = 0f;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                        sum += values[(y + dy) * width + x + dx];
                result[y * width + x] = sum / 9;
            }
        return result;
    }

    public void Dispose() => _session.Dispose();
}
