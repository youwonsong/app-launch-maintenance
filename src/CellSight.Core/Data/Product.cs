using System.Text.Json;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;

namespace CellSight.Core.Data;

/// <param name="IsTest">Test photos only measure the result; teaching photos may set the limits.</param>
public sealed record ProductPhoto(LabelledImage Item, GrayImage Image, bool IsTest)
{
    public bool IsDefective => Item.Label != ScoredSample.GoodLabel;
}

/// <summary>One product: a folder with its parameters and the user's own photos of it.</summary>
public sealed class Product
{
    public const string DefectLabel = "defect";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string _folder;
    private readonly List<ProductPhoto> _photos = [];

    private Product(string folder) => _folder = folder;

    public string Name => Path.GetFileName(_folder);
    public InspectionParameters Parameters { get; private set; } = new();
    public IReadOnlyList<ProductPhoto> Photos => _photos;

    private string ParameterFile => Path.Combine(_folder, "parameters.json");

    public static Product Open(string folder)
    {
        var product = new Product(folder);
        foreach (var test in new[] { false, true })
        {
            var photos = product.PhotoFolder(test);
            Directory.CreateDirectory(Path.Combine(photos, "images"));
            if (File.Exists(Path.Combine(photos, "labels.csv")))
                product._photos.AddRange(LabelledDataset.Load(photos)
                    .Where(item => File.Exists(item.Path)) // the user may have deleted a bad photo by hand
                    .Select(item => new ProductPhoto(item, GrayImage.Load(item.Path), test)));
        }
        if (File.Exists(product.ParameterFile))
            product.Parameters = Read(product.ParameterFile);
        return product;
    }

    public void Save(InspectionParameters parameters)
    {
        // Through a second file, so that a crash cannot leave half a file behind.
        var draft = ParameterFile + ".new";
        File.WriteAllText(draft, JsonSerializer.Serialize(parameters, Options));
        File.Move(draft, ParameterFile, overwrite: true);
        Parameters = parameters;
    }

    public ProductPhoto Add(GrayImage image, string label, bool test)
    {
        var name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff") + ".png";
        var photo = new ProductPhoto(new LabelledImage(Path.Combine(PhotoFolder(test), "images", name), label, null), image, test);
        image.SavePng(photo.Item.Path);
        _photos.Add(photo);
        SaveLabels(test);
        return photo;
    }

    public void Remove(ProductPhoto photo)
    {
        _photos.Remove(photo);
        SaveLabels(photo.IsTest);
        File.Delete(photo.Item.Path);
    }

    private void SaveLabels(bool test) =>
        LabelledDataset.SaveLabels(PhotoFolder(test), _photos.Where(p => p.IsTest == test).Select(p => p.Item));

    private string PhotoFolder(bool test) => Path.Combine(_folder, test ? "test" : InspectorReport.ValidationSplit);

    private static InspectionParameters Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<InspectionParameters>(File.ReadAllText(path))
                ?? throw new JsonException("The file is empty.");
        }
        catch (JsonException e)
        {
            // Carrying on with other limits than the saved ones could pass bad sheets.
            throw new InvalidDataException($"'{path}' cannot be read. Repair or delete it. {e.Message}", e);
        }
    }
}

/// <summary>All products, one folder each.</summary>
public sealed class ProductLibrary
{
    public const string FirstProduct = "Black paper";
    public const string SampleProduct = "Sample coating photos";

    private readonly string _folder;

    /// <param name="samples">Pictures for a ready-made product, to try the parameters without a camera.</param>
    public ProductLibrary(string folder, string samples)
    {
        _folder = folder;
        var first = Path.Combine(folder, FirstProduct);
        if (!Directory.Exists(first))
        {
            Directory.CreateDirectory(first);
            // The first webcam version had no products and kept its photos directly in this folder.
            foreach (var old in new[] { InspectorReport.ValidationSplit, "test" }.Where(o => Directory.Exists(Path.Combine(folder, o))))
                Directory.Move(Path.Combine(folder, old), Path.Combine(first, old));
        }
        if (!Directory.Exists(Path.Combine(folder, SampleProduct)))
            CopySamples(samples);
        Products = Directory.GetDirectories(folder).Order().Select(Product.Open).ToList();
    }

    public List<Product> Products { get; }

    /// <exception cref="ArgumentException">The name is empty, taken, or not fit for a folder.</exception>
    public Product Create(string name, InspectionParameters parameters)
    {
        name = name.Trim();
        if (name.Length is 0 or > 60 || !name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_'))
            throw new ArgumentException("A product name may hold letters, digits, spaces, - and _.");
        if (Directory.Exists(Path.Combine(_folder, name)))
            throw new ArgumentException($"There is already a product called '{name}'.");
        var product = Product.Open(Path.Combine(_folder, name));
        product.Save(parameters);
        Products.Add(product);
        return product;
    }

    private void CopySamples(string samples)
    {
        var product = Product.Open(Path.Combine(_folder, SampleProduct));
        // The sample photos come from several runs with different light.
        product.Save(new InspectionParameters { LightTolerance = 0.4 });
        foreach (var kind in LabelledDataset.Load(samples).GroupBy(item => item.Label == ScoredSample.GoodLabel))
            foreach (var (i, item) in kind.Index())
                product.Add(GrayImage.Load(item.Path), item.Label, test: i % 2 == 1);
    }
}
