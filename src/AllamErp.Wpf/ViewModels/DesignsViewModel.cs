using System.Globalization;
using System.Collections.ObjectModel;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

/// <summary>رسمة في المكتبة — صف العرض.</summary>
public sealed class DesignRow
{
    public DesignRow(int id, string code, string name, int version, decimal widthCm, decimal heightCm,
        int colorCount, string? placement, string fileName, string? approvedAt, int usageCount, string? note)
    {
        Id = id;
        Code = code;
        Name = name;
        Version = version;
        WidthCm = widthCm;
        HeightCm = heightCm;
        ColorCount = colorCount;
        Placement = placement;
        FileName = fileName;
        ApprovedAt = approvedAt;
        UsageCount = usageCount;
        Note = note;
    }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public int Version { get; }
    public decimal WidthCm { get; }
    public decimal HeightCm { get; }
    public int ColorCount { get; }
    public string? Placement { get; }
    public string FileName { get; }
    public string? ApprovedAt { get; }
    public int UsageCount { get; }
    public string? Note { get; }

    public string SizeLabel => $"{WidthCm:0.#} × {HeightCm:0.#} سم";
    public string ColorsLabel => ColorCount == 1 ? "لون واحد" : $"{ColorCount} ألوان";
    public string UsageLabel => UsageCount switch
    {
        0 => "لسه ما استُخدمتش",
        1 => "أمر واحد",
        2 => "أمرين",
        _ => $"{UsageCount} أوامر"
    };
    public string VersionLabel => $"نسخة {Version}";
    public string PlacementLabel => string.IsNullOrWhiteSpace(Placement) ? "مكان السقوط مش محدد" : Placement!;
    public string ApprovalLabel => string.IsNullOrWhiteSpace(ApprovedAt) ? "مش معتمدة" : $"معتمدة {ApprovedAt}";
}

/// <summary>سطر في سجل استخدام الرسمة.</summary>
public sealed record DesignUsageRow(string JobNumber, string CustomerName, string Version, string UsedAt);

/// <summary>
/// مكتبة رسمات السلك سكرين: كل رسمة أصلها محفوظ على الجهاز، وبياناتها (مقاس، ألوان، مكان السقوط،
/// نسخة وتاريخ اعتماد) معاها، وكل استخدام في أمر طباعة متسجل.
/// </summary>
public sealed partial class DesignsViewModel : ObservableObject
{
    private readonly DesignLibraryService _library;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private DesignRow? selectedDesign;
    [ObservableProperty] private string selectedTitle = "اختار رسمة من المكتبة";
    [ObservableProperty] private bool hasSelection;

    public ObservableCollection<DesignRow> Designs { get; } = new();
    public ObservableCollection<DesignUsageRow> Usages { get; } = new();

    public DesignsViewModel(DesignLibraryService library) => _library = library;

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>الاختيار الافتراضي جوه LoadAsync — الاستخدامات بتتحمّل هناك بنفسها.</summary>
    private bool _suppressDesignReload;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            Designs.Clear();
            var designs = await _library.SearchAsync(SearchText, null);
            var counts = await _library.UsageCountsAsync();

            foreach (var design in designs)
            {
                Designs.Add(new DesignRow(
                    design.Id, design.Code, design.Name, design.Version,
                    design.WidthCm, design.HeightCm, design.ColorCount, design.Placement,
                    design.OriginalFileName, design.ApprovedAt?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                    counts.TryGetValue(design.Id, out var used) ? used : 0, design.Notes));
            }

            // الاختيار الافتراضي بيتحط من غير ما يشغّل تحميل تاني من المعالج — والاستخدامات
            // بتتحمّل هنا صراحةً بدل UiTask.Fire، عشان تبقى على نفس الـDbContext بالتتابع.
            _suppressDesignReload = true;
            try
            {
                SelectedDesign ??= Designs.FirstOrDefault();
            }
            finally
            {
                _suppressDesignReload = false;
            }

            await LoadUsagesAsync(SelectedDesign?.Id);

            StatusMessage = Designs.Count == 0
                ? "مفيش رسمات لسه — ارفع أول رسمة من زرار «رسمة جديدة»."
                : $"{Designs.Count} رسمة في المكتبة";
        }
        finally
        {
            IsLoading = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedDesignChanged(DesignRow? value)
    {
        HasSelection = value is not null;
        SelectedTitle = value?.Name ?? "اختار رسمة من المكتبة";
        if (!_suppressDesignReload) UiTask.Fire(() => LoadUsagesAsync(value?.Id), nameof(DesignsViewModel));
    }

    partial void OnSearchTextChanged(string value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);

    private async Task LoadUsagesAsync(int? designId)
    {
        Usages.Clear();
        if (designId is not { } id) return;

        var rows = await _library.UsagesAsync(id);
        foreach (var usage in rows)
            Usages.Add(new DesignUsageRow($"#{usage.PrintingJobId}", "—", $"نسخة {usage.Version}",
                usage.UsedAt.ToLocalTime().ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)));
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختار ملف الرسمة",
            Filter = "رسمات|*.jpg;*.jpeg;*.png;*.pdf;*.ai;*.eps;*.tif;*.tiff|كل الملفات|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true) return;

        var result = await _library.ImportAsync(new DesignImport(
            Name: System.IO.Path.GetFileNameWithoutExtension(dialog.FileName),
            Code: null,
            CustomerId: null,
            WidthCm: 0,
            HeightCm: 0,
            ColorCount: 1,
            Placement: null,
            Notes: null,
            SourcePath: dialog.FileName));

        if (result.IsFailure)
        {
            StatusMessage = result.Error.Message;
            return;
        }

        StatusMessage = $"اتحفظت «{result.Value.Name}» في المكتبة";
        await LoadAsync();
        SelectedDesign = Designs.FirstOrDefault(d => d.Id == result.Value.Id) ?? SelectedDesign;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
