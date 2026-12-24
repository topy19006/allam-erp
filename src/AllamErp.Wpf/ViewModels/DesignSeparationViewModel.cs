using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Import;
using Allam.Separation.Output;
using Allam.Separation.Quality;
using Allam.Separation.Separation;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>قناة في نتايج الفصل — صف العرض اللي بيتعرض قبل الحفظ.</summary>
public sealed record SeparationChannelRow(
    int PressOrder,
    string OrderLabel,
    string Name,
    string KindLabel,
    string InkHex,
    Brush InkBrush,
    string AngleLabel,
    string LpiLabel,
    string CoverageLabel,
    ImageSource? Preview,
    string? PreviewPath);

public sealed record SeparationDesignOption(int Id, string Label, string FilePath);
public sealed record SeparationJobOption(int Id, string Label);
public sealed record SavedSeparationItem(string Title, string Details);

/// <summary>
/// فصل تصميمات السلك سكرين: رفع التصميم، اختيار عدد الألوان، معاينة كل قناة قبل الحفظ،
/// ترتيب البرس (الأسود آخر لون افتراضيًا)، تحذير التدرّج، وحفظ الفصل مربوطًا بالرسمة وأمر التشغيل.
/// المحرك في <c>Allam.Separation</c> — الشاشة بتستدعيه زي ما هو.
/// </summary>
public sealed partial class DesignSeparationViewModel : ObservableObject
{
    private static readonly string[] SupportedExtensions = { ".png", ".jpg", ".jpeg", ".svg", ".pdf" };
    private static readonly string[] UnsupportedVectorExtensions = { ".ai", ".eps", ".cdr", ".tif", ".tiff" };

    private readonly DesignLibraryService _library;
    private readonly DesignSeparationService _separations;
    private readonly AppDbContext _db;

    private SeparationResult? _result;
    private string? _workFolder;
    private string? _compositePath;
    private string? _sourcePath;
    private GradientReport? _gradient;

    public DesignSeparationViewModel(DesignLibraryService library, DesignSeparationService separations,
        AppDbContext db)
    {
        _library = library;
        _separations = separations;
        _db = db;
    }

    public ObservableCollection<SeparationDesignOption> Designs { get; } = new();
    public ObservableCollection<SeparationJobOption> Jobs { get; } = new();
    public ObservableCollection<SeparationChannelRow> Channels { get; } = new();
    public ObservableCollection<string> Warnings { get; } = new();
    /// <summary>مشاكل الجودة اللي المحرك لقاها في نتيجته — كل واحدة في سطر.</summary>
    public ObservableCollection<string> QualityFindings { get; } = new();
    public ObservableCollection<SavedSeparationItem> Saved { get; } = new();

    [ObservableProperty] private SeparationDesignOption? selectedDesign;
    [ObservableProperty] private SeparationJobOption? selectedJob;
    // ٠ = تلقائي: الفصل هو اللي يحدد عدد الألوان من التصميم، مش العكس.
    [ObservableProperty] private string colorsCount = "0";
    [ObservableProperty] private string selectedDpi = "600";
    [ObservableProperty] private string garmentColorHex = "#FFFFFF";
    [ObservableProperty] private string underbaseMm = "0.5";
    /// <summary>تضخيم النقطة في السكرين (٪). الافتراضي ٠ — القيمة الحقيقية بتتقاس على
    /// الشبلونة والقماش، فبتتظبط من هنا مش من الكود.</summary>
    [ObservableProperty] private string dotGainPercent = "20";
    /// <summary>قيم تضييق الأرضية المسموحة (مم) — ٠.٥ هي الافتراضي المعتمد.</summary>
    public IReadOnlyList<string> UnderbaseOptions { get; } = new[] { "0.25", "0.5", "0.75", "1" };

    [ObservableProperty] private bool blackLast = true;
    /// <summary>«جودة أعلى»: المحرك يعيد المحاولة لو الدرجة وطيت — أبطأ، فمطفية افتراضيًا.</summary>
    [ObservableProperty] private bool highQuality;
    [ObservableProperty] private bool markFilmsReady = true;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "اختار تصميم وابدأ الفصل.";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool hasResult;
    [ObservableProperty] private bool hasGradientWarning;
    [ObservableProperty] private string gradientWarning = string.Empty;
    [ObservableProperty] private string sourceLabel = "مفيش تصميم مختار";
    [ObservableProperty] private ImageSource? compositePreview;
    [ObservableProperty] private string resultSummary = string.Empty;
    [ObservableProperty] private bool hasQuality;
    [ObservableProperty] private string qualityScore = string.Empty;
    [ObservableProperty] private string qualitySummary = string.Empty;
    [ObservableProperty] private bool hasDiagnostics;
    /// <summary>قراية التصميم قبل الفصل: الدقة الحقيقية ونوع التصميم.</summary>
    [ObservableProperty] private string diagnosticsText = string.Empty;

    public string[] DpiOptions { get; } = { "300", "600" };

    public bool NotBusy => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(NotBusy));

    partial void OnSelectedDesignChanged(SeparationDesignOption? value)
    {
        if (value is null) return;
        _sourcePath = value.FilePath;
        SourceLabel = $"{value.Label} — {Path.GetFileName(value.FilePath)}";
        _ = LoadDiagnosticsAsync(value.FilePath);
        _ = LoadSavedAsync();
    }

    public async Task LoadAsync()
    {
        Designs.Clear();
        var designs = await _library.SearchAsync(null, null);
        foreach (var design in designs)
            Designs.Add(new SeparationDesignOption(design.Id, $"{design.Name} · {design.Code} · نسخة {design.Version}",
                design.FilePath));

        Jobs.Clear();
        var jobs = await _db.PrintingJobs.AsNoTracking().Where(j => !j.IsDeleted)
            .OrderByDescending(j => j.Id).Take(200)
            .Select(j => new { j.Id, j.JobNumber, j.DesignName, j.QtyRequired })
            .ToListAsync();
        foreach (var job in jobs)
            Jobs.Add(new SeparationJobOption(job.Id,
                $"{job.JobNumber} — {job.DesignName ?? "بلا رسمة"} — {job.QtyRequired} قطعة"));

        SelectedDesign ??= Designs.FirstOrDefault();
        await LoadSavedAsync();
    }

    private async Task LoadSavedAsync()
    {
        Saved.Clear();
        var rows = await _separations.ListAsync(SelectedDesign?.Id);
        foreach (var row in rows)
        {
            var job = row.JobNumber is null ? "بلا أمر" : $"أمر {row.JobNumber}";
            Saved.Add(new SavedSeparationItem(
                $"{row.DesignName} · {row.ChannelCount} قنوات · {row.Dpi:0} DPI",
                $"{job} · {row.CreatedAt} · حبر {row.InkGrams:0.00} جم" +
                (string.IsNullOrWhiteSpace(row.Warnings) ? string.Empty : " · فيه تحذيرات")));
        }
    }

    [RelayCommand]
    private void PickFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختار ملف التصميم",
            Filter = "تصميمات|*.png;*.jpg;*.jpeg;*.svg;*.pdf;*.ai;*.eps;*.tif;*.tiff|كل الملفات|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true) return;

        LoadSource(dialog.FileName);
    }

    /// <summary>تحميل ملف تصميم من مسار مباشرة (سحب وإفلات، أو أداة اللقطات) من غير ديالوج.</summary>
    public void LoadSource(string path)
    {
        _sourcePath = path;
        SelectedDesign = null;
        SourceLabel = Path.GetFileName(path);
        Message = string.Empty;
        HasMessage = false;
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        if (IsBusy) return;

        var path = _sourcePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Fail("اختار رسمة من المكتبة أو ملف تصميم الأول.");
            return;
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (UnsupportedVectorExtensions.Contains(extension))
        {
            Fail($"صيغة {extension} مش بتتقري في المحرك — صدّرها PDF أو PNG الأول وارفعها.");
            return;
        }

        if (!SupportedExtensions.Contains(extension))
        {
            Fail($"صيغة {extension} مش مدعومة في الفصل.");
            return;
        }

        var colors = ParseInt(ColorsCount, 0, 0, 16);
        var dpi = ParseDouble(SelectedDpi, 600, 150, 1200);
        var garment = ParseColor(GarmentColorHex, Rgb.White);
        var underbase = ParseDouble(UnderbaseMm, 0.2, 0, 2);
        var dotGain = ParseDouble(DotGainPercent, 0, 0, 30);

        IsBusy = true;
        HasMessage = false;
        HasResult = false;
        HasGradientWarning = false;
        Channels.Clear();
        Warnings.Clear();
        QualityFindings.Clear();
        HasQuality = false;
        CompositePreview = null;
        _result = null;
        _gradient = null;
        StatusText = $"بفصل التصميم على {colors} ألوان بدقة {dpi:0} DPI… (بياخد وقت على التصاميم الكبيرة)";

        try
        {
            var run = await Task.Run(() => Separate(path, extension, colors, dpi, BlackLast, garment, underbase, dotGain, HighQuality));

            _result = run.Result;
            _gradient = run.Gradient;
            _workFolder = run.Folder;
            _compositePath = run.CompositePath;

            foreach (var warning in run.Result.Warnings)
                Warnings.Add(warning.Message);

            var designArea = (double)run.Result.DesignWidthPx * run.Result.DesignHeightPx;
            var index = 0;
            foreach (var channel in run.Result.Channels.OrderBy(c => c.PressOrder))
            {
                var previewPath = index < run.ChannelPaths.Count ? run.ChannelPaths[index] : null;
                index++;
                Channels.Add(new SeparationChannelRow(
                    channel.PressOrder,
                    channel.PressOrder.ToString("00", CultureInfo.InvariantCulture),
                    channel.Name,
                    KindLabel(channel.Kind),
                    channel.InkColor.ToHex(),
                    BrushOf(channel.InkColor),
                    $"زاوية {channel.AngleDegrees:0.#}°",
                    $"LPI {channel.Lpi:0}",
                    $"تغطية {channel.CoveragePercentOfDesign(designArea):0.0}٪",
                    LoadImage(previewPath),
                    previewPath));
            }

            CompositePreview = LoadImage(run.CompositePath);
            HasResult = true;

            // المحرك قاس شغله: الدرجة والمشاكل بتظهر قبل الطباعة، مش بعدها.
            var quality = run.Result.Quality;
            HasQuality = quality is not null;
            if (quality is not null)
            {
                QualityScore = $"{quality.OverallScore:0}/100 (الهدف {quality.TargetScore:0})";
                QualitySummary = quality.Attempts > 1
                    ? $"{quality.Summary} — المحرك جرّب {quality.Attempts} إعدادات واختار «{quality.AppliedSettings}»."
                    : quality.Summary;
                QualityFindings.Clear();
                foreach (var finding in quality.Findings) QualityFindings.Add(finding);
            }

            if (run.Gradient is { HasGradient: true })
            {
                HasGradientWarning = true;
                GradientWarning = string.IsNullOrWhiteSpace(run.Gradient.Message)
                    ? "التصميم فيه تدرّج لوني — محتاج سيم بروسيس."
                    : run.Gradient.Message;
            }

            var widthCm = run.Result.DesignWidthPx * 25.4 / run.Result.Dpi;
            var heightCm = run.Result.DesignHeightPx * 25.4 / run.Result.Dpi;
            ResultSummary = $"{run.Result.Channels.Count} قناة · {widthCm:0.#}×{heightCm:0.#} سم · " +
                            $"حبر {run.Result.Ink.TotalInkGrams:0.00} جم للقطعة · جاهزية {run.Result.Preflight.Score}/100";
            StatusText = "الفصل خلص — راجع القنوات وبعدها احفظ.";
        }
        catch (Exception ex)
        {
            Fail($"الفصل ما كملش: {ex.Message}");
            StatusText = "الفصل ما كملش.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        if (_result is null || _workFolder is null)
        {
            Fail("شغّل الفصل الأول قبل الحفظ.");
            return;
        }

        IsBusy = true;
        HasMessage = false;
        StatusText = "بصدّر أفلام الفصل وبحفظ السجل…";

        try
        {
            var folder = Path.Combine(SeparationFolders.Root,
                $"{DateTime.Now:yyyyMMdd-HHmmss}-{_result.Channels.Count}ch");
            Directory.CreateDirectory(folder);

            var sourceCopy = Path.Combine(folder, Path.GetFileName(_sourcePath!));
            if (!File.Exists(sourceCopy)) File.Copy(_sourcePath!, sourceCopy, overwrite: true);

            var channelPreviews = new Dictionary<int, string>();
            foreach (var row in Channels)
            {
                if (row.PreviewPath is null || !File.Exists(row.PreviewPath)) continue;
                var target = Path.Combine(folder, Path.GetFileName(row.PreviewPath));
                File.Copy(row.PreviewPath, target, overwrite: true);
                channelPreviews[row.PressOrder] = target;
            }

            var previewPath = Path.Combine(folder, "preview.png");
            if (_compositePath is not null && File.Exists(_compositePath))
                File.Copy(_compositePath, previewPath, overwrite: true);

            var filmsPath = Path.Combine(folder, "films.pdf");
            var result = _result;
            await Task.Run(() => File.WriteAllBytes(filmsPath, PdfExporter.BuildFilmsPdf(result)));

            var optionsJson = JsonSerializer.Serialize(new
            {
                colors = result.Options.TargetChannelCount,
                dpi = result.Options.Dpi,
                blackLast = !result.Options.BlackEarly,
                garment = result.Options.Garment.Color.ToHex(),
                underbaseMm = result.Options.Underbase.AmountMm
            });

            var designArea = (double)result.DesignWidthPx * result.DesignHeightPx;
            var channelInputs = result.Channels.OrderBy(c => c.PressOrder)
                .Select(c => new SeparationChannelInput(
                    c.PressOrder, c.Name, c.Kind.ToString().ToLowerInvariant(), c.InkColor.ToHex(),
                    c.AngleDegrees, c.Lpi, c.CoveragePercentOfDesign(designArea),
                    channelPreviews.TryGetValue(c.PressOrder, out var preview) ? preview : null))
                .ToList();

            var request = new SaveSeparationRequest(
                DesignId: SelectedDesign?.Id,
                PrintingJobId: SelectedJob?.Id,
                DesignName: SelectedDesign is null ? Path.GetFileNameWithoutExtension(_sourcePath!) : DesignName(),
                SourceFileName: Path.GetFileName(_sourcePath!),
                SourcePath: sourceCopy,
                ChannelCount: result.Channels.Count,
                Dpi: result.Dpi,
                DesignWidthCm: result.DesignWidthPx * 25.4 / result.Dpi,
                DesignHeightCm: result.DesignHeightPx * 25.4 / result.Dpi,
                InkGrams: result.Ink.TotalInkGrams,
                PreflightScore: result.Preflight.Score,
                OptionsJson: optionsJson,
                Warnings: Warnings.Count == 0 ? null : string.Join(Environment.NewLine, Warnings),
                OutputFolder: folder,
                FilmsPdfPath: filmsPath,
                PreviewPath: File.Exists(previewPath) ? previewPath : null,
                Channels: channelInputs,
                MarkFilmsReady: MarkFilmsReady);

            var saved = await _separations.SaveAsync(request);
            if (saved.IsFailure)
            {
                Fail(saved.Error.Message);
                return;
            }

            Message = SelectedJob is null
                ? "الفصل اتحفظ واتربط بالرسمة. الأفلام في مجلد الفصول."
                : MarkFilmsReady
                    ? $"الفصل اتحفظ واتربط بأمر {JobNumber(SelectedJob)} — الأفلام اتسجلت جاهزة على الأمر."
                    : $"الفصل اتحفظ واتربط بأمر {JobNumber(SelectedJob)}.";
            HasMessage = true;
            StatusText = $"اتحفظ في {folder}";
            await LoadSavedAsync();
        }
        catch (Exception ex)
        {
            Fail($"الحفظ ما كملش: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private string? ChannelPreviewPath(int pressOrder)
    {
        var row = Channels.FirstOrDefault(c => c.PressOrder == pressOrder);
        return row?.PreviewPath;
    }

    private string DesignName() => SelectedDesign?.Label.Split('·')[0].Trim() ?? "تصميم";

    private string JobNumber(SeparationJobOption job) => job.Label.Split('—')[0].Trim();

    private void Fail(string text)
    {
        Message = text;
        HasMessage = true;
    }

    /// <summary>قراية التصميم أول ما يختاره المستخدم: تحذير الدقة ونوع التصميم قبل أي فصل.</summary>
    private async Task LoadDiagnosticsAsync(string path)
    {
        try
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var diagnostics = await Task.Run(() =>
            {
                PixelBuffer image = extension switch
                {
                    ".svg" => SvgImporter.Load(path, 300),
                    ".pdf" => PdfImporter.Load(path, 300),
                    _ => RasterImporter.Load(path)
                };
                return ImageDiagnostics.Analyze(image, new SeparationOptions());
            });

            DiagnosticsText = diagnostics.ResolutionWarning
                ?? $"الدقة كافية ({diagnostics.EffectiveDpi:0} DPI على {diagnostics.PrintWidthMm:0} مم) — {diagnostics.KindLabel}.";
            HasDiagnostics = true;
        }
        catch
        {
            HasDiagnostics = false;
            DiagnosticsText = string.Empty;
        }
    }

    private static SeparationRun Separate(string path, string extension, int colors, double dpi, bool blackLast,
        Rgb garment, double underbaseMm, double dotGainPercent, bool higherQuality)
    {
        PixelBuffer image = extension switch
        {
            ".svg" => SvgImporter.Load(path, dpi),
            ".pdf" => PdfImporter.Load(path, dpi),
            _ => RasterImporter.Load(path)
        };

        var options = new SeparationOptions
        {
            TargetChannelCount = colors,
            Dpi = dpi,
            BlackEarly = !blackLast,
            Underbase = { AmountMm = underbaseMm },
            Halftone = { DotGainPercent = dotGainPercent },
            Quality = { AutoRetry = higherQuality }
        };
        options.Garment.Color = garment;

        var gradient = GradientDetector.Analyze(image);
        var result = new SeparationEngine().Separate(image, options);

        var folder = Path.Combine(Path.GetTempPath(), "AllamERP", $"separation-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);

        var paths = new List<string>();
        foreach (var channel in result.Channels.OrderBy(c => c.PressOrder))
        {
            var file = Path.Combine(folder, $"channel-{channel.PressOrder:00}.png");
            SeparationPreview.SaveChannel(channel, garment, file);
            paths.Add(file);
        }

        var composite = Path.Combine(folder, "composite.png");
        SeparationPreview.SaveComposite(result, composite);

        return new SeparationRun(result, gradient, folder, composite, paths);
    }

    private sealed record SeparationRun(SeparationResult Result, GradientReport Gradient, string Folder,
        string CompositePath, IReadOnlyList<string> ChannelPaths);

    private static int ParseInt(string text, int fallback, int min, int max) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    private static double ParseDouble(string text, double fallback, double min, double max) =>
        double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    private static Rgb ParseColor(string text, Rgb fallback)
    {
        try
        {
            return Rgb.FromHex(text);
        }
        catch
        {
            return fallback;
        }
    }

    private static string KindLabel(ChannelKind kind) => kind switch
    {
        ChannelKind.Underbase => "أرضية",
        ChannelKind.Black => "أسود",
        ChannelKind.White => "أبيض",
        ChannelKind.Special => "خاص",
        _ => "لون"
    };

    private static Brush BrushOf(Rgb color)
    {
        var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    private static ImageSource? LoadImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
