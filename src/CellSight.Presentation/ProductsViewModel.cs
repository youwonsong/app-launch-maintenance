using System.Collections.ObjectModel;
using CellSight.Core.Data;
using CellSight.Core.Evaluation;
using CellSight.Core.Inspection;
using CellSight.Core.Line;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace CellSight.Presentation;

/// <summary>One photo in the list, with what the present parameters say about it.</summary>
public sealed partial class PhotoViewModel(ProductPhoto photo) : ObservableObject
{
    public ProductPhoto Photo { get; } = photo;
    public string Title => $"{(Photo.IsTest ? "Test" : "Teaching")}, {Photo.Item.Label.Replace('_', ' ')}";

    [ObservableProperty] private Judgement? _judgement;
    [ObservableProperty] private string _verdict = "";
    [ObservableProperty] private bool _isWrong;

    public void Show(Judgement? judgement)
    {
        Judgement = judgement;
        (Verdict, IsWrong) = (judgement?.Verdict, Photo.IsDefective) switch
        {
            (null, _) => ("", false),
            (Core.Line.Verdict.CheckCamera, _) => ("Check camera", false),
            (Core.Line.Verdict.Pass, true) => ("Escape", true),
            (Core.Line.Verdict.Pass, false) => ("Pass", false),
            (_, true) => ("Reject", false),
            (_, false) => ("Overkill", true),
        };
    }
}

/// <summary>
/// The parameter page. Every change is saved with the product and tried at once on all of its photos,
/// and the webcam page judges with the same parameters.
/// </summary>
public sealed partial class ProductsViewModel : ObservableObject
{
    private readonly ProductLibrary _library;
    private readonly ILogger _log;
    private readonly Stack<(Product Product, ProductPhoto Photo)> _added = new();
    private InspectionParameters _parameters = new();
    private CancellationTokenSource _outdated = new();
    private volatile ProductInspector? _inspector;
    private bool _isLoading;

    public ProductsViewModel(ProductLibrary library, ILogger log)
    {
        (_library, _log) = (library, log);
        Products = new ObservableCollection<Product>(library.Products);
        foreach (var parameter in Groups.SelectMany(g => g.Parameters))
            parameter.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(ParameterViewModel.Value) && !_isLoading)
                    Change(parameter.Set(_parameters, parameter.Value));
            };
        _selectedProduct = Products.First(p => p.Name == ProductLibrary.FirstProduct);
        Load();
    }

    public ObservableCollection<Product> Products { get; }
    public ObservableCollection<PhotoViewModel> Photos { get; } = [];
    public IReadOnlyList<ParameterGroup> Groups { get; } = ParameterGroup.All();

    /// <summary>Judges with the present parameters. Null while there is nothing to judge with. Read by the camera's task.</summary>
    public ProductInspector? Inspector => _inspector;

    /// <summary>Finished when the results on the page belong to the parameters on the page.</summary>
    public Task Studying { get; private set; } = Task.CompletedTask;

    [ObservableProperty] private Product _selectedProduct;
    [ObservableProperty] private PhotoViewModel? _selectedPhoto;
    [ObservableProperty] private bool _isAutomatic;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _status = "";

    [ObservableProperty] private bool _isUpdating;
    [ObservableProperty] private string _teachingText = "";
    [ObservableProperty] private string _testText = "";
    [ObservableProperty] private IReadOnlyList<Finding> _findings = [];
    [ObservableProperty] private PixelArea? _area;
    [ObservableProperty] private string _verdictText = "";
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private bool _isRejected;
    [ObservableProperty] private bool _needsCameraCheck = true;

    public static string Verdict(Judgement? judgement) => judgement?.Verdict switch
    {
        null => "NOT TAUGHT YET",
        Core.Line.Verdict.Pass => "✓ PASS",
        Core.Line.Verdict.Reject => "✕ REJECT",
        _ => "⚠ CHECK CAMERA",
    };

    public static string Detail(Judgement? judgement, IReadOnlyList<Finding> findings) => judgement switch
    {
        null => $"Save at least {ProductStudy.MinimumPerKind} good and {ProductStudy.MinimumPerKind} defective teaching photos, "
            + "or switch off the automatic limits and set them yourself.",
        { Analysis: { } analysis } => $"Score {analysis.Score:F2}, rejected from {ProductInspector.Threshold:F2}"
            + (findings is [var worst, ..] ? $". Worst mark: {worst.Width} × {worst.Height} px, area {worst.Area} px" : ""),
        _ => string.Join(", ", judgement.Health.Problems),
    };

    partial void OnSelectedProductChanged(Product value)
    {
        if (value is not null) // the list may clear its selection for a moment
            Load();
    }

    partial void OnIsAutomaticChanged(bool value)
    {
        if (!_isLoading)
            Change(_parameters with { Automatic = value });
    }

    partial void OnSelectedPhotoChanged(PhotoViewModel? value) => ShowSelected();

    private void Load()
    {
        _inspector = null; // another product's limits must never judge this one
        Status = "";
        Photos.Clear();
        foreach (var photo in SelectedProduct.Photos)
            Photos.Add(new PhotoViewModel(photo));
        SelectedPhoto = Photos.FirstOrDefault();
        ShowParameters(SelectedProduct.Parameters);
        Studying = StudyAsync();
    }

    private void Change(InspectionParameters parameters)
    {
        ShowParameters(parameters);
        TryDisk(() => SelectedProduct.Save(parameters));
        Studying = StudyAsync();
    }

    private void ShowParameters(InspectionParameters parameters)
    {
        _parameters = parameters;
        _isLoading = true;
        IsAutomatic = parameters.Automatic;
        foreach (var parameter in Groups.SelectMany(g => g.Parameters))
        {
            parameter.IsEnabled = !(parameters.Automatic && parameter.FollowsPhotos);
            // Only when it differs on the page: rounding there must not change the parameter itself.
            if (parameter.Value != parameter.Get(parameters))
                parameter.Value = parameter.Get(parameters);
        }
        _isLoading = false;
    }

    private async Task StudyAsync()
    {
        _outdated.Cancel();
        var outdated = _outdated = new CancellationTokenSource();
        var (parameters, photos) = (_parameters, SelectedProduct.Photos.ToList());
        ProductStudy study;
        IsUpdating = true;
        try
        {
            // Many photos take seconds. The one in view, and the webcam, should follow a change at once.
            if (!parameters.Automatic && SelectedPhoto is { } inView)
            {
                var inspector = new ProductInspector(parameters);
                var judgement = await Task.Run(() => inspector.Judge(inView.Photo.Image), outdated.Token);
                if (outdated.IsCancellationRequested)
                    return;
                _inspector = inspector;
                inView.Show(judgement);
                ShowSelected();
            }
            study = await Task.Run(() => ProductStudy.Run(parameters, photos, outdated.Token));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e)
        {
            _log.Error(e, "The photos of {Product} could not be judged", SelectedProduct.Name);
            (_inspector, Status, IsUpdating) = (null, $"⚠ {e.Message}", false); // the old limits are no longer the ones on the page
            return;
        }
        if (outdated.IsCancellationRequested)
            return;

        IsUpdating = false;
        _inspector = study.Inspector;
        if (study.Inspector is { } taught)
            ShowParameters(taught.Parameters); // with the limits that the photos taught
        foreach (var photo in Photos)
            photo.Show(study.Judgements.GetValueOrDefault(photo.Photo));
        TeachingText = Describe(study, test: false);
        TestText = Describe(study, test: true);
        ShowSelected();
    }

    private void ShowSelected()
    {
        var judgement = SelectedPhoto?.Judgement;
        Findings = judgement is null || _inspector is null ? [] : _inspector.Findings(judgement);
        Area = SelectedPhoto is null ? null : _parameters.AreaIn(SelectedPhoto.Photo.Image);
        IsRejected = judgement?.Verdict == Core.Line.Verdict.Reject;
        NeedsCameraCheck = judgement is null or { Verdict: Core.Line.Verdict.CheckCamera };
        VerdictText = SelectedPhoto is null ? "NO PHOTO YET" : Verdict(judgement);
        DetailText = SelectedPhoto is null ? "Save photos on the Webcam page." : Detail(judgement, Findings);
    }

    private string Describe(ProductStudy study, bool test)
    {
        int good = Count(false), defective = Count(true);
        var text = $"{good} good, {defective} defective";
        if (study.Inspector is null || good + defective == 0)
            return text;
        var held = study.Count(test, false, Core.Line.Verdict.CheckCamera) + study.Count(test, true, Core.Line.Verdict.CheckCamera);
        return $"{text}\n{study.Count(test, true, Core.Line.Verdict.Pass)} of {defective} defective pass (escapes)"
            + $"\n{study.Count(test, false, Core.Line.Verdict.Reject)} of {good} good are rejected (overkill)"
            + (held > 0 ? $"\n{held} held for a camera check" : "");

        int Count(bool isDefective) => SelectedProduct.Photos.Count(p => p.IsTest == test && p.IsDefective == isDefective);
    }

    /// <summary>Copies the parameters, not the photos.</summary>
    [RelayCommand]
    private void CreateProduct()
    {
        Product? product = null;
        TryDisk(() => product = _library.Create(NewName, _parameters));
        if (product is null)
            return;
        Products.Add(product);
        SelectedProduct = product;
        NewName = "";
    }

    [RelayCommand]
    private void UseDefaults() => Change(new InspectionParameters());

    public bool Add(GrayImage image, bool defective, bool test) => TryDisk(() =>
    {
        var photo = SelectedProduct.Add(image, defective ? Product.DefectLabel : ScoredSample.GoodLabel, test);
        _added.Push((SelectedProduct, photo));
        Photos.Add(new PhotoViewModel(photo));
        SelectedPhoto = Photos[^1];
        Studying = StudyAsync();
    });

    /// <summary>Takes back the last photo saved since the start, for a click on the wrong button.</summary>
    public bool RemoveLast()
    {
        // Only from the product in view, so that nothing disappears unseen.
        if (!_added.TryPeek(out var last) || last.Product != SelectedProduct)
        {
            Status = "There is no photo to take back. Only photos saved to this product since the start can be.";
            return false;
        }
        return TryDisk(() =>
        {
            _added.Pop();
            last.Product.Remove(last.Photo);
            Photos.Remove(Photos.Single(p => p.Photo == last.Photo));
            SelectedPhoto = Photos.LastOrDefault();
            Studying = StudyAsync();
        });
    }

    private bool TryDisk(Action change)
    {
        try
        {
            change();
            Status = "";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _log.Error(e, "Product {Product} could not be changed", SelectedProduct.Name);
            Status = $"⚠ {e.Message}";
            return false;
        }
    }
}
