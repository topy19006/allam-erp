using System.Collections.ObjectModel;
using System.IO;
using Allam.Separation.Core;
using Allam.Separation.Import;
using Allam.Separation.Separation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>بلاطة في شريط الأفلام: صورة الفيلم نفسها، ومعاها زر طباعة.</summary>
public sealed partial class SeparationTile : ObservableObject
{
    public SeparationTile(SeparationChannel channel, string filmPath)
    {
        Channel = channel;
        FilmPath = filmPath;
    }

    public SeparationChannel Channel { get; }
    public string FilmPath { get; }

    public string Name => Channel.Name;
    public string InkHex => Channel.InkColor.Hex.ToUpperInvariant();
    public string Coverage => $"{Channel.CoveragePercent:0.00}٪";
    public string KindLabel => Channel.IsFlat ? "سادة" : "هافتون";

    [ObservableProperty]
    private bool _visible = true;
}

/// <summary>
/// شاشة فصل التصميمات: كانفس + شريط أفلام + رافعة يمين + إجراء واحد أساسي.
/// الفيلم بيتولّد بالكامل من محركنا، وكل بلاطة بتطبع فيلمها هي.
/// </summary>
public sealed partial class SeparationWorkspaceViewModel : ObservableObject
{
    private readonly SeparationOptions _options = new();
    private string? _sourcePath;

    public SeparationWorkspaceViewModel()
    {
        Channels = new ObservableCollection<SeparationTile>();
        Notes = new ObservableCollection<string>();
        Processes = new[] { "لون سادة", "CMYK هافتون", "مونوتون", "فيكتور" };
        Papers = new[] { "A4", "A3", "A3 Plus" };
        SelectedProcess = Processes[0];
        Zoom = 1.0;
        Status = "افتح تصميمًا للبدء";
    }

    public ObservableCollection<SeparationTile> Channels { get; }
    public ObservableCollection<string> Notes { get; }
    public IReadOnlyList<string> Processes { get; }
    public IReadOnlyList<string> Papers { get; }

    [ObservableProperty]
    private string _selectedProcess = "";

    [ObservableProperty]
    private SeparationTile? _selectedTile;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private double _zoom = 1.0;

    [ObservableProperty]
    private string _sourceName = "";

    [ObservableProperty]
    private string _designPath = "";

    [ObservableProperty]
    private double _printWidthMm = 280;

    [ObservableProperty]
    private int _lpi = 45;

    [ObservableProperty]
    private string _paperLabel = "A3";

    /// <summary>دقة الفيلم. ٦٠٠ هي الافتراضية للطبع، والمعاينة بتنزل عنها عشان الذاكرة والوقت.</summary>
    [ObservableProperty]
    private double _dpi = 600;

    public bool HasFilms => Channels.Count > 0;

    [RelayCommand]
    private void SetZoom(string value)
    {
        if (!double.TryParse(value, out var z)) return;
        Zoom = Math.Clamp(z, 0.1, 8);
    }

    [RelayCommand]
    private void ToggleTile(SeparationTile? tile)
    {
        if (tile is null) return;
        tile.Visible = !tile.Visible;
        Status = tile.Visible ? $"{tile.Name}: هيتطبع" : $"{tile.Name}: متوقف";
    }

    /// <summary>الإجراء الأساسي الوحيد: توليد الأفلام.</summary>
    [RelayCommand]
    private async Task GenerateFilmsAsync()
    {
        if (string.IsNullOrWhiteSpace(DesignPath) || !File.Exists(DesignPath))
        {
            Status = "اختار ملف التصميم الأول";
            return;
        }

        Status = "بيقرا التصميم...";
        Channels.Clear();
        Notes.Clear();
        OnPropertyChanged(nameof(HasFilms));

        var image = await Task.Run(() => RasterImporter.Load(DesignPath));
        SourceName = Path.GetFileName(DesignPath);
        _sourcePath = DesignPath;

        _options.Process = SelectedProcess switch
        {
            "CMYK هافتون" => SeparationProcess.CmykHalftone,
            "مونوتون" => SeparationProcess.MonotoneHalftone,
            "فيكتور" => SeparationProcess.VectorFlatArt,
            _ => SeparationProcess.SpotColor,
        };
        _options.PrintWidthMm = PrintWidthMm;
        _options.Halftone.Lpi = Lpi;
        _options.Dpi = Dpi;

        var outDir = Path.Combine(Path.GetTempPath(), "allam-films", DateTime.Now.ToString("HHmmss"));
        Directory.CreateDirectory(outDir);

        Status = "بيفصل الألوان...";
        var files = await Task.Run(() =>
            new SeparationPipeline().RunToFiles(image, _options, ch => Path.Combine(outDir, $"{ch.Name}.png"),
                out var notes));

        foreach (var file in files)
            Channels.Add(new SeparationTile(file.Channel, file.Path));

        SelectedTile = Channels.FirstOrDefault();
        Status = $"{Channels.Count} فيلم جاهز — {PaperLabel} / {Lpi} LPI";
        OnPropertyChanged(nameof(HasFilms));
    }
}
