using CellSight.Core.Inspection;

namespace CellSight.Core.Line;

/// <summary>
/// Settings for one process. Id is also the name of its data folder and model file, so another process
/// needs an entry here, sample images and a trained model, but no new code.
/// </summary>
public sealed record Recipe(string Id, string Name, RuleLimits Rules, HealthLimits Health)
{
    public static readonly IReadOnlyList<Recipe> All =
    [
        new("coater", "Coater", new RuleLimits(), new HealthLimits()),
        new("roll_press", "Roll press",
            new RuleLimits { SpotContrast = 0.14, LineContrast = 0.10, FindDarkLines = true }, new HealthLimits()),
        // Real photos, taken close up: no foil in view, and brightness differs from run to run.
        new("coated_surface", "Coated surface (photos)",
            new RuleLimits { SpotContrast = 0.08, LineContrast = 0.0375, FindDarkLines = true, HasFoilEdges = false },
            new HealthLimits { HasFoilEdges = false, ReferenceLevel = 135, LevelTolerance = 0.2 }),
    ];
}
