using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
using CellSight.Presentation;

namespace CellSight.Tests;

public sealed class ProductTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cellsight").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Product Taught()
    {
        var product = Product.Open(Path.Combine(_folder, "paper"));
        Paper.Teach(product);
        return product;
    }

    private static ProductStudy Study(Product product, InspectionParameters? parameters = null) =>
        ProductStudy.Run(parameters ?? product.Parameters, product.Photos, CancellationToken.None);

    /// <summary>Limits that find the hole in the paper and nothing else.</summary>
    private static readonly InspectionParameters Manual = new() { Automatic = false, SpotContrast = 0.8, LineContrast = 0.4, NormalGray = 50 };

    private static Verdict Judge(InspectionParameters parameters, GrayImage image) => new ProductInspector(parameters).Judge(image).Verdict;

    [Fact]
    public void Own_photos_teach_limits_that_separate_new_ones()
    {
        var product = Taught();
        var limits = Study(product).Inspector!.Parameters;
        product.Add(Paper.Picture(500), ScoredSample.GoodLabel, test: true);
        product.Add(Paper.Picture(501, hole: true), Product.DefectLabel, test: true);
        var study = Study(product);
        Assert.Equal(1, study.Count(test: true, defective: false, Verdict.Pass));
        Assert.Equal(1, study.Count(test: true, defective: true, Verdict.Reject));
        Assert.Equal(limits, study.Inspector!.Parameters); // test photos must not move the limits
        Assert.Equal(Verdict.Reject, study.Inspector.Judge(Paper.Picture(600, hole: true, holeLevel: 120)).Verdict); // fainter than taught
    }

    [Fact]
    public void Too_few_photos_teach_nothing_but_own_limits_still_work()
    {
        var product = Product.Open(Path.Combine(_folder, "paper"));
        product.Add(Paper.Picture(1, hole: true), Product.DefectLabel, test: false);
        Assert.Null(Study(product).Inspector);
        Assert.Equal(1, Study(product, Manual).Count(test: false, defective: true, Verdict.Reject));
    }

    [Fact]
    public void Overlapping_photos_never_let_a_taught_defect_pass()
    {
        var product = Taught();
        product.Add(Paper.Picture(700, hole: true, holeLevel: 230), ScoredSample.GoodLabel, test: false); // worse than every defect
        var study = Study(product);
        Assert.Equal(0, study.Count(test: false, defective: true, Verdict.Pass));
        Assert.Equal(1, study.Count(test: false, defective: false, Verdict.Reject));
    }

    [Theory]
    [InlineData(1.0, Verdict.Pass)]
    [InlineData(0.6, Verdict.CheckCamera)]
    [InlineData(4.0, Verdict.CheckCamera)] // a white table: the sheet is missing
    public void A_picture_far_from_the_normal_light_is_never_a_pass(double light, Verdict expected) =>
        Assert.Equal(expected, Judge(Manual, Paper.Picture(900, light: light)));

    [Fact]
    public void Gray_value_limits_reject_whatever_the_contrast_limits_say()
    {
        var blind = Manual with { SpotContrast = 5, LineContrast = 5 };
        var paper = Paper.Picture(1, hole: true); // paper 47 to 53, hole 150
        Assert.Equal(Verdict.Pass, Judge(blind, paper));
        Assert.Equal(Verdict.Reject, Judge(blind with { MaximumGray = 149 }, paper));
        Assert.Equal(Verdict.Pass, Judge(blind with { MaximumGray = 150 }, paper));
        Assert.Equal(Verdict.Pass, Judge(blind with { MinimumGray = 47 }, paper));
        Assert.Equal(Verdict.Reject, Judge(blind with { MinimumGray = 48 }, paper));
    }

    [Fact]
    public void Marks_below_the_smallest_size_are_ignored()
    {
        // The grey level limit alone, so that the mark is exactly the hole.
        var limits = Manual with { SpotContrast = 5, LineContrast = 5, MaximumGray = 100 };
        var paper = Paper.Picture(1, hole: true);
        const int size = Paper.HoleSize;
        Assert.Equal(Verdict.Reject, Judge(limits with { MinimumWidth = size, MinimumHeight = size, MinimumArea = size * size }, paper));
        Assert.Equal(Verdict.Pass, Judge(limits with { MinimumWidth = size + 1 }, paper));
        Assert.Equal(Verdict.Pass, Judge(limits with { MinimumHeight = size + 1 }, paper));
        Assert.Equal(Verdict.Pass, Judge(limits with { MinimumArea = size * size + 1 }, paper));
    }

    [Fact]
    public void Findings_and_verdict_always_agree()
    {
        for (var size = 1; size <= 60; size++)
        {
            var inspector = new ProductInspector(Manual with { MinimumArea = size });
            var judgement = inspector.Judge(Paper.Picture(size, hole: true));
            Assert.Equal(judgement.Verdict == Verdict.Reject, inspector.Findings(judgement).Count > 0);
        }
    }

    [Fact]
    public void Only_the_inspection_area_counts()
    {
        // A hole in the left part, which a border can leave out.
        var inspector = new ProductInspector(Manual);
        var (paper, hole) = Enumerable.Range(1, 50).Select(seed => Paper.Picture(seed, hole: true))
            .Select(p => (p, inspector.Findings(inspector.Judge(p))[0])).First(x => x.Item2.X is > 50 and < 120);
        Assert.Equal(Verdict.Pass, Judge(Manual with { SkipLeft = 0.4 }, paper));

        // With the hole inside the area, its position is still that in the whole picture.
        var smaller = new ProductInspector(Manual with { SkipLeft = 0.05, SkipTop = 0.05 });
        var found = smaller.Findings(smaller.Judge(paper))[0];
        Assert.Equal((hole.X, hole.Y), (found.X, found.Y));
    }

    [Fact]
    public void Products_keep_their_parameters_and_photos_after_a_restart()
    {
        var library = new ProductLibrary(_folder, TestSheets.PhotoSamples);
        library.Create("검은 종이 2", Manual).Add(Paper.Picture(1), ScoredSample.GoodLabel, test: true);
        Assert.Throws<ArgumentException>(() => library.Create("검은 종이 2", Manual));
        Assert.Throws<ArgumentException>(() => library.Create("../outside", Manual));

        var again = new ProductLibrary(_folder, TestSheets.PhotoSamples).Products.Single(p => p.Name == "검은 종이 2");
        Assert.Equal(Manual, again.Parameters);
        Assert.True(Assert.Single(again.Photos).IsTest);
    }

    [Fact]
    public void Photos_of_the_first_webcam_version_move_to_the_first_product()
    {
        var old = Product.Open(_folder); // the same layout, without a product folder
        old.Add(Paper.Picture(1), ScoredSample.GoodLabel, test: false);
        old.Add(Paper.Picture(2), ScoredSample.GoodLabel, test: true);
        var library = new ProductLibrary(_folder, TestSheets.PhotoSamples);
        Assert.Equal(2, library.Products.Single(p => p.Name == ProductLibrary.FirstProduct).Photos.Count);
        Assert.Equal(2, library.Products.Count);
    }

    [Fact]
    public void Damaged_parameters_are_an_error_and_not_replaced_by_defaults()
    {
        var folder = Path.Combine(_folder, "paper");
        Product.Open(folder).Save(Manual);
        File.WriteAllText(Path.Combine(folder, "parameters.json"), "{ \"SpotContrast\": ");
        Assert.Throws<InvalidDataException>(() => Product.Open(folder));
    }

    [Fact]
    public async Task Changing_a_number_changes_the_results_and_is_saved()
    {
        var library = new ProductLibrary(_folder, TestSheets.PhotoSamples);
        Paper.Teach(library.Products.Single(p => p.Name == ProductLibrary.FirstProduct));
        var page = new ProductsViewModel(library, TestSheets.Silent);
        await page.Studying;
        Assert.Contains("0 of 10 defective pass", page.TeachingText);
        var spot = Parameter("Spot");
        Assert.False(spot.IsEnabled);
        var taught = spot.Value;

        page.IsAutomatic = false;
        await page.Studying;
        Assert.True(spot.IsEnabled);
        Assert.Equal(taught, spot.Value); // own changes start from what the photos taught

        (spot.Value, Parameter("Line").Value) = (500, 500);
        await page.Studying;
        Assert.Contains("10 of 10 defective pass", page.TeachingText);
        Assert.Equal(10, page.Photos.Count(p => p.Verdict == "Escape"));
        Assert.Equal(5, new ProductLibrary(_folder, TestSheets.PhotoSamples)
            .Products.Single(p => p.Name == ProductLibrary.FirstProduct).Parameters.SpotContrast);

        page.NewName = "Copy";
        page.CreateProductCommand.Execute(null);
        await page.Studying;
        Assert.Equal(("Copy", 500m, 0), (page.SelectedProduct.Name, spot.Value, page.Photos.Count));

        page.SelectedProduct = page.Products.Single(p => p.Name == ProductLibrary.FirstProduct);
        Assert.Null(page.Inspector); // the other product's limits must not judge this one in the meantime
        await page.Studying;
        Assert.NotNull(page.Inspector);

        ParameterViewModel Parameter(string name) => page.Groups.SelectMany(g => g.Parameters).First(p => p.Name == name);
    }

    [Fact]
    public async Task Removing_the_last_photo_takes_back_its_teaching()
    {
        var library = new ProductLibrary(_folder, TestSheets.PhotoSamples);
        var page = new ProductsViewModel(library, TestSheets.Silent);
        for (var i = 0; i < ProductStudy.MinimumPerKind; i++)
        {
            Assert.True(page.Add(Paper.Picture(i), defective: false, test: false));
            Assert.True(page.Add(Paper.Picture(100 + i, hole: true), defective: true, test: false));
        }
        await page.Studying;
        Assert.NotNull(page.Inspector);
        Assert.True(page.RemoveLast());
        await page.Studying;
        Assert.Null(page.Inspector);
        Assert.Equal(2 * ProductStudy.MinimumPerKind - 1, page.Photos.Count);
    }
}
