using CellSight.Core.Inspection;

namespace CellSight.Core.Line;

public enum SheetState { Moving, JustStopped, AlreadyInspected }

/// <summary>
/// Takes the place of the PLC's "sheet is under the camera" when sheets are laid down by hand: the camera
/// runs all the time, and each sheet is inspected once, when the picture has stopped changing.
/// </summary>
public sealed class StillnessTrigger
{
    private const int StillPicturesNeeded = 4;
    private const int ChangedLevels = 15; // more than sensor noise
    private const int ChangedPixels = 8; // fewer than a small hole covers

    private GrayImage? _reference;
    private int _still;

    public SheetState Next(GrayImage image)
    {
        // Once inspected, the reference stays the inspected picture, so slow changes add up and are seen, too.
        if (_reference is null || HasChanged(_reference, image))
        {
            (_reference, _still) = (image, 0);
            return SheetState.Moving;
        }
        if (_still >= StillPicturesNeeded)
            return SheetState.AlreadyInspected;
        _reference = image;
        return ++_still == StillPicturesNeeded ? SheetState.JustStopped : SheetState.Moving;
    }

    private static bool HasChanged(GrayImage a, GrayImage b)
    {
        var changed = 0;
        for (var i = 0; i < a.Pixels.Length; i++)
            if (Math.Abs(a.Pixels[i] - b.Pixels[i]) > ChangedLevels)
                changed++;
        return changed > ChangedPixels;
    }
}
