using System.Text.Json;
using CellSight.Core.Data;
using CellSight.Core.Inspection;

namespace CellSight.Tests;

public class InspectionTests
{
    [Theory]
    [InlineData(28, 228)]
    [InlineData(28.25, 227.5)]
    [InlineData(31.7, 230.4)]
    public void Coating_edges_are_found_to_a_fraction_of_a_pixel(double top, double bottom)
    {
        var width = CoatingLocator.Locate(TestSheets.Flat(top, bottom)).Width;
        Assert.Equal(bottom - top, width.Pixels, 0.15);
        Assert.Equal(top, width.TopEdge, 0.15);
    }

    [Fact]
    public void An_image_without_a_sheet_is_an_error_and_never_a_pass()
    {
        var blank = new GrayImage(384, 256, new byte[384 * 256]);
        Assert.Throws<InspectionException>(() => new RuleInspector().Analyze(blank));
    }

    [Fact]
    public void Rules_accept_a_flat_sheet() =>
        Assert.True(new RuleInspector().Analyze(TestSheets.Flat()).Score < 0.2);

    [Fact]
    public void Rules_locate_a_pinhole()
    {
        var sheet = TestSheets.Flat(draw: (pixels, width) =>
        {
            for (var y = 100; y < 104; y++)
                for (var x = 200; x < 204; x++)
                    pixels[y * width + x] = 140;
        });
        var analysis = new RuleInspector().Analyze(sheet);
        var worst = FindingExtractor.Extract(analysis.Map, 1)[0];
        Assert.True(analysis.Score > 1);
        Assert.InRange(200, worst.X, worst.X + worst.Width);
        Assert.InRange(100, worst.Y, worst.Y + worst.Height);
    }

    [Fact]
    public void Rules_find_a_long_faint_scratch_but_not_a_spot_of_the_same_contrast()
    {
        const byte faint = 80; // 14% brighter than the coating
        var scratch = TestSheets.Flat(draw: (pixels, width) => Array.Fill(pixels, faint, 120 * width + 100, 60));
        var spot = TestSheets.Flat(draw: (pixels, width) => Array.Fill(pixels, faint, 120 * width + 100, 3));
        Assert.True(new RuleInspector().Analyze(scratch).Score > 1);
        Assert.True(new RuleInspector().Analyze(spot).Score < 1);
    }

    [Fact]
    public void Rules_find_a_chipped_edge()
    {
        var sheet = TestSheets.Flat(draw: (pixels, width) =>
        {
            for (var y = 28; y < 34; y++) Array.Fill(pixels, (byte)190, y * width + 150, 20);
        });
        Assert.True(new RuleInspector().Analyze(sheet).Score > 1);
    }

    [Fact]
    public void Findings_are_separate_groups_sorted_by_peak()
    {
        var map = new ScoreMap(5, 1, [0.9f, 0, 2, 1, 0]);
        var findings = FindingExtractor.Extract(map, 0.9f);
        Assert.Equal([(2, 2), (0, 1)], findings.Select(f => (f.X, f.Area)));
    }

    [Fact]
    public void A_dark_image_is_a_camera_problem_and_a_defect_is_not()
    {
        var dark = TestSheets.Flat(draw: (pixels, _) =>
        {
            for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)(pixels[i] * 0.7);
        });
        var defective = TestSheets.Flat(draw: (pixels, width) => Array.Fill(pixels, (byte)160, 120 * width + 100, 60));
        Assert.Contains("too low", Assert.Single(ImageHealthCheck.Measure(dark).Problems));
        Assert.True(ImageHealthCheck.Measure(defective).IsTrustworthy);
    }

    [Fact]
    public void Uneven_light_is_a_camera_problem()
    {
        var uneven = TestSheets.Flat(draw: (pixels, width) =>
        {
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = (byte)(pixels[i] * (1 + 0.25 * (2.0 * (i % width) / width - 1)));
        });
        var health = ImageHealthCheck.Measure(uneven);
        Assert.Equal(0.25, health.Shading, 0.02);
        Assert.Contains("uneven", Assert.Single(health.Problems));
    }

    [Fact]
    public void A_missing_sheet_is_a_camera_problem() =>
        Assert.False(ImageHealthCheck.Measure(new GrayImage(384, 256, new byte[384 * 256])).IsTrustworthy);

    private sealed record ParityCase(string File, double FirstPixel, double Score);

    [Fact]
    public void Network_gives_the_same_scores_as_the_Python_code()
    {
        using var network = new OnnxInspector(Path.Combine(TestSheets.Assets, "defectnet.onnx"));
        var cases = JsonSerializer.Deserialize<ParityCase[]>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "parity.json")))!;
        Assert.NotEmpty(cases);
        foreach (var expected in cases)
        {
            var image = GrayImage.Load(Path.Combine(TestSheets.Assets, "samples", "images", expected.File));
            Assert.Equal(expected.FirstPixel, OnnxInspector.Normalize(image)[0], 1e-6);
            Assert.Equal(expected.Score, network.Analyze(image).Score, 1e-3);
        }
    }

    [Fact]
    public void Network_rejects_an_unexpected_image_size()
    {
        using var network = new OnnxInspector(Path.Combine(TestSheets.Assets, "defectnet.onnx"));
        Assert.Throws<InspectionException>(() => network.Analyze(new GrayImage(8, 8, new byte[64])));
    }

    [Fact]
    public void Measured_widths_match_the_labels_of_the_samples()
    {
        foreach (var item in LabelledDataset.Load(Path.Combine(TestSheets.Assets, "samples")))
        {
            var width = CoatingLocator.Locate(GrayImage.Load(item.Path)).Width;
            Assert.Equal(item.CoatingWidthMm, width.Millimetres(0.05), 0.02);
        }
    }
}
