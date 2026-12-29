using CellSight.Core.Inspection;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CellSight.Presentation;

/// <summary>One number on the parameter page. Get and Set translate between the page's unit and the parameter.</summary>
public sealed partial class ParameterViewModel : ObservableObject
{
    public required string Name { get; init; }
    public required string Unit { get; init; }
    public decimal Minimum { get; init; }
    public required decimal Maximum { get; init; }
    public decimal Step { get; init; } = 1;
    public required Func<InspectionParameters, decimal> Get { get; init; }
    public required Func<InspectionParameters, decimal, InspectionParameters> Set { get; init; }

    /// <summary>Set by the program, not by the operator, while the limits are automatic.</summary>
    public bool FollowsPhotos { get; init; }

    [ObservableProperty] private decimal _value;
    [ObservableProperty] private bool _isEnabled = true;
}

public sealed record ParameterGroup(string Title, string Help, IReadOnlyList<ParameterViewModel> Parameters)
{
    public static IReadOnlyList<ParameterGroup> All() =>
    [
        new("Contrast", "How much a mark must differ from its surroundings.",
        [
            Percent("Spot", 500, p => p.SpotContrast, (p, v) => p with { SpotContrast = v }, minimum: 0.1m, step: 0.5m, automatic: true),
            Percent("Line", 500, p => p.LineContrast, (p, v) => p with { LineContrast = v }, minimum: 0.1m, step: 0.5m, automatic: true),
        ]),
        new("Gray value (GV)", "Pixels darker or brighter than this are a defect. 0 and 255 switch it off.",
        [
            Whole("Minimum", "GV", 0, 255, p => p.MinimumGray, (p, v) => p with { MinimumGray = v }),
            Whole("Maximum", "GV", 0, 255, p => p.MaximumGray, (p, v) => p with { MaximumGray = v }),
        ]),
        new("Smallest defect", "A mark must reach all three sizes. Smaller ones are ignored.",
        [
            Whole("Width", "px", 1, 100, p => p.MinimumWidth, (p, v) => p with { MinimumWidth = v }),
            Whole("Height", "px", 1, 100, p => p.MinimumHeight, (p, v) => p with { MinimumHeight = v }),
            Whole("Area", "px", 1, 5000, p => p.MinimumArea, (p, v) => p with { MinimumArea = v }),
        ]),
        new("Inspection area (ROI)", "Borders of the picture to leave out.",
        [
            Percent("Left", 45, p => p.SkipLeft, (p, v) => p with { SkipLeft = v }),
            Percent("Right", 45, p => p.SkipRight, (p, v) => p with { SkipRight = v }),
            Percent("Top", 45, p => p.SkipTop, (p, v) => p with { SkipTop = v }),
            Percent("Bottom", 45, p => p.SkipBottom, (p, v) => p with { SkipBottom = v }),
        ]),
        new("Light check", "Outside this range the sheet is not judged: check camera.",
        [
            Whole("Normal level", "GV", 1, 255, p => p.NormalGray, (p, v) => p with { NormalGray = v }, automatic: true),
            Percent("Tolerance", 90, p => p.LightTolerance, (p, v) => p with { LightTolerance = v }, minimum: 1),
        ]),
    ];

    private static ParameterViewModel Whole(
        string name, string unit, int minimum, int maximum,
        Func<InspectionParameters, int> get, Func<InspectionParameters, int, InspectionParameters> set, bool automatic = false) => new()
    {
        Name = name, Unit = unit, Minimum = minimum, Maximum = maximum, FollowsPhotos = automatic,
        Get = p => get(p), Set = (p, v) => set(p, (int)v),
    };

    private static ParameterViewModel Percent(
        string name, decimal maximum, Func<InspectionParameters, double> get, Func<InspectionParameters, double, InspectionParameters> set,
        decimal minimum = 0, decimal step = 1, bool automatic = false) => new()
    {
        Name = name, Unit = "%", Minimum = minimum, Maximum = maximum, Step = step, FollowsPhotos = automatic,
        Get = p => Math.Round((decimal)get(p) * 100, 1), Set = (p, v) => set(p, (double)v / 100),
    };
}
