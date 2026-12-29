using System.Globalization;

namespace CellSight.Core.Data;

public sealed record LabelledImage(string Path, string Label, double? CoatingWidthMm)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Reads a folder written by training/synth.py or coatingvision.py: images/ next to labels.csv.</summary>
public static class LabelledDataset
{
    private const string Header = "file,label,coating_width_mm";

    public static void SaveLabels(string folder, IEnumerable<LabelledImage> items) =>
        File.WriteAllLines(Path.Combine(folder, "labels.csv"), items
            .Select(i => string.Create(CultureInfo.InvariantCulture, $"{i.FileName},{i.Label},{i.CoatingWidthMm}"))
            .Prepend(Header));

    public static IReadOnlyList<LabelledImage> Load(string folder)
    {
        var csv = Path.Combine(folder, "labels.csv");
        var lines = File.ReadAllLines(csv);
        if (lines.Length == 0 || lines[0] != Header)
            throw new InvalidDataException($"'{csv}' must start with '{Header}'.");

        return lines.Skip(1).Where(line => line.Length > 0).Select(line =>
        {
            var cells = line.Split(',');
            if (cells.Length != 3)
                throw new InvalidDataException($"'{csv}' has a line without exactly three cells: {line}");
            return new LabelledImage(
                Path.Combine(folder, "images", cells[0]), cells[1],
                cells[2].Length == 0 ? null : double.Parse(cells[2], CultureInfo.InvariantCulture));
        }).ToList();
    }
}
