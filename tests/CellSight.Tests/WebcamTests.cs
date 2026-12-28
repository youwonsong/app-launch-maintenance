using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
using CellSight.Presentation;
using OpenCvSharp;

namespace CellSight.Tests;

public sealed class WebcamTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cellsight").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Black paper with some grain; a hole lets the light behind it through.</summary>
    private static GrayImage Paper(int seed, bool hole = false, double light = 1)
    {
        var random = new Random(seed);
        var pixels = new byte[Webcam.Width * Webcam.Height];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)(light * (50 + random.Next(-3, 4)));
        var (left, top) = (random.Next(30, 340), random.Next(30, 210));
        for (var y = top; hole && y < top + 4; y++)
            for (var x = left; x < left + 4; x++)
                pixels[y * Webcam.Width + x] = 150;
        return new GrayImage(Webcam.Width, Webcam.Height, pixels);
    }

    private TaughtPhotos Taught()
    {
        var photos = new TaughtPhotos(_folder);
        for (var i = 0; i < TaughtPhotos.MinimumPerKind; i++)
        {
            Assert.Null(photos.Teaching);
            photos.Add(Paper(i), defective: false, test: false);
            photos.Add(Paper(100 + i, hole: true), defective: true, test: false);
        }
        return photos;
    }

    [Fact]
    public void Own_photos_teach_a_threshold_that_separates_new_ones()
    {
        var photos = Taught();
        var threshold = photos.Teaching!.Threshold;
        photos.Add(Paper(500), defective: false, test: true);
        photos.Add(Paper(501, hole: true), defective: true, test: true);
        Assert.Equal((0, 1, 0, 1), photos.Errors(test: true) is { } e ? (e.Escapes, e.Defective, e.Overkill, e.Good) : default);
        Assert.Equal(threshold, photos.Teaching.Threshold); // test photos must not move it
    }

    [Fact]
    public void A_defect_fainter_than_the_taught_ones_is_still_rejected()
    {
        var photos = Taught();
        var faint = Paper(600, hole: true);
        var softened = Array.ConvertAll(faint.Pixels, p => p > 100 ? (byte)(p - 30) : p);
        var score = photos.Inspector.Analyze(new GrayImage(faint.Width, faint.Height, softened)).Score;
        Assert.True(score >= photos.Teaching!.Threshold);
    }

    [Fact]
    public void Photos_are_still_there_after_a_restart()
    {
        var before = Taught();
        var after = new TaughtPhotos(_folder);
        Assert.Equal(before.Teaching, after.Teaching);
        Assert.False(after.CanRemoveLast);
    }

    [Fact]
    public void Removing_the_last_photo_takes_back_its_teaching()
    {
        var photos = Taught();
        photos.RemoveLast();
        Assert.Null(photos.Teaching);
        Assert.Equal(2 * TaughtPhotos.MinimumPerKind - 1, Directory.GetFiles(_folder, "*.png", SearchOption.AllDirectories).Length);
    }

    [Theory]
    [InlineData(1.0, Verdict.Pass)]
    [InlineData(0.6, Verdict.CheckCamera)]
    [InlineData(4.0, Verdict.CheckCamera)] // a white table: the sheet is missing
    public void A_picture_far_from_the_taught_light_is_never_a_pass(double light, Verdict expected)
    {
        var photos = Taught();
        var teaching = photos.Teaching!;
        Assert.Equal(expected, Judgement.Of(Paper(900, light: light), teaching.Health, photos.Inspector, teaching.Threshold).Verdict);
    }

    /// <summary>OpenCV reads a video file through the same class as a camera, so the real code runs.</summary>
    [Fact]
    public void Webcam_cuts_and_shrinks_pictures_and_reports_when_they_stop()
    {
        var path = Path.Combine(_folder, "video.avi");
        using (var writer = new VideoWriter(path, FourCC.MJPG, 10, new Size(1280, 720)))
        {
            Assert.True(writer.IsOpened());
            // Bright left and right borders lie outside the 3:2 area.
            using var picture = new Mat(720, 1280, MatType.CV_8UC3, Scalar.All(60));
            picture[new Rect(0, 0, 90, 720)].SetTo(Scalar.All(250));
            picture[new Rect(1190, 0, 90, 720)].SetTo(Scalar.All(250));
            writer.Write(picture);
        }
        using var camera = new Webcam(new VideoCapture(path, VideoCaptureAPIs.OPENCV_MJPEG));
        var image = camera.Capture().Image;
        Assert.Equal((Webcam.Width, Webcam.Height), (image.Width, image.Height));
        Assert.All(image.Pixels, p => Assert.InRange(p, 50, 70));
        Assert.Throws<CameraException>(() => camera.Capture());
    }

    [Fact]
    public void Each_sheet_is_inspected_once_when_it_stops()
    {
        var trigger = new StillnessTrigger();
        var (first, second) = (Paper(1, hole: true), Paper(2, hole: true));
        List<SheetState> States(GrayImage image, int count) => Enumerable.Range(0, count).Select(_ => trigger.Next(image)).ToList();

        Assert.Single(States(first, 10), SheetState.JustStopped);
        Assert.Equal(SheetState.Moving, trigger.Next(second)); // the same paper with its hole elsewhere is a new sheet
        Assert.Single(States(second, 10), SheetState.JustStopped);

        for (var i = 0; i < 10; i++) // a hand that keeps moving
            Assert.Equal(SheetState.Moving, trigger.Next(Paper(10 + i, hole: true)));
    }

    [Fact]
    public void Sensor_noise_does_not_count_as_movement()
    {
        var trigger = new StillnessTrigger();
        var states = Enumerable.Range(0, 10).Select(i => trigger.Next(Paper(i))).ToList();
        Assert.Single(states, SheetState.JustStopped);
        Assert.Equal(SheetState.AlreadyInspected, states[^1]);
    }

    private sealed class FakeWebcam : IWebcam
    {
        public volatile bool Broken;
        public volatile bool Hole;
        public volatile bool Disposed;
        public Frame Capture() => Broken ? throw new CameraException("unplugged") : new Frame(Paper(7, Hole), null);
        public LockResult LockLightAndFocus() => new(true, false);
        public void Dispose() => Disposed = true;
    }

    // Without a window the page is updated on another thread than the test's. These tests therefore wait
    // for VerdictText, which the page sets after the properties that are checked next.
    [Fact]
    public async Task Page_judges_live_and_clears_the_verdict_when_the_camera_breaks()
    {
        var camera = new FakeWebcam();
        using var page = new WebcamViewModel(Taught(), _ => camera, TestSheets.Silent);
        await page.ToggleCameraCommand.ExecuteAsync(null);
        await Until.True(() => page.VerdictText.Contains("PASS"));
        page.LockCommand.Execute(null);
        await Until.True(() => page.Status.StartsWith("Light is locked"));

        camera.Hole = true;
        await Until.True(() => page.VerdictText.Contains("REJECT"));
        // The line filter may add specks around the hole, so only the worst finding is certain to be the hole.
        Assert.InRange(page.Findings[0].Area, 16, 40);

        camera.Broken = true;
        await Until.True(() => page.VerdictText == "Camera is off");
        Assert.Contains("unplugged", page.Status);
        Assert.False(page.IsRunning);
        Assert.False(page.SaveGoodCommand.CanExecute(null));
        Assert.True(camera.Disposed);
    }

    [Fact]
    public async Task Page_says_not_taught_until_there_are_enough_photos()
    {
        using var page = new WebcamViewModel(new TaughtPhotos(_folder), _ => new FakeWebcam(), TestSheets.Silent);
        await page.ToggleCameraCommand.ExecuteAsync(null);
        await Until.True(() => page.VerdictText == "NOT TAUGHT YET");
        Assert.True(page.SaveGoodCommand.CanExecute(null));
        page.SaveGoodCommand.Execute(null);
        Assert.False(page.SaveGoodCommand.CanExecute(null)); // the same picture again would teach nothing
        Assert.StartsWith("1 good, 0 defective", page.TeachingText);
        await page.StopAsync();
    }
}
