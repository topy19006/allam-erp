using System.Globalization;
using System.Collections.ObjectModel;
using System.IO;
using Allam.Separation.Core;
using Allam.Separation.Import;
using Allam.Separation.Separation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>علامة على مسطرة الكانفس: موقع بالبكسل ورقم بالمليمتر.</summary>
public sealed record RulerMark(double X, string Label);

/// <summary>بلاطة في شريط الأفلام: صورة الفيلم نفسها، ومعاها زر طباعة.</summary>
public sealed partial class SeparationTile : ObservableObject
{
    public SeparationTile(SeparationChannel channel, string filmPath, string? maskPath = null,
        string? beforePath = null, string? afterPath = null)
    {
        Channel = channel;
        FilmPath = filmPath;
        MaskPath = maskPath;
        BeforePath = beforePath;
        AfterPath = afterPath;
    }

    public SeparationChannel Channel { get; }
    public string FilmPath { get; }

    /// <summary>قناع الحبر لنفس اللوحة — «عرض الحبر» بيعرضه بدل الفيلم.</summary>
    public string? MaskPath { get; }

    public string Name => Channel.Name;

    /// <summary>معاينة «قبل»: قناع القناة قبل الترابينج والتنضيف وسد الفتحات والتخين.</summary>
    public string? BeforePath { get; }

    /// <summary>معاينة «بعد»: نفس القناة بعد كل خطوات التنضيف — بنفس مقاس «قبل».</summary>
    public string? AfterPath { get; }

    /// <summary>فيه اتنين صور يتنقل بينهم؟ (الأرضية بتتولد بعد التنضيف فمالهاش «قبل»).</summary>
    public bool HasBefore => BeforePath is not null && AfterPath is not null;

    [ObservableProperty]
    private bool _showingBefore;

    /// <summary>الصورة اللي بتتعرض دلوقتي — نفس البلاطة، مفيش توسيع للشاشة.</summary>
    public string? PreviewPath => ShowingBefore && BeforePath is not null ? BeforePath : AfterPath ?? FilmPath;

    /// <summary>نفس الصورة كنوع ImageSource — الربط بالنص بيرمي خطأ تحويل لما تكون null.</summary>
    public System.Windows.Media.ImageSource? PreviewImage =>
        AllamErp.Wpf.Controls.ImageSourceHelper.FromPath(PreviewPath);

    /// <summary>نص الزرار بيقول إيه اللي هيشوفه لو داس.</summary>
    public string PreviewToggleLabel => ShowingBefore ? "بعد" : "قبل";

    partial void OnShowingBeforeChanged(bool value)
    {
        OnPropertyChanged(nameof(PreviewPath));
        OnPropertyChanged(nameof(PreviewImage));
        OnPropertyChanged(nameof(PreviewToggleLabel));
    }

    /// <summary>عدد الدرجات المدموجة في البلاطة (شارة +N زي البرنامج).</summary>
    [ObservableProperty]
    private int _mergedCount;

    /// <summary>تبديل لون الحبر: بيرجّع اسم الحبر الجديد والكود.</summary>
    public void SwapInk(Allam.Separation.Core.Rgb color, string name)
    {
        Channel.InkColor = color;
        Channel.Name = name;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(InkHex));
    }
    // LRM قبل الكود عشان يفضل LTR في واجهة RTL: «D05653» مش «D05653#».
    public string InkHex => "\u200E" + Channel.InkColor.Hex.ToUpperInvariant().TrimStart('#');

    /// <summary>شارة الدمج: فاضية لما مفيش دمج — «+0» مش معلومة.</summary>
    public string MergedBadge => MergedCount > 0 ? $"+{MergedCount}" : "";

    partial void OnMergedCountChanged(int value) => OnPropertyChanged(nameof(MergedBadge));
    public string Coverage => $"{Channel.InkPercent:0.00}٪";

    /// <summary>درجة جودة الشبلونة (٠–١٠٠) من تقييم القناة — فاضية لو التقييم مش محسوب.</summary>
    [ObservableProperty]
    private int? _qualityScore;

    public string QualityLabel => QualityScore is { } score ? $"جودة {score}" : string.Empty;

    public bool HasQuality => QualityScore is not null;

    partial void OnQualityScoreChanged(int? value)
    {
        OnPropertyChanged(nameof(QualityLabel));
        OnPropertyChanged(nameof(HasQuality));
    }
    public string KindLabel => Channel.IsFlat ? "سادة" : "هافتون";

    [ObservableProperty]
    private bool _visible = true;
}

/// <summary>
/// عنصر في قائمة «ملفات أخيرة»: الاسم والمسار **وصورة مصغّرة** (المرجع بيعرض كروت بصور،
/// مش سطور نص). المصغّرة بتتولد مرة وتتخزن — لو الملف مش صورة، بيفضل مكانها فاضي.
/// </summary>
public sealed class SeparationRecentItem
{
    public SeparationRecentItem(string path, string? thumbnailPath)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        ThumbnailPath = thumbnailPath;
    }

    public string Path { get; }
    public string Name { get; }
    public string? ThumbnailPath { get; }

    public bool HasThumbnail => ThumbnailPath is not null;

    public System.Windows.Media.ImageSource? ThumbnailImage =>
        Controls.ImageSourceHelper.FromPath(ThumbnailPath);
}

/// <summary>
/// شاشة فصل التصميمات: كانفس + شريط أفلام + رافعة يمين + إجراء واحد أساسي.
/// الفيلم بيتولّد بالكامل من محركنا، وكل بلاطة بتطبع فيلمها هي.
/// </summary>
public sealed partial class SeparationWorkspaceViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveColorCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SeparationOptions _options = new();
    private readonly SeparationRecoveryStore _recovery = new();
    private string? _sourcePath;

    /// <summary>إعدادات القسم (§8) — ملف واحد محفوظ، والشاشة بتقرا منه عند الفتح.</summary>
    public SeparationSettings Settings { get; private set; }

    public SeparationWorkspaceViewModel()
    {
        Channels = new ObservableCollection<SeparationTile>();
        StandardSwatches = SeparationPaletteItem.FromStandard();
        DetectedSwatches = new ObservableCollection<SeparationPaletteItem>();
        CustomSwatches = new ObservableCollection<SeparationPaletteItem>();
        PaletteTabs = new[] { "سبوت", "مخصص", "قياسي" };
        PaletteTab = PaletteTabs[0];
        Notes = new ObservableCollection<string>();
        Processes = new[] { "لون سادة", "CMYK هافتون", "مونوتون", "فيكتور" };
        Papers = new[] { "A4", "A3", "A3 Plus", "مخصص" };
        Units = new[] { "مم", "سم", "بوصة" };
        SelectedProcess = Processes[0];
        Zoom = 1.0;
        Status = "افتح تصميمًا للبدء";
        Settings = SeparationSettings.Load();
        _recovery.BeginSession(Settings.LastDesignPath);
        RecentFiles.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecentFiles));
        foreach (var recent in Settings.RecentFiles.Where(File.Exists).Take(8)) RecentFiles.Add(RecentItem(recent));
        ReloadSettings(Settings);
        if (!string.IsNullOrWhiteSpace(Settings.LastDesignPath) && File.Exists(Settings.LastDesignPath))
            DesignPath = Settings.LastDesignPath;
    }

    public ObservableCollection<SeparationTile> Channels { get; }

    /// <summary>لوحة الألوان القياسية — سويتش ٢٦ بكسل لكل لون.</summary>
    public IReadOnlyList<SeparationPaletteItem> StandardSwatches { get; }

    /// <summary>الألوان المكتشفة في التصميم (تاب «سبوت»).</summary>
    public ObservableCollection<SeparationPaletteItem> DetectedSwatches { get; }

    /// <summary>ألوان الفني اللي بيضيفها بنفسه (تاب «مخصص»).</summary>
    public ObservableCollection<SeparationPaletteItem> CustomSwatches { get; }

    public IReadOnlyList<string> PaletteTabs { get; }

    [ObservableProperty]
    private string _paletteTab = "سبوت";

    /// <summary>اللي بيتعرض في اللوحة حسب التاب المختار.</summary>
    public IReadOnlyList<SeparationPaletteItem> VisibleSwatches => PaletteTab switch
    {
        "مخصص" => CustomSwatches,
        "قياسي" => StandardSwatches,
        _ => DetectedSwatches,
    };

    public bool IsCustomTab => PaletteTab == "مخصص";

    partial void OnPaletteTabChanged(string value)
    {
        OnPropertyChanged(nameof(VisibleSwatches));
        OnPropertyChanged(nameof(IsCustomTab));
        SelectedSwatch = VisibleSwatches.FirstOrDefault();
    }

    [RelayCommand]
    private void SelectPaletteTab(string? tab)
    {
        if (string.IsNullOrWhiteSpace(tab)) return;
        PaletteTab = tab;
    }

    // ---- إنشاء لون مخصص (S12) ----
    [ObservableProperty]
    private bool _isAddingColor;

    [ObservableProperty]
    private string _newColorName = "";

    [ObservableProperty]
    private string _newColorValue = "";

    [ObservableProperty]
    private string _newColorError = "";

    [RelayCommand]
    private void BeginAddColor()
    {
        IsAddingColor = true;
        NewColorName = "";
        NewColorValue = "";
        NewColorError = "";
    }

    [RelayCommand]
    private void CancelAddColor() => IsAddingColor = false;

    [RelayCommand]
    private void SaveColor()
    {
        var name = (NewColorName ?? "").Trim();
        if (name.Length == 0)
        {
            NewColorError = "اسم اللون مطلوب";
            return;
        }

        if (!TryParseColor(NewColorValue, out var color, out var error))
        {
            NewColorError = error;
            return;
        }

        var item = SeparationPaletteItem.FromColor(name, color);
        CustomSwatches.Add(item);
        SelectedSwatch = item;
        PaletteTab = "مخصص";
        IsAddingColor = false;
        NewColorError = "";
        Status = $"لون مخصص جديد: {name} {item.Hex}";
    }

    /// <summary>hex بـ# أو من غيرها، أو اختصار ٣ خانات، أو rgb(r, g, b).</summary>
    private static bool TryParseColor(string? text, out Allam.Separation.Core.Rgb color, out string error)
    {
        color = Allam.Separation.Core.Rgb.Black;
        error = "";
        var value = (text ?? "").Trim();
        if (value.Length == 0)
        {
            error = "اكتب كود اللون: hex زي D05653 أو rgb(214, 0, 28)";
            return false;
        }

        if (value.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
        {
            var open = value.IndexOf('(');
            var inner = open >= 0 ? value[(open + 1)..].TrimEnd(')') : value;
            var parts = inner.Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 &&
                byte.TryParse(parts[0], out var r) && byte.TryParse(parts[1], out var g) &&
                byte.TryParse(parts[2], out var b))
            {
                color = new Allam.Separation.Core.Rgb(r, g, b);
                return true;
            }

            error = "صيغة rgb غلط — اكتب rgb(214, 0, 28)";
            return false;
        }

        var hex = value.TrimStart('#').Trim();
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => new string(c, 2)));
        if (hex.Length == 6 &&
            int.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var packed))
        {
            color = new Allam.Separation.Core.Rgb((byte)((packed >> 16) & 0xFF), (byte)((packed >> 8) & 0xFF),
                (byte)(packed & 0xFF));
            return true;
        }

        error = "الكود مش مفهوم — 6 خانات hex زي D05653، أو 3 زي F00";
        return false;
    }
    public ObservableCollection<string> Notes { get; }
    public IReadOnlyList<string> Processes { get; }
    public IReadOnlyList<string> Papers { get; }

    public IReadOnlyList<string> Units { get; }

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

    // رافعة Layer Options (زي البرنامج): رمادي/أسود + أرضية سادة + شوك.
    [ObservableProperty]
    private bool _includeGray;

    [ObservableProperty]
    private bool _blackLayer;

    [ObservableProperty]
    private int _blackThreshold = 64;

    [ObservableProperty]
    private double _blackStrength = 100;

    [ObservableProperty]
    private bool _solidUnderbase;

    [ObservableProperty]
    private double _chokeMm = 0.3;

    // خصائص CMYK: CMY Only وMax Ink.
    [ObservableProperty]
    private bool _cmyOnly;

    [ObservableProperty]
    private double _maxInk = 240;

    /// <summary>دقة الفيلم. ٦٠٠ هي الافتراضية للطبع، والمعاينة بتنزل عنها عشان الذاكرة والوقت.</summary>
    [ObservableProperty]
    private double _dpi = 720;

    /// <summary>بعد ما المستخدم يحفظ التفضيلات: الشاشة بتاخد القيم الجديدة فورًا.</summary>
    public void ReloadSettings(SeparationSettings settings)
    {
        Settings = settings;
        PrintWidthMm = settings.PrintWidthMm;
        Lpi = settings.LinePerInch;
        Dpi = settings.Dpi;
        OnPropertyChanged(nameof(MarkerLabel));
        // الشاشة بتفتح على آخر مقاس استخدمه الفني، والافتراضي في التفضيلات a4.
        _loadingSettings = true;
        PaperLabel = LabelOf(string.IsNullOrEmpty(settings.LastPaper) ? settings.PrintSize : settings.LastPaper);
        _loadingSettings = false;
        // قائمة الملفات الأخيرة بتتبني من الإعدادات، فمسحها من التفضيلات لازم يبان في نفس
        // اللحظة — قبل كده كان لازم يقفل البرنامج ويفتحه عشان القائمة تتمسح.
        RecentFiles.Clear();
        foreach (var recent in settings.RecentFiles.Where(File.Exists).Take(8)) RecentFiles.Add(RecentItem(recent));
        OnPropertyChanged(nameof(HasRecentFiles));
    }

    private bool _loadingSettings;

    private static string LabelOf(string size) => size switch
    {
        "a4" => "A4",
        "a3" => "A3",
        "a3plus" => "A3 Plus",
        _ => "مخصص",
    };

    private static string KeyOf(string label) => label switch
    {
        "A4" => "a4",
        "A3" => "a3",
        "A3 Plus" => "a3plus",
        _ => "custom",
    };

    /// <summary>آخر مقاس بيتحفظ فورًا — الشاشة بتفتح عليه في المرة الجاية.</summary>
    partial void OnPaperLabelChanged(string value)
    {
        OnPropertyChanged(nameof(IsCustomPaper));
        MarkDirty();
        if (_loadingSettings || Settings is null) return;
        Settings.LastPaper = KeyOf(value);
        Settings.PrintSize = KeyOf(value);
        try { Settings.Save(); }
        catch { /* الحفظ مش أساس لعرض الشاشة */ }
    }

    /// <summary>نص بلاطة العلامة في الرافعة.</summary>
    public string MarkerLabel
    {
        get
        {
            var name = Allam.Separation.Output.MarkerLibrary.Names
                .TryGetValue(Settings.SelectedMarkerId, out var n) ? n : "بدون";
            return $"علامة التسجيل: {name} · {Settings.MarkerSizeInch:0.00}\u200E بوصة";
        }
    }

    public bool HasFilms => Channels.Count > 0;

    /// <summary>أربع أفلام أو أكتر بيصغّروا البلاطات عشان كلهم يبانوا في كادر واحد.</summary>
    public double TileSize => Channels.Count >= 4 ? 128 : 160;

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

    /// <summary>
    /// أي تغيير على مجموعات الشاشة لازم يكون على خيط الواجهة. الأمر بيتنفّذ من الواجهة عادةً،
    /// لكن لو اتنفّذ من خيط تاني (أداة، اختبار، تشغيل آلي) الـCollectionView بيرمي استثناء
    /// وبيوقّع البرنامج — فبنجبر التحويل هنا بدل ما نعتمد على السياق.
    /// </summary>
    private static void OnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    // ---- التراجع (Ctrl+Z) ----
    private readonly Stack<(string Label, Action Apply)> _undo = new();

    public bool CanUndo => _undo.Count > 0;

    public string UndoLabel => _undo.Count == 0 ? "مفيش حاجة تترجع" : $"تراجع عن {_undo.Peek().Label}";

    private void PushUndo(string label, Action apply)
    {
        _undo.Push((label, apply));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(UndoLabel));
    }

    [RelayCommand]
    private void Undo()
    {
        if (_undo.Count == 0) return;
        var (label, apply) = _undo.Pop();
        apply();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(UndoLabel));
        Status = $"اترجعت الخطوة: {label}";
    }

    [ObservableProperty]
    private SeparationPaletteItem? _selectedSwatch;

    /// <summary>
    /// دمج البلاطة المختارة مع اللي بعدها: لوحة جديدة بقناع أقصى تغطية، **وفيلم جديد بيتكتب على القرص**،
    /// والتراجع بيرجّع اللوحتين الأصليتين بقناعهما. إعادة الرسم مش رفاهية: الشارة لوحدها كانت
    /// بتوهم الفني إن الدمج اتعمل، والفيلم اللي بيروح المطبعة لسه اللي قبل الدمج.
    /// </summary>
    [RelayCommand]
    private void MergeNext()
    {
        if (SelectedTile is null) return;
        var index = Channels.IndexOf(SelectedTile);
        if (index < 0 || index + 1 >= Channels.Count) return;

        var first = Channels[index];
        var second = Channels[index + 1];
        SyncFilmSettings();
        var mergedChannel = LayerMerger.Merge(first.Channel, second.Channel);
        var mergedPath = Path.Combine(Path.GetDirectoryName(first.FilmPath) ?? Path.GetTempPath(),
            $"{mergedChannel.Name}-مدموج.png");
        try
        {
            SeparationPipeline.RenderChannelToPng(mergedChannel, _options, mergedPath);
        }
        catch (InvalidOperationException ex)
        {
            Status = $"مفيش دمج — {ex.Message}";
            return;
        }

        var merged = new SeparationTile(mergedChannel, mergedPath)
        {
            MergedCount = first.MergedCount + second.MergedCount + 1,
            QualityScore = first.QualityScore,
        };
        Channels[index] = merged;
        Channels.RemoveAt(index + 1);
        SelectedTile = merged;
        PushUndo($"دمج {second.Name} في {first.Name}", () =>
        {
            Channels.Insert(Math.Min(index + 1, Channels.Count), second);
            Channels[index] = first;
            SelectedTile = first;
            OnPropertyChanged(nameof(HasFilms));
        });
        OnPropertyChanged(nameof(HasFilms));
        Status = $"اتدمجت {second.Name} في {first.Name} — فيلم واحد جديد وفيه الاتنين";
    }

    /// <summary>فك الدمج بيرجّع آخر بلاطة اتدمجت (بيحتاج إعادة توليد عشان ترجع درجاتها).</summary>
    [RelayCommand]
    private async Task UnmergeAsync()
    {
        if (SelectedTile is null || SelectedTile.MergedCount == 0) return;
        Status = "فك الدمج: بيعيد التوليد عشان الدرجات ترجع زي ما كانت";
        await GenerateFilmsAsync();
    }

    /// <summary>
    /// تبديل لون الحبر المختار من اللوحة. الفيلم بيشيل اسم الحبر وكوده، فتبديل اللون من غير
    /// إعادة رسم بيخلّي المطبعة تطبع الاسم القديم — البلاطة الجديدة بتيجي بفيلمها المعاد رسمه.
    /// </summary>
    [RelayCommand]
    private void ApplySwatch()
    {
        if (SelectedTile is null || SelectedSwatch is null) return;
        var tile = SelectedTile;
        var index = Channels.IndexOf(tile);
        var oldColor = tile.Channel.InkColor;
        var oldName = tile.Channel.Name;
        var recolored = RecolorTile(tile, SelectedSwatch.Color, SelectedSwatch.Name);
        if (recolored is null) return;
        if (index >= 0) Channels[index] = recolored;
        SelectedTile = recolored;
        PushUndo($"لون {oldName}", () =>
        {
            var back = RecolorTile(recolored, oldColor, oldName);
            if (index >= 0 && back is not null) Channels[index] = back;
            SelectedTile = back ?? tile;
        });
        Status = $"لون {recolored.Name}: {SelectedSwatch.Name} {recolored.InkHex}";
    }

    /// <summary>
    /// مزامنة إعدادات الفيلم من الشاشة للمحرك قبل أي إعادة رسم خارج التوليد الكامل.
    /// من غيرها، الفني اللي يغيّر الورق أو الدقة بعد التوليد ويعمل دمج بياخد فيلم بالمقاس القديم.
    /// </summary>
    private void SyncFilmSettings()
    {
        Settings.PrintWidthMm = PrintWidthMm;
        Settings.LinePerInch = Lpi;
        Settings.Dpi = Dpi;
        Settings.ApplyTo(_options);
        _options.Halftone.AnglePreset = AnglePresetLabel.StartsWith("45") ? "pair45" : "pair22";
        _options.Halftone.DotShape = DotShapeLabel == "بيضاوية" ? "oval" : "round";
    }

    /// <summary>بلاطة بلون حبر تاني وفيلم معاد رسمه — الكوفرج نفسه، الاسم والكود الجديد على الفيلم.</summary>
    private SeparationTile? RecolorTile(SeparationTile tile, Rgb color, string name)
    {
        var channel = new SeparationChannel
        {
            Name = name,
            InkColor = color,
            Coverage = tile.Channel.Coverage,
            Kind = tile.Channel.Kind,
            PressOrder = tile.Channel.PressOrder,
            AngleDegrees = tile.Channel.AngleDegrees,
            Visible = tile.Channel.Visible,
            IsFlat = tile.Channel.IsFlat,
        };
        var dir = Path.GetDirectoryName(tile.FilmPath) ?? Path.GetTempPath();
        var path = Path.Combine(dir, $"{name}-{color.Hex.TrimStart('#')}.png");
        SyncFilmSettings();
        try
        {
            SeparationPipeline.RenderChannelToPng(channel, _options, path);
        }
        catch (InvalidOperationException ex)
        {
            Status = $"مفيش تبديل لون — {ex.Message}";
            return null;
        }

        return new SeparationTile(channel, path)
        {
            MergedCount = tile.MergedCount,
            QualityScore = tile.QualityScore,
        };
    }

    /// <summary>طباعة الأفلام من طابور ويندوز — الحوار بيتفتح على الأفلام المولّدة.</summary>
    [RelayCommand]
    private void PrintFilms()
    {
        PrintChannels(Channels);
    }

    /// <summary>
    /// طباعة بلاطة واحدة: الزر اللي على البلاطة لازم يطبع اللي هو عليه. قبل كده الزر ده
    /// كان بينادي طباعة الكل، فالفني اللي عايز لوح واحد كان بيطبع الشغل كله ويحرق ورق وريك.
    /// </summary>
    [RelayCommand]
    private void PrintTile(SeparationTile? tile)
    {
        if (tile is null) return;
        PrintChannels([tile]);
    }

    /// <summary>الألواح اللي هتتطبع بالاسم ومسار الفيلم — منطق لوحده عشان يتختبر من غير فتح نافذة.</summary>
    public static IReadOnlyList<(string Name, string FilmPath)> PrintQueue(IEnumerable<SeparationTile> tiles)
        => tiles.Select(t => (t.Name, t.FilmPath)).ToList();

    /// <summary>حوار الطباعة على الألواح المطلوبة بس — بيستقبل لوح واحد أو كل الشريط.</summary>
    private void PrintChannels(IReadOnlyList<SeparationTile> tiles)
    {
        var queue = PrintQueue(tiles);
        if (queue.Count == 0) return;
        var window = new AllamErp.Wpf.Views.FilmPrintWindow(
            queue,
            PaperLabel,
            Settings.SelectedMarkerId != "none")
        {
            Owner = System.Windows.Application.Current?.MainWindow,
        };
        window.ShowDialog();
    }

    // ---- عرض الفيلم أو قناع الحبر (W1b) ----
    [ObservableProperty]
    private bool _viewInk;

    public string ViewModeLabel => ViewInk ? "عرض الحبر" : "عرض اللون";

    public string? CanvasImagePath => ShowProof && ProofImagePath is not null
        ? ProofImagePath
        : ViewInk
            ? SelectedTile?.MaskPath ?? SelectedTile?.FilmPath
            : SelectedTile?.FilmPath;

    /// <summary>نفس صورة الكانفس كنوع ImageSource — الربط بالنص بيرمي خطأ تحويل لما تكون null.</summary>
    public System.Windows.Media.ImageSource? CanvasImage =>
        AllamErp.Wpf.Controls.ImageSourceHelper.FromPath(CanvasImagePath);

    partial void OnViewInkChanged(bool value)
    {
        if (value && ShowProof) ShowProof = false;
        OnPropertyChanged(nameof(ViewModeLabel));
        OnPropertyChanged(nameof(CanvasImagePath));
        OnPropertyChanged(nameof(CanvasImage));
    }

    [RelayCommand]
    private void ToggleViewInk() => ViewInk = !ViewInk;

    // ---- شريط القوائم: الزوم والخلفية والمساطر (W1) ----
    public IReadOnlyList<string> ZoomOptions { get; } =
        new[] { "ملاءمة الشاشة", "الحجم الفعلي", "50%", "100%", "200%", "400%" };

    [ObservableProperty]
    private string _zoomOption = "ملاءمة الشاشة";

    partial void OnZoomOptionChanged(string value)
    {
        Zoom = value switch
        {
            "50%" => 0.5,
            "100%" => 1.0,
            "200%" => 2.0,
            "400%" => 4.0,
            _ => 1.0, // ملاءمة الشاشة / الحجم الفعلي: الكانفس بيتحوّل لمقاس العرض
        };
    }

    public IReadOnlyList<string> Backgrounds { get; } =
        new[] { "خلفية غامقة", "ورق أبيض", "شطرنج شفافية" };

    [ObservableProperty]
    private string _canvasBackground = "خلفية غامقة";

    /// <summary>خلفية الكانفس للعرض بس — مش بتأثر على الفيلم المصدَّر.</summary>
    public System.Windows.Media.Brush CanvasBrush => CanvasBackground switch
    {
        "ورق أبيض" => System.Windows.Media.Brushes.White,
        "شطرنج شفافية" => CheckerBrush(),
        _ => new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1E, 0x1E, 0x1E)),
    };

    partial void OnCanvasBackgroundChanged(string value) => OnPropertyChanged(nameof(CanvasBrush));

    private static System.Windows.Media.Brush CheckerBrush()
    {
        var group = new System.Windows.Media.DrawingGroup();
        const int size = 12;
        for (var y = 0; y < 4; y++)
            for (var x = 0; x < 4; x++)
                if ((x + y) % 2 == 0)
                    group.Children.Add(new System.Windows.Media.GeometryDrawing(
                        System.Windows.Media.Brushes.LightGray, null,
                        new System.Windows.Media.RectangleGeometry(new System.Windows.Rect(x * size, y * size, size, size))));
        return new System.Windows.Media.DrawingBrush(group)
        {
            TileMode = System.Windows.Media.TileMode.Tile,
            Viewport = new System.Windows.Rect(0, 0, size * 4, size * 4),
            ViewportUnits = System.Windows.Media.BrushMappingMode.Absolute,
        };
    }

    [ObservableProperty]
    private bool _showRulers;

    /// <summary>علامات المسطرة كل ١٠ مم بعرض الطباعة الحالي — ٩٦ بكسل للبوصة على الشاشة.</summary>
    public IReadOnlyList<RulerMark> RulerMarks
    {
        get
        {
            var marks = new List<RulerMark>();
            var pxPerMm = 96 / 25.4;
            var steps = (int)Math.Floor(PrintWidthMm / 10);
            for (var i = 0; i <= steps; i++)
                marks.Add(new RulerMark(i * 10 * pxPerMm, $"{i * 10}"));
            return marks;
        }
    }

    partial void OnShowRulersChanged(bool value) => OnPropertyChanged(nameof(RulerMarks));

    [RelayCommand]
    private void SetZoomOption(string? option)
    {
        if (!string.IsNullOrWhiteSpace(option)) ZoomOption = option;
    }

    [RelayCommand]
    private void SetBackground(string? background)
    {
        if (!string.IsNullOrWhiteSpace(background)) CanvasBackground = background;
    }

    // ---- شريط القوائم: فتح تصميم + حول ----
    [RelayCommand]
    private void OpenDesign()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختار التصميم",
            Filter = "تصميمات|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.svg|كل الملفات|*.*",
        };
        if (dialog.ShowDialog() == true) DesignPath = dialog.FileName;
    }

    [RelayCommand]
    private void ShowAbout()
    {
        var window = new AllamErp.Wpf.Views.AboutSeparationWindow
        {
            Owner = System.Windows.Application.Current?.MainWindow,
        };
        window.ShowDialog();
    }

    // ---- «فيه تغييرات مش مطبَّقة» + Cancel/Apply زي الفوتر المرجعي ----
    [ObservableProperty]
    private bool _isDirty;

    private (string Process, string Paper, double Width, int Lpi, double Dpi, double Angle,
        double Choke, bool Gray, bool Black, bool Solid, bool Cmy, double MaxInk)? _applied;

    private void MarkDirty()
    {
        if (_loadingSettings) return;
        IsDirty = true;
    }

    /// <summary>بيقفل التغييرات الحالية كـ«مطبَّقة» بعد توليد ناجح.</summary>
    private void RememberApplied()
    {
        _applied = (SelectedProcess, PaperLabel, PrintWidthMm, Lpi, Dpi, ChannelAngle, ChokeMm,
            IncludeGray, BlackLayer, SolidUnderbase, CmyOnly, MaxInk);
        IsDirty = false;
    }

    [RelayCommand]
    private async Task ApplyChangesAsync()
    {
        await GenerateFilmsAsync();
    }

    /// <summary>إلغاء: بيرجّع القيم اللي اتولدت بيها الأفلام الحالية.</summary>
    [RelayCommand]
    private void CancelChanges()
    {
        if (_applied is not { } applied)
        {
            IsDirty = false;
            return;
        }

        _loadingSettings = true;
        SelectedProcess = applied.Process;
        PaperLabel = applied.Paper;
        PrintWidthMm = applied.Width;
        Lpi = applied.Lpi;
        Dpi = applied.Dpi;
        ChannelAngle = applied.Angle;
        ChokeMm = applied.Choke;
        IncludeGray = applied.Gray;
        BlackLayer = applied.Black;
        SolidUnderbase = applied.Solid;
        CmyOnly = applied.Cmy;
        MaxInk = applied.MaxInk;
        _loadingSettings = false;
        IsDirty = false;
        Status = "اتلغت التغييرات — رجعنا لإعدادات الأفلام الحالية";
    }

    partial void OnPrintWidthMmChanged(double value) => MarkDirty();
    partial void OnLpiChanged(int value)
    {
        var clamped = Math.Clamp(value, 25, 65);
        if (clamped != value)
        {
            Lpi = clamped;
            return;
        }

        OnPropertyChanged(nameof(HalftoneLabel));
        MarkDirty();
    }
    partial void OnDpiChanged(double value) => MarkDirty();
    partial void OnIncludeGrayChanged(bool value) => MarkDirty();
    partial void OnBlackLayerChanged(bool value) => MarkDirty();
    partial void OnSolidUnderbaseChanged(bool value) => MarkDirty();
    partial void OnCmyOnlyChanged(bool value) => MarkDirty();
    partial void OnMaxInkChanged(double value) => MarkDirty();
    partial void OnBlackThresholdChanged(int value) => MarkDirty();
    partial void OnBlackStrengthChanged(double value) => MarkDirty();

    // ---- زاوية القناة (R3): بتتعدّل من الرافعة على الفيلم المختار ----
    [ObservableProperty]
    private double _channelAngle = 45;

    partial void OnChannelAngleChanged(double value)
    {
        if (SelectedTile is null) return;
        if (Math.Abs(SelectedTile.Channel.AngleDegrees - value) < 0.01) return;
        SelectedTile.Channel.AngleDegrees = value;
        MarkDirty();
        Status = $"زاوية {SelectedTile.Name}: {value:0.0}°";
    }

    partial void OnSelectedTileChanged(SeparationTile? value)
    {
        if (value is not null) ChannelAngle = value.Channel.AngleDegrees;
        OnPropertyChanged(nameof(CanvasImagePath));
        OnPropertyChanged(nameof(CanvasImage));
    }

    /// <summary>الشوك بالنقط — نفس القيمة بالمليمتر، والاتنين بيتسجلوا في اللوج.</summary>
    public double ChokePt
    {
        get => Math.Round(ChokeMm / 25.4 * 72, 2);
        set => ChokeMm = Math.Round(value / 72 * 25.4, 3);
    }

    partial void OnChokeMmChanged(double value) => OnPropertyChanged(nameof(ChokePt));

    // ---- الترابينج: ٠٫١–٠٫٥ مم على الحواف المشتركة ----
    [ObservableProperty]
    private bool _trapEnabled;

    [ObservableProperty]
    private double _trapMm = 0.2;

    public string TrapLabel
    {
        get
        {
            var px = Math.Max(1, (int)Math.Round(Dpi / 25.4 * Math.Clamp(TrapMm, 0.1, 0.5)));
            return $"{TrapMm:0.0#} مم = {px} بكسل على {Dpi:0} DPI";
        }
    }

    partial void OnTrapMmChanged(double value)
    {
        var clamped = Math.Clamp(Math.Round(value, 2), 0.1, 0.5);
        if (Math.Abs(clamped - value) > 0.0001) TrapMm = clamped;
        OnPropertyChanged(nameof(TrapLabel));
        MarkDirty();
    }

    partial void OnTrapEnabledChanged(bool value) => MarkDirty();

    /// <summary>تراب اتجاهي: الأفتح يمتد تحت الأغمق بس — مش الاتنين في بعض.</summary>
    [ObservableProperty]
    private bool _trapUnderDark;

    partial void OnTrapUnderDarkChanged(bool value) => MarkDirty();

    [ObservableProperty]
    private string _trapSummary = string.Empty;

    public bool HasTrapSummary => !string.IsNullOrWhiteSpace(TrapSummary);

    partial void OnTrapSummaryChanged(string value) => OnPropertyChanged(nameof(HasTrapSummary));

    // ---- الأرضية البيضا الأوتوماتيك من شفافية التصميم (شوك ١ مم) ----
    [ObservableProperty]
    private bool _autoUnderbase;

    /// <summary>حد أدنى لمساحة الأرضية ٠–٧٠٪ — صفر = الشوك ١ مم زي ما هو.</summary>
    [ObservableProperty]
    private int _underbaseFloorPercent;

    /// <summary>
    /// أرضية بيضا للتصميمات اللي مالهاش شفافية (JPEG بخلفية ورق): السيلويت بيتاخد من
    /// تغطية الحبر. مقفول = السلوك القديم (أرضية من الشفافية بس). مفتوح افتراضيًا لأن
    /// تصميم معتم على قماش غامق من غير أرضية بيضا = طبعة تالفة.
    /// </summary>
    [ObservableProperty]
    private bool _autoUnderbaseOpaque = true;

    [ObservableProperty]
    private string _underbaseSummary = string.Empty;

    public bool HasUnderbaseSummary => !string.IsNullOrWhiteSpace(UnderbaseSummary);

    partial void OnUnderbaseSummaryChanged(string value) => OnPropertyChanged(nameof(HasUnderbaseSummary));

    /// <summary>شوك الأرضية بالمليمتر (١ مم افتراضيًا) — بيتعرض جنب التشيك بوكس.</summary>
    [ObservableProperty]
    private double _underbaseShrinkMm = 1.0;

    public string UnderbaseLabel =>
        $"شوك {UnderbaseShrinkMm:0.0#} مم = {Math.Max(1, (int)Math.Round(UnderbaseShrinkMm / 25.4 * Dpi))} بكسل على {Dpi:0} DPI";

    partial void OnUnderbaseShrinkMmChanged(double value)
    {
        OnPropertyChanged(nameof(UnderbaseLabel));
        MarkDirty();
    }

    /// <summary>تحذير الخطوط الرفيعة: الشوك شال أكتر من ٤٠٪ من الأرضية.</summary>
    [ObservableProperty]
    private string _underbaseWarning = string.Empty;

    public bool HasUnderbaseWarning => !string.IsNullOrWhiteSpace(UnderbaseWarning);

    partial void OnUnderbaseWarningChanged(string value) => OnPropertyChanged(nameof(HasUnderbaseWarning));

    /// <summary>القيمة المقترحة في سطر التحذير — محمد بيقرر بضغطة.</summary>
    public double SuggestedShrinkMm => 0.5;

    public string SuggestedShrinkLabel => $"جرّب {SuggestedShrinkMm:0.0#} مم";

    [RelayCommand]
    private async Task ApplySuggestedShrinkAsync()
    {
        UnderbaseShrinkMm = SuggestedShrinkMm;
        await GenerateFilmsAsync();
    }

    partial void OnAutoUnderbaseChanged(bool value) => MarkDirty();

    partial void OnAutoUnderbaseOpaqueChanged(bool value) => MarkDirty();

    /// <summary>رسالة «الملف مش مقروء بطبقات» لملفات إليستريتور/PDF.</summary>
    [ObservableProperty]
    private string _layerHint = string.Empty;

    public bool HasLayerHint => !string.IsNullOrWhiteSpace(LayerHint);

    partial void OnLayerHintChanged(string value) => OnPropertyChanged(nameof(HasLayerHint));

    /// <summary>ملخص قياس الأفلام (±٠٫١ مم).</summary>
    [ObservableProperty]
    private string _measureSummary = string.Empty;

    public bool HasMeasureSummary => !string.IsNullOrWhiteSpace(MeasureSummary);

    partial void OnMeasureSummaryChanged(string value) => OnPropertyChanged(nameof(HasMeasureSummary));

    /// <summary>ملخص Pantone: أقرب مطابق لكل حبر والألوان اللي مالهاش مطابق قريب.</summary>
    [ObservableProperty]
    private string _pantoneSummary = string.Empty;

    public bool HasPantoneSummary => !string.IsNullOrWhiteSpace(PantoneSummary);

    partial void OnPantoneSummaryChanged(string value) => OnPropertyChanged(nameof(HasPantoneSummary));

    // ---- صفر شظايا (بند ٥) ----
    [ObservableProperty]
    private bool _cleanupEnabled = true;

    /// <summary>أقل مساحة جزيرة تفضل في الشبلونة — ٥٠ بكسل زي المرجع.</summary>
    [ObservableProperty]
    private int _minIslandPixels = 50;

    [ObservableProperty]
    private string _fragmentSummary = string.Empty;

    public bool HasFragmentSummary => !string.IsNullOrWhiteSpace(FragmentSummary);

    partial void OnFragmentSummaryChanged(string value) => OnPropertyChanged(nameof(HasFragmentSummary));

    partial void OnCleanupEnabledChanged(bool value) => MarkDirty();

    // ---- سد الفتحات الصغيرة (مقفول افتراضيًا، والحد ٠٫٢ مم لو اتفتح) ----

    /// <summary>المفتاح: بيسد الفراغات المحبوسة جوه الحبر اللي أصغر من الحد.</summary>
    [ObservableProperty]
    private bool _fillSmallHoles;

    /// <summary>أقصى قطر فتحة تتسد بالمليمتر — ٠٫٢ هو الافتراضي المتفق عليه.</summary>
    [ObservableProperty]
    private double _fillSmallHolesMm = 0.2;

    [ObservableProperty]
    private string _holesSummary = string.Empty;

    public bool HasHolesSummary => !string.IsNullOrWhiteSpace(HolesSummary);

    /// <summary>تحذير ظاهر للمستخدم: الحد الكبير ممكن يقفل بطن الحروف.</summary>
    public string HolesWarning => FillSmallHolesMm > 0.5
        ? "الحد كبير — ممكن يقفل بطن الحروف زي O و ب. راجع الحروف قبل الطباعة."
        : string.Empty;

    public bool HasHolesWarning => FillSmallHoles && FillSmallHolesMm > 0.5;

    partial void OnFillSmallHolesChanged(bool value)
    {
        OnPropertyChanged(nameof(HasHolesWarning));
        MarkDirty();
    }

    partial void OnFillSmallHolesMmChanged(double value)
    {
        var clamped = Math.Clamp(value, 0.05, 3);
        if (Math.Abs(clamped - value) > 0.0001)
        {
            FillSmallHolesMm = clamped;
            return;
        }

        OnPropertyChanged(nameof(HolesWarning));
        OnPropertyChanged(nameof(HasHolesWarning));
        MarkDirty();
    }

    partial void OnHolesSummaryChanged(string value) => OnPropertyChanged(nameof(HasHolesSummary));

    /// <summary>ملخص تقييم القناة الواحدة — درجة لكل شبلونة وأضعف واحدة.</summary>
    [ObservableProperty]
    private string _channelQualitySummary = string.Empty;

    public bool HasChannelQualitySummary => !string.IsNullOrWhiteSpace(ChannelQualitySummary);

    partial void OnChannelQualitySummaryChanged(string value)
        => OnPropertyChanged(nameof(HasChannelQualitySummary));

    partial void OnMinIslandPixelsChanged(int value)
    {
        var clamped = Math.Clamp(value, 1, 5000);
        if (clamped != value)
        {
            MinIslandPixels = clamped;
            return;
        }

        MarkDirty();
    }

    // ---- الهافتون: زاوية كل حبر + شكل النقطة (بند ٤) ----
    public IReadOnlyList<string> AnglePresetOptions { get; } = new[] { "22.5/67.5", "45/75" };

    [ObservableProperty]
    private string _anglePresetLabel = "22.5/67.5";

    public IReadOnlyList<string> DotShapeOptions { get; } = new[] { "دايرة", "بيضاوية" };

    [ObservableProperty]
    private string _dotShapeLabel = "دايرة";

    public string HalftoneLabel =>
        $"زوايا {AnglePresetLabel}° · نقطة {DotShapeLabel} · {Lpi} LPI";

    partial void OnAnglePresetLabelChanged(string value)
    {
        OnPropertyChanged(nameof(HalftoneLabel));
        MarkDirty();
    }

    partial void OnDotShapeLabelChanged(string value)
    {
        OnPropertyChanged(nameof(HalftoneLabel));
        MarkDirty();
    }

    partial void OnUnderbaseFloorPercentChanged(int value)
    {
        var clamped = Math.Clamp(value, 0, 70);
        if (clamped != value)
        {
            UnderbaseFloorPercent = clamped;
            return;
        }

        MarkDirty();
    }

    // ---- الورق المخصص والوحدة (R5) ----
    public bool IsCustomPaper => PaperLabel == "مخصص";

    [ObservableProperty]
    private string _paperUnit = "مم";

    partial void OnPaperUnitChanged(string value)
    {
        OnPropertyChanged(nameof(CustomWidthDisplay));
        OnPropertyChanged(nameof(CustomHeightDisplay));
    }

    /// <summary>عرض/ارتفاع الورقة المخصصة بالوحدة المختارة — التخزين دايمًا بالمليمتر.</summary>
    public double CustomWidthDisplay
    {
        get => FromMm(Settings.CustomWidthMm);
        set => Settings.CustomWidthMm = Math.Round(ToMm(value), 1);
    }

    public double CustomHeightDisplay
    {
        get => FromMm(Settings.CustomHeightMm);
        set => Settings.CustomHeightMm = Math.Round(ToMm(value), 1);
    }

    private double FromMm(double mm) => PaperUnit switch
    {
        "سم" => Math.Round(mm / 10, 2),
        "بوصة" => Math.Round(mm / 25.4, 2),
        _ => Math.Round(mm, 1),
    };

    private double ToMm(double value) => PaperUnit switch
    {
        "سم" => value * 10,
        "بوصة" => value * 25.4,
        _ => value,
    };

    // ---- الفيكتور: تقييم مسبق + تنظيف (R9 / S7) ----
    private Allam.Separation.Vector.VectorArt? _vectorArt;

    public bool ShowVectorPanel => SelectedProcess == "فيكتور";

    public bool IsVectorDesign => !string.IsNullOrWhiteSpace(DesignPath) &&
        DesignPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    private string _vectorVerdict = "ارسم مسار ملف SVG أو حمّله عشان يتفحص";

    [ObservableProperty]
    private int _vectorConfidence;

    [ObservableProperty]
    private string _vectorReasons = "";

    [ObservableProperty]
    private double _cleanupTolerance;

    [ObservableProperty]
    private string _cleanupSummary = "";

    partial void OnSelectedProcessChanged(string value)
    {
        OnPropertyChanged(nameof(ProcessHint));
        OnPropertyChanged(nameof(ShowVectorPanel));
        MarkDirty();
        if (ShowVectorPanel) RefreshVector();
    }

    partial void OnDesignPathChanged(string value)
    {
        RefreshVector();
        AddRecent(value);
        OnPropertyChanged(nameof(FileInfoLine));
    }

    partial void OnCleanupToleranceChanged(double value) => ApplyCleanup();

    /// <summary>بيقرا المتجه ويقيّمه — القراءة والأحكام من المحرك، مش من الواجهة.</summary>
    private void RefreshVector()
    {
        if (!IsVectorDesign || !File.Exists(DesignPath))
        {
            _vectorArt = null;
            VectorVerdict = "ارسم مسار ملف SVG أو حمّله عشان يتفحص";
            VectorConfidence = 0;
            VectorReasons = "";
            CleanupSummary = "";
            return;
        }

        var result = Allam.Separation.Vector.VectorPreflight.Analyze(DesignPath);
        _vectorArt = result.Art;
        VectorVerdict = result.VerdictLabel;
        VectorConfidence = result.ConfidencePercent;
        VectorReasons = string.Join(" · ", result.Reasons);
        ApplyCleanup();
    }

    /// <summary>التنظيف بيتحسب على طول، بس مفيش تغيير في التصميم نفسه — عرض للنتيجة.</summary>
    private void ApplyCleanup()
    {
        if (_vectorArt is null)
        {
            CleanupSummary = "";
            return;
        }

        var cleaned = Allam.Separation.Vector.VectorCleanup.Merge(_vectorArt, CleanupTolerance);
        CleanupSummary = cleaned.Removed == 0
            ? $"{cleaned.Before} لون مسطّح — التنظيف مش هيدمج حاجة بالتوليرانس ده"
            : $"{cleaned.Before} ← {cleaned.After} لون (اتدمج {cleaned.Removed})";
    }

    /// <summary>
    /// تحذير المقاس: الورقة اللي الفيلم طلع عليها، أو إن التصميم + الهوامش مش داخلين.
    /// الفيلم بيتطبع ١:١ — لو الورقة ضاقت بنرقّيها، ولو مفيش ورقة بتتسع بنرفض بالأرقام.
    /// </summary>
    [ObservableProperty]
    private string _filmWarning = string.Empty;

    public bool HasFilmWarning => !string.IsNullOrWhiteSpace(FilmWarning);

    /// <summary>
    /// صفر أفلام مش حالة مقبولة: الكانفس مايفضلش فاضي من غير سبب. لو الفصل رجع صفر
    /// (مثلاً التصميم + الهوامش مش داخلين في أي ورقة)، بنكتب السبب بالأرقام هنا.
    /// </summary>
    [ObservableProperty]
    private string _filmError = string.Empty;

    public bool HasFilmError => !string.IsNullOrWhiteSpace(FilmError);

    partial void OnFilmErrorChanged(string value) => OnPropertyChanged(nameof(HasFilmError));

    /// <summary>
    /// «صغّر للاتساع» زي البرنامج المرجعي: المعامل بيتحسب من الورقة والتصميم، بيتعرض بالأرقام،
    /// ومش بيتطبّق غير لما الفني يدوس. مفيش تحجيم تلقائي.
    /// </summary>
    [ObservableProperty]
    private double _fitWidthMm;

    public bool CanFitToSheet => FitWidthMm > 0 && FitWidthMm < PrintWidthMm - 0.05;

    public string FitSuggestion => CanFitToSheet
        ? $"هيصغّر لـ{FitWidthMm / PrintWidthMm * 100:0.0}٪ = {FitWidthMm:0.0} مم"
        : "";

    partial void OnFitWidthMmChanged(double value)
    {
        OnPropertyChanged(nameof(CanFitToSheet));
        OnPropertyChanged(nameof(FitSuggestion));
    }

    [RelayCommand]
    private async Task FitToSheetAsync()
    {
        if (!CanFitToSheet) return;
        var from = PrintWidthMm;
        // بنقرّب لتحت بـ٠٫١ مم عشان التحويل يفضل جوه الورقة بعد التقريب.
        var target = Math.Floor(FitWidthMm * 10) / 10;
        PrintWidthMm = target;
        Status = $"صغّر للاتساع: عرض الطباعة {from:0.0} ← {target:0.0} مم ({target / from * 100:0.0}٪)";
        await GenerateFilmsAsync();
    }

    partial void OnFilmWarningChanged(string value) => OnPropertyChanged(nameof(HasFilmWarning));

    /// <summary>
    /// تصدير الأفلام للطباعة. PDF هو الافتراضي: صفحة بمقاس الورقة الحقيقي بالمليمتر،
    /// وده اللي الريك (AccuRIP) أو المطبعة بيقراه صح. PNG بـpHYs للمعاينة والطوارئ.
    /// </summary>
    [RelayCommand]
    private async Task ExportForPrintAsync(string? format)
    {
        if (string.IsNullOrWhiteSpace(_sourcePath) || !File.Exists(_sourcePath))
        {
            OnUi(() => Status = "مفيش تصميم — اضغط توليد الأفلام الأول");
            return;
        }

        var kind = (format ?? "PDF").Trim().ToUpperInvariant();
        var output = kind switch
        {
            "PNG" => SeparationPipeline.FilmOutputFormat.Png,
            "TIFF" => SeparationPipeline.FilmOutputFormat.Tiff,
            _ => SeparationPipeline.FilmOutputFormat.Pdf,
        };
        var ext = output switch
        {
            SeparationPipeline.FilmOutputFormat.Png => ".png",
            SeparationPipeline.FilmOutputFormat.Tiff => ".tif",
            _ => ".pdf",
        };
        var dir = Path.Combine(Path.GetTempPath(), "allam-films-print", DateTime.Now.ToString("HHmmss"));
        Directory.CreateDirectory(dir);
        var source = _sourcePath;
        OnUi(() => Status = $"بيصدّر {kind} بمقاس الورقة...");

        var exportPipeline = new SeparationPipeline();
        var result = await Task.Run(() =>
        {
            var image = LoadDesignForExport(source);
            var files = exportPipeline.RunToFiles(image, _options,
                ch => Path.Combine(dir, $"{ch.Name}{ext}"), out var notes, output);
            return (Files: files, Notes: notes, Blocked: exportPipeline.BlockedLayouts.ToList());
        });

        OnUi(() =>
        {
            foreach (var note in result.Notes) Notes.Add(note);
            FitWidthMm = result.Blocked.Count == 0
                ? 0
                : Math.Round(result.Blocked.Min(l => l.MaxFittingWidthMm), 1);
            FilmError = result.Files.Count > 0 ? "" : ExplainNoFilms(result.Notes);
            FilmWarning = ExplainSheetWarnings(result.Files);
            QualitySummary = exportPipeline.Quality?.Summary ?? string.Empty;
            Status = result.Files.Count == 0
                ? "مفيش فيلم اتصدّر — شوف التحذير"
                : $"اتصدّر {result.Files.Count} {kind} — {dir}";
        });

        if (result.Files.Count > 0)
        {
            try
            {
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch
            {
                // فتح المجلد راحة مش أساس — التصدير نفسه تم.
            }
        }
    }

    /// <summary>
    /// تحذير الورقة: السبب واحد لكل الأفلام، فبيتكتب مرة واحدة وتحته سطر بأسماء الأحبار
    /// — بدل ما نفس النص يتكرر لكل حبر.
    /// </summary>
    private static string ExplainSheetWarnings(IReadOnlyList<SeparationPipeline.FilmFile> files)
    {
        var warned = files.Where(f => f.Layout?.Warning is not null).ToList();
        if (warned.Count == 0) return "";
        var reason = warned[0].Layout!.Warning!;
        if (warned.Count == 1) return reason;
        var inks = string.Join("، ", warned.Select(f => f.Channel.Name).Distinct());
        return reason + Environment.NewLine + "الأحبار: " + inks;
    }

    /// <summary>سبب صفر أفلام بالنص — التحذير من المحرك لو موجود، وإلا ملاحظات الفصل.</summary>
    private static string ExplainNoFilms(IReadOnlyList<string> notes)
    {
        var blocked = notes.Where(n => n.Contains("مفيش فيلم")).ToList();
        if (blocked.Count > 0)
        {
            // السبب واحد لكل الأحبار، فبيتكتب مرة واحدة — وتحته سطر واحد بأسماء اللي فشل.
            var inks = new List<string>();
            var reason = "";
            foreach (var note in blocked)
            {
                var split = note.IndexOf(':');
                if (split > 0) inks.Add(note[..split].Trim());
                var rest = split > 0 ? note[(split + 1)..].Trim() : note.Trim();
                if (rest.StartsWith("مفيش فيلم", StringComparison.Ordinal))
                    rest = rest["مفيش فيلم".Length..].TrimStart(' ', '—', '-').Trim();
                if (reason.Length == 0) reason = rest;
            }

            return reason + "\nالأحبار اللي فشلت: " + string.Join("، ", inks.Distinct());
        }
        var first = notes.FirstOrDefault();
        return first is null
            ? "مفيش فيلم اتولّد — الفصل رجع صفر قنوات. جرّب تصميمًا فيه لونين على الأقل أو قلّل حد المساحة (0.5٪)."
            : "مفيش فيلم اتولّد — " + first;
    }

    /// <summary>الإجراء الأساسي الوحيد: توليد الأفلام.</summary>
    [RelayCommand]
    private async Task GenerateFilmsAsync()
    {
        if (string.IsNullOrWhiteSpace(DesignPath) || !File.Exists(DesignPath))
        {
            OnUi(() => Status = "اختار ملف التصميم الأول");
            return;
        }

        // المتجه: بيتقرا ويتقيّم ويتنظف فوق، وهنا بيترسم على شبكة بكسلات الفيلم نفسها.
        // مفيش أي تحويل لـPNG في النص — الرسم بيقع على نفس شبكة الشبلونة، فحدود الأفلام
        // بتبقى حادة زي المتجه مش زي صورة مكبّرة. الرفض بيتقال بالنص، مش بتخطي صامت.
        Allam.Separation.Vector.SvgRenderResult? rendered = null;
        if (IsVectorDesign)
        {
            var renderOptions = new Allam.Separation.Vector.SvgRenderOptions(PrintWidthMm, Dpi);
            var renderPath = DesignPath;
            rendered = await Task.Run(() => Allam.Separation.Vector.SvgRasterizer.Render(renderPath, renderOptions));
            if (!rendered.Ok)
            {
                var problems = rendered.Problems;
                var renderNotes = rendered.Notes;
                OnUi(() =>
                {
                    FilmError = rendered.Message;
                    Status = "المتجه مش بيترسم — السبب مكتوب تحت";
                    Channels.Clear();
                    Notes.Clear();
                    foreach (var problem in problems) Notes.Add(problem);
                    foreach (var note in renderNotes) Notes.Add(note);
                    OnPropertyChanged(nameof(HasFilms));
                });
                return;
            }

            foreach (var note in rendered.Notes) Notes.Add(note);
        }

        var path = DesignPath;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        _cts = new System.Threading.CancellationTokenSource();
        var token = _cts.Token;
        OnUi(() =>
        {
            Status = "بيقرا التصميم...";
            IsBusy = true;
            ProgressText = "1/3 قراءة التصميم";
            // الشريط مش بيتمسح هنا: لو الإلغاء جه في النص، أفلام الفني القديمة تفضل مكانها.
            Notes.Clear();
            OnPropertyChanged(nameof(HasFilms));
        });

        // إليستريتور/PDF: مش بنفصل ألوان ونطلّع نتيجة مش متوقعة — بنقول للمستخدم يحفظ PSD.
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".ai" or ".pdf")
        {
            var probe = Allam.Separation.Import.PdfLayerProbe.Probe(path);
            var message = probe.HasLayers
                ? $"{probe.Note} احفظ الملف PSD من فوتوشوب/إليستريتور أو صدّر الطبقات."
                : "الملف مش مقروء بطبقات — احفظه PSD من فوتوشوب/إليستريتور أو صدّر طبقات.";
            OnUi(() =>
            {
                FilmError = message;
                LayerHint = message;
                Status = "الملف مش هيترفع كطبقات — مفيش فصل ألوان.";
                Notes.Clear();
                Notes.Add(message);
            });
            return;
        }

        // PSD: الملف بيتقرأ بطبقاته، وكل طبقة بتبقى حبر باسمها — والمدمج بيتعرض على الكانفس.
        Allam.Separation.Import.PsdReader.PsdDocument? psd = null;
        if (path.EndsWith(".psd", StringComparison.OrdinalIgnoreCase))
        {
            psd = await Task.Run(() => Allam.Separation.Import.PsdReader.Read(path));
        }

        var image = rendered?.Image
            ?? await Task.Run(() => psd is null ? RasterImporter.Load(path) : psd.Flatten());
        _options.Layers = psd?.Layers;

        // ملف متجه بيتفصل دايماً كفيكتور مسطّح: CMYK والمونوتون مسار الصور،
        // والفني اللي فتح SVG عايز حدود صلبة مش شبكة.
        _options.Process = IsVectorDesign
            ? SeparationProcess.VectorFlatArt
            : SelectedProcess switch
            {
                "CMYK هافتون" => SeparationProcess.CmykHalftone,
                "مونوتون" => SeparationProcess.MonotoneHalftone,
                "فيكتور" => SeparationProcess.VectorFlatArt,
                _ => SeparationProcess.SpotColor,
            };
        Settings.PrintWidthMm = PrintWidthMm;
        Settings.LinePerInch = Lpi;
        Settings.Dpi = Dpi;
        Settings.ApplyTo(_options);
        // المتجه الكبير: الراسم بينزل الدقة لوحده (٧٢٠ ← ٦٠٠ ← ٤٨٠ ← ٣٦٠)، والفصل لازم
        // يمشي على نفس الرقم — وإلا الفيلم يتكبّر تاني وتضيع الحِدّة اللي اتعملت عشانها.
        if (rendered is { EffectiveDpi: > 0 } && Math.Abs(rendered.EffectiveDpi - Dpi) > 0.01)
            _options.Dpi = rendered.EffectiveDpi;
        _options.Trap.Enabled = TrapEnabled;
        _options.Trap.Mm = Math.Clamp(TrapMm, 0.1, 0.5);
        _options.Trap.UnderDarkOnly = TrapUnderDark;
        _options.Spot.IncludeGray = IncludeGray;
        _options.Spot.BlackLayer = BlackLayer;
        _options.Spot.BlackThreshold = BlackThreshold;
        _options.Spot.BlackStrengthPercent = BlackStrength;
        _options.Underbase.Solid = SolidUnderbase;
        // لون التيشيرت المختار لازم يوصل للمحرك: عليه بيتحدد شيل الأرضية والأرضية البيضا.
        _options.GarmentColor = GarmentHex.Length == 6 ? Rgb.FromHex("#" + GarmentHex) : Rgb.White;
        _options.GarmentKnown = true;
        _options.Cleanup.Enabled = CleanupEnabled;
        _options.Cleanup.MinIslandPixels = MinIslandPixels;
        _options.Cleanup.FillSmallHolesMm = FillSmallHoles ? Math.Clamp(FillSmallHolesMm, 0.05, 3) : 0;
        // معاينة قبل/بعد في البلاطة: نسخة القناع قبل التنضيف (بتتحسب في الشاشة بس).
        _options.KeepBeforePreview = true;
        // تقييم القناة الواحدة بعد الفصل (مساحة مقابل التصميم + تشتّت + غبار).
        _options.ComputeChannelQuality = true;
        _options.Halftone.AnglePreset = AnglePresetLabel.StartsWith("45") ? "pair45" : "pair22";
        _options.Halftone.DotShape = DotShapeLabel == "بيضاوية" ? "oval" : "round";
        _options.Underbase.AutoFromTransparency = AutoUnderbase;
        _options.Underbase.AutoFromOpaque = AutoUnderbaseOpaque;
        _options.Underbase.MinAreaPercent = UnderbaseFloorPercent;
        _options.Underbase.AutoShrinkMm = UnderbaseShrinkMm;
        _options.Underbase.ChokeMm = ChokeMm;
        Notes.Add($"الشوك: {ChokeMm:0.###} مم = {ChokePt:0.##} pt");
        _options.Cmyk.CmyOnly = CmyOnly;
        _options.Cmyk.MaxTotalInkPercent = MaxInk;
        _sourcePath = path;

        OnUi(() =>
        {
            SourceName = Path.GetFileName(path);
            Status = "بيفصل الألوان...";
        });

        var outDir = Path.Combine(Path.GetTempPath(), "allam-films", DateTime.Now.ToString("HHmmss"));
        Directory.CreateDirectory(outDir);

        // لقطة قبل التوليد: من غيرها، اللي بيتلاقي بعد الكراش هو آخر توليد *نجح* مش الشغل الجاري.
        SaveRecoverySnapshot("توليد شغال — الأفلام لسه ما خلصتش");
        OnUi(() => ProgressText = $"2/3 فصل الألوان — {ArFormat.Isolate($"{SelectedProcess} / {PaperLabel} / {Lpi}")} LPI");
        var pipeline = new SeparationPipeline();
        IReadOnlyList<SeparationPipeline.FilmFile> files;
        IReadOnlyList<string> notes;
        List<Allam.Separation.Output.FilmLayout> blocked;
        Dictionary<string, (string? Before, string? After)> previews;
        try
        {
            (files, notes, blocked, previews) = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var f = pipeline.RunToFiles(image, _options,
                    ch => Path.Combine(outDir, $"{ch.Name}.png"), out var n,
                    SeparationPipeline.FilmOutputFormat.Png,
                    ch => Path.Combine(outDir, $"{ch.Name}-حبر.png"), token, null, releaseImage: true);
                token.ThrowIfCancellationRequested();
                // معاينة قبل/بعد بنفس المقاس: صورة القناة قبل التنضيف وصورتها بعده.
                var preview = new Dictionary<string, (string? Before, string? After)>();
                foreach (var file in f)
                {
                    var after = WritePreview(file.Channel.Coverage,
                        Path.Combine(outDir, $"{file.Channel.Name}-معاينة-بعد.png"));
                    var before = file.Channel.BeforeCoverage is null
                        ? null
                        : WritePreview(file.Channel.BeforeCoverage,
                            Path.Combine(outDir, $"{file.Channel.Name}-معاينة-قبل.png"));
                    preview[file.Channel.Name] = (before, after);
                }
                return (f, n, pipeline.BlockedLayouts.ToList(), preview);
            }, token);
        }
        catch (OperationCanceledException)
        {
            // اللي اتكتب فعلًا بيتعدّ قبل المسح، والرسالة بتقول الرقم والحقيقة.
            var written = 0;
            try { written = Directory.Exists(outDir) ? Directory.GetFiles(outDir).Length : 0; } catch { }
            try { if (Directory.Exists(outDir)) Directory.Delete(outDir, true); } catch { }
            OnUi(() =>
            {
                IsBusy = false;
                ProgressText = string.Empty;
                Status = written == 0
                    ? "اتلغى التوليد — مفيش ملفات اتكتبت"
                    : $"اتلغى التوليد — كان اتكتب {written} ملف ناقص في {outDir}، واتمسحوا";
                ShowToast(written == 0
                    ? "اتلغى التوليد قبل ما يبدأ"
                    : $"اتلغى التوليد — اتمسح {written} ملف ناقص");
            });
            return;
        }

        var result = (Files: files, Notes: notes, Blocked: blocked, Previews: previews);
        OnUi(() => ProgressText = "3/3 تجهيز البلاطات واللوحة");

        OnUi(() =>
        {
            foreach (var note in result.Notes) Notes.Add(note);
            // النجاح بس هو اللي بيستبدل الشريط — مش بداية التوليد.
            Channels.Clear();
            foreach (var file in result.Files)
            {
                result.Previews.TryGetValue(file.Channel.Name, out var preview);
                Channels.Add(new SeparationTile(file.Channel, file.Path,
                    Path.Combine(outDir, $"{file.Channel.Name}-حبر.png"), preview.Before, preview.After));
            }
            SelectedTile = Channels.FirstOrDefault();
            // تاب «سبوت» = الألوان المكتشفة في التصميم، وكل واحد معاه تغطيته.
            DetectedSwatches.Clear();
            foreach (var tile in Channels)
                DetectedSwatches.Add(SeparationPaletteItem.FromColor(tile.Name, tile.Channel.InkColor,
                    $"{tile.Channel.InkPercent:0.00}٪"));
            if (PaletteTab != "مخصص" && PaletteTab != "قياسي") SelectedSwatch = DetectedSwatches.FirstOrDefault();
            // «صغّر للاتساع»: أقصى عرض يدخل في الورقة من التحويلات المرفوضة (لو فيه).
            FitWidthMm = result.Blocked.Count == 0
                ? 0
                : Math.Round(result.Blocked.Min(l => l.MaxFittingWidthMm), 1);
            FilmError = result.Files.Count > 0 ? "" : ExplainNoFilms(result.Notes);
            FilmWarning = ExplainSheetWarnings(result.Files);
            QualitySummary = pipeline.Quality?.Summary ?? string.Empty;
            OnPropertyChanged(nameof(TileSize));
            TrapSummary = pipeline.Trap?.Summary ?? string.Empty;
            FragmentSummary = pipeline.Fragments?.Summary ?? string.Empty;
            HolesSummary = pipeline.Holes?.Summary ?? string.Empty;
            ChannelQualitySummary = pipeline.ChannelQuality?.Summary ?? string.Empty;
            if (pipeline.ChannelQuality is { } qualityReport)
                foreach (var tile in Channels)
                {
                    var row = qualityReport.Channels.FirstOrDefault(c => c.Name == tile.Name);
                    tile.QualityScore = row is null ? null : (int)Math.Round(row.Score);
                }
            MeasureSummary = pipeline.Measure?.Summary ?? string.Empty;
            if (pipeline.Measure is not null && Channels.Count > 0)
            {
                try
                {
                    // تقرير القياس بيتكتب مع كل تصدير — الورشة تقدر تطابقه على الفيلم المطبوع.
                    var reportPath = Path.Combine(Path.GetDirectoryName(Channels[0].FilmPath) ?? Path.GetTempPath(),
                        "قياس-الأفلام.txt");
                    File.WriteAllLines(reportPath, pipeline.Measure.ToLines());
                }
                catch
                {
                    // كتابة التقرير راحة مش أساس — التصدير نفسه تم.
                }
            }

            PantoneSummary = Channels.Count == 0
                ? string.Empty
                : Allam.Separation.Separation.PantoneMatcher
                    .Build(Channels.Select(c => c.Channel).ToList()).Summary;
            var underbaseReport = pipeline.Underbase;
            UnderbaseSummary = underbaseReport is null
                ? string.Empty
                : underbaseReport.Applied
                    ? $"أرضية بيضا: {(underbaseReport.ShrunkPixels).ToString("N0", CultureInfo.InvariantCulture)} بكسل — شوك فعلي {underbaseReport.EffectiveShrinkPx} من {underbaseReport.ShrinkPx} بكسل"
                    : $"أرضية بيضا: اتخطّت — {underbaseReport.Reason}";
            // الخطوط الرفيعة: الشوك بياكل الأرضية، فبنقولها بالأرقام ونقترح قيمة جاهزة.
            UnderbaseWarning = underbaseReport?.ThinLineRisk == true
                ? $"الأرضية بتضيع على الخطوط الرفيعة — الشوك شال "
                  + $"{underbaseReport.ShrinkRemovedShare * 100:0}٪ من المساحة. "
                  + $"قلّل الشوك أو ارفع الحد الأدنى للمساحة (جرّب {SuggestedShrinkMm:0.0#} مم)."
                : string.Empty;
            if (underbaseReport?.ThinLineRisk == true)
            {
                QualitySummary = string.IsNullOrWhiteSpace(QualitySummary)
                    ? UnderbaseWarning
                    : $"{QualitySummary} · {UnderbaseWarning}";
            }
            Status = $"{Channels.Count} فيلم جاهز — {ArFormat.Isolate($"{SelectedProcess} / {PaperLabel} / {Lpi}")} LPI — {stopwatch.Elapsed.TotalSeconds:0.0} ث";
            RememberApplied();
            OnPropertyChanged(nameof(HasFilms));
            OnPropertyChanged(nameof(CanvasImagePath));
        OnPropertyChanged(nameof(CanvasImage));
            OnPropertyChanged(nameof(FileInfoLine));
            IsBusy = false;
            ProgressText = string.Empty;
            ShowToast($"{Channels.Count} فيلم جاهز — {ArFormat.Isolate($"{SelectedProcess} / {PaperLabel}")}");
            SaveRecoverySnapshot();
        });
    }

    // ---- ملفات أخيرة: آخر ٨ تصميمات اتفتحت، في قائمة «ملف» ----
    public ObservableCollection<SeparationRecentItem> RecentFiles { get; } = new();

    /// <summary>حجم واجهة القسم من التفضيلات — بيغيّر خط الشاشة كلها.</summary>
    public string UiScale => Settings.UiScale;

    public double UiFontSize => Settings.UiScale switch
    {
        "صغير" => 11,
        "كبير" => 15,
        _ => 13,
    };

    public bool HasRecentFiles => RecentFiles.Count > 0;

    private void AddRecent(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!Settings.KeepRecentFiles) return;
        var existing = RecentFiles.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) RecentFiles.Remove(existing);
        RecentFiles.Insert(0, RecentItem(path));
        while (RecentFiles.Count > 8) RecentFiles.RemoveAt(RecentFiles.Count - 1);
        OnPropertyChanged(nameof(HasRecentFiles));
        Settings.RecentFiles = RecentFiles.Select(r => r.Path).ToList();
        try { Settings.Save(); } catch (Exception) { /* قائمة الملفات مش بتوقف الشغل */ }
    }

    [RelayCommand]
    private void OpenRecent(SeparationRecentItem? item)
    {
        if (item is null) return;
        if (!File.Exists(item.Path))
        {
            RecentFiles.Remove(item);
            OnPropertyChanged(nameof(HasRecentFiles));
            ShowToast("الملف ده اتنقل أو اتمسح — اتشال من القائمة");
            return;
        }

        DesignPath = item.Path;
        ShowToast($"اتفتح: {item.Name}");
    }

    /// <summary>عنصر قائمة بصورته المصغّرة — التوليد بيتخزن في مجلد بيانات القسم.</summary>
    private static SeparationRecentItem RecentItem(string path)
    {
        var cache = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamErp", "sep-thumbs");
        var thumb = Allam.Separation.Output.DesignThumbnail.GetOrCreate(path, cache);
        return new SeparationRecentItem(path, thumb);
    }

    /// <summary>تقرير جودة الفصل بالأرقام (ألوان/أحبار/ΔE) — بيتكتب تحت الكروت.</summary>
    [ObservableProperty]
    private string _qualitySummary = string.Empty;

    public bool HasQuality => !string.IsNullOrWhiteSpace(QualitySummary);

    partial void OnQualitySummaryChanged(string value) => OnPropertyChanged(nameof(HasQuality));

    /// <summary>تقييم مسبق مختصر لكل عملية — تحت كروت العمليات مباشرة.</summary>
    public string ProcessHint => SelectedProcess switch
    {
        "CMYK هافتون" => "4 قنوات — GCR بدون ICC (ملف التعريف بيتظبط في الريك)",
        "مونوتون" => "حبر واحد بتدرّج — مناسب للأسود والدرجات",
        "فيكتور" => "SVG — تقييم مسبق وتنظيف ألوان قبل الفصل",
        _ => "حبر لكل لون في التصميم — الحبر السادة بيتطبع سادة",
    };

    // ---- تقدّم التوليد + إلغاء (شاشة تقدّم حقيقية مش مؤشر دوّار) ----
    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _progressText = string.Empty;

    public bool CanCancel => IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanCancel));

    private System.Threading.CancellationTokenSource? _cts;

    [RelayCommand]
    private void CancelGenerate()
    {
        if (_cts is null || _cts.IsCancellationRequested) return;
        _cts.Cancel();
        ProgressText = "بيلغي…";
        ShowToast("اتطلب الإلغاء — هيقف عند أول خطوة");
    }

    /// <summary>
    /// نسخة استرداد بعد كل توليد: التصميم والعملية والورق والعرض والشوك والأحبار.
    /// لو الجهاز قفل بعد كده، شاشة الاسترداد بتلاقي النسخة دي وترجّع الشغل.
    /// </summary>
    private void SaveRecoverySnapshot(string note = "")
    {
        if (string.IsNullOrWhiteSpace(DesignPath)) return;
        _recovery.Save(new RecoverySnapshot(
            Guid.NewGuid().ToString("N")[..12],
            DateTimeOffset.Now,
            DesignPath,
            SelectedProcess,
            PaperLabel,
            PrintWidthMm,
            Lpi,
            Dpi,
            ChokeMm,
            Channels.Select(c => c.Name).ToList(),
            string.IsNullOrWhiteSpace(note) ? FilmWarning : note));
        Settings.LastDesignPath = DesignPath;
        try { Settings.Save(); } catch (Exception) { }
    }

    // ---- مقاس الصورة على الكانفس (عرض ← مقاس الصورة) ----
    public IReadOnlyList<string> ImageSizeModes { get; } =
        new[] { "ملاءمة", "افتراضي", "الحجم الأصلي", "توسيط" };

    [ObservableProperty]
    private string _imageSizeMode = "ملاءمة";

    /// <summary>الحجم الأصلي = بيكسل الفيلم زي ما هو؛ الباقي بيتّسع للكانفس.</summary>
    public System.Windows.Media.Stretch CanvasImageStretch => ImageSizeMode == "الحجم الأصلي"
        ? System.Windows.Media.Stretch.None
        : System.Windows.Media.Stretch.Uniform;

    public System.Windows.HorizontalAlignment CanvasImageHAlign => ImageSizeMode == "توسيط"
        ? System.Windows.HorizontalAlignment.Center
        : System.Windows.HorizontalAlignment.Center;

    public string ImageSizeNote => ImageSizeMode switch
    {
        "افتراضي" => "1:1 على مقاس الطباعة",
        "الحجم الأصلي" => "بكسل الفيلم كما هو (بدون تصغير)",
        "توسيط" => "في نص الكانفس",
        _ => "ملاءمة للكانفس",
    };

    partial void OnImageSizeModeChanged(string value)
    {
        if (value == "الحجم الأصلي") Zoom = 1.0;
        OnPropertyChanged(nameof(CanvasImageStretch));
        OnPropertyChanged(nameof(CanvasImageHAlign));
        OnPropertyChanged(nameof(ImageSizeNote));
        ShowToast($"مقاس الصورة: {value} — {ImageSizeNote}");
    }

    [RelayCommand]
    private void SetImageSize(string? mode)
    {
        if (!string.IsNullOrWhiteSpace(mode)) ImageSizeMode = mode;
    }

    // ---- توست: تأكيد الإجراء من غير نافذة منبثقة ----
    [ObservableProperty]
    private string _toast = string.Empty;

    public bool HasToast => !string.IsNullOrWhiteSpace(Toast);

    partial void OnToastChanged(string value) => OnPropertyChanged(nameof(HasToast));

    private System.Windows.Threading.DispatcherTimer? _toastTimer;

    public void ShowToast(string message)
    {
        Toast = message;
        _toastTimer?.Stop();
        _toastTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5),
        };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            Toast = string.Empty;
        };
        _toastTimer.Start();
    }

    /// <summary>سطر بيانات الملف تحت الكانفس: المصدر والمقاس والدقة والعدد.</summary>
    public string FileInfoLine => string.IsNullOrWhiteSpace(SourceName)
        ? "مفيش ملف مفتوح"
        : $"{SourceName} — عرض الطباعة {PrintWidthMm:0.#} مم — {Dpi} DPI — {Channels.Count} حبر";

    // ---- معاينة على لون التيشيرت (Proof Positive) ----
    public IReadOnlyList<string> GarmentOptions { get; } = new[]
    {
        "أبيض #FFFFFF", "أسود #000000", "رمادي فاتح #C9C9C9",
        "بيچ #E8DCC4", "أحمر #C0392B", "أزرق #1F3A93",
    };

    [ObservableProperty]
    private string _garment = "أبيض #FFFFFF";

    public string GarmentHex => Garment.Contains('#')
        ? Garment[(Garment.IndexOf('#') + 1)..].Trim()
        : "FFFFFF";

    [ObservableProperty]
    private string? _proofImagePath;

    [ObservableProperty]
    private bool _showProof;

    public string ProofLabel => ShowProof ? "عرض الفيلم" : "معاينة على التيشيرت";

    partial void OnShowProofChanged(bool value)
    {
        OnPropertyChanged(nameof(ProofLabel));
        OnPropertyChanged(nameof(CanvasImagePath));
        OnPropertyChanged(nameof(CanvasImage));
    }

    partial void OnGarmentChanged(string value) => ShowToast($"لون التيشيرت: {value}");

    [RelayCommand]
    private async Task ToggleProofAsync()
    {
        if (ShowProof)
        {
            ShowProof = false;
            ShowToast("رجعت لعرض الفيلم");
            return;
        }

        if (Channels.Count == 0)
        {
            ShowToast("مفيش أفلام تعمل عليها معاينة — ولّد الأفلام الأول");
            return;
        }

        Status = "بيعمل معاينة على لون التيشيرت...";
        var path = await Task.Run(BuildProof);
        if (path is null)
        {
            Status = "المعاينة مش ممكنة";
            ShowToast("المعاينة محتاجة أفلام PNG على القرص");
            return;
        }

        ProofImagePath = path;
        ShowProof = true;
        Status = $"معاينة على {Garment} — {Channels.Count} حبر";
        ShowToast($"معاينة على {Garment} — بتحسب تغطية كل حبر على اللون ده");
    }

    /// <summary>
    /// تحميل التصميم للتصدير: SVG بيترسم على شبكة الفيلم (نفس اللي بيحصل في التوليد)،
    /// وأي ملف نقطي زي ما هو. الرسم بيتم بنفس العرض والدقة المختارين في الشاشة.
    /// </summary>
    private Allam.Separation.Core.PixelBuffer LoadDesignForExport(string path)
    {
        if (!path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return RasterImporter.Load(path);

        var render = Allam.Separation.Vector.SvgRasterizer.Render(path,
            new Allam.Separation.Vector.SvgRenderOptions(_options.PrintWidthMm, _options.Dpi));
        if (!render.Ok || render.Image is null)
            throw new InvalidOperationException(render.Message);
        return render.Image;
    }

    private static System.Windows.Media.Imaging.BitmapImage? LoadScaled(string path, int maxWidth)
    {
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = maxWidth;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// معاينة صغيرة (عرض ١٢٠ بكسل) لقناع: أبيض = مفيش حبر، أسود = حبر.
    /// «قبل» و«بعد» بيتكتبوا بنفس المقاس عشان العين تقارن، ومش بيتحجّم معهم الشاشة.
    /// </summary>
    private static string? WritePreview(Allam.Separation.Core.Mask mask, string path, int targetWidth = 120)
    {
        try
        {
            // تصغير بمتوسط التغطية (مش أقرب بكسل): الخط الرفيع والفتحة الصغيرة بيبانوا
            // كدرجة رمادية بدل ما يختفوا، والمعاينة تفضل بنفس مساحة البلاطة.
            var scale = Math.Min(1.0, targetWidth / (double)mask.Width);
            var width = Math.Max(1, (int)Math.Round(mask.Width * scale));
            var height = Math.Max(1, (int)Math.Round(mask.Height * scale));
            var rows = new List<byte[]>(height);
            for (var y = 0; y < height; y++)
            {
                var row = new byte[width];
                var y0 = y * mask.Height / height;
                var y1 = Math.Max(y0 + 1, (y + 1) * mask.Height / height);
                for (var x = 0; x < width; x++)
                {
                    var x0 = x * mask.Width / width;
                    var x1 = Math.Max(x0 + 1, (x + 1) * mask.Width / width);
                    long ink = 0;
                    long total = 0;
                    for (var sy = y0; sy < y1; sy++)
                    for (var sx = x0; sx < x1; sx++)
                    {
                        total++;
                        if (mask[sx, sy] != 0) ink++;
                    }
                    row[x] = (byte)Math.Clamp(255 - ink * 255 / Math.Max(1, total), 0, 255);
                }
                rows.Add(row);
            }

            Allam.Separation.Output.PngGrayWriter.Write(path, width, height, 96, rows);
            return path;
        }
        catch
        {
            return null;   // المعاينة راحة مش أساس — الفيلم نفسه اتكتب خلاص.
        }
    }

    private static byte[] Pixels(System.Windows.Media.Imaging.BitmapSource src, out int w, out int h)
    {
        w = src.PixelWidth;
        h = src.PixelHeight;
        var buf = new byte[w * h * 4];
        var conv = new System.Windows.Media.Imaging.FormatConvertedBitmap(
            src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        conv.CopyPixels(buf, w * 4, 0);
        return buf;
    }

    /// <summary>
    /// المعاينة الحقيقية: كل فيلم بيتحسب كغطاء (أسود = تغطية كاملة) فوق لون التيشيرت،
    /// فالفني بيشوف الشغل على القماش قبل ما يطبع — نفس فكرة Proof Positive.
    /// </summary>
    private string? BuildProof()
    {
        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter
            .ConvertFromString("#" + GarmentHex);
        byte[]? canvas = null;
        var w = 0;
        var h = 0;
        foreach (var tile in Channels)
        {
            if (!File.Exists(tile.FilmPath)) continue;
            var frame = LoadScaled(tile.FilmPath, 900);
            if (frame is null) continue;
            var film = Pixels(frame, out var fw, out var fh);
            if (canvas is null)
            {
                w = fw;
                h = fh;
                canvas = new byte[w * h * 4];
                for (var i = 0; i < w * h; i++)
                {
                    canvas[i * 4] = color.B;
                    canvas[i * 4 + 1] = color.G;
                    canvas[i * 4 + 2] = color.R;
                    canvas[i * 4 + 3] = 255;
                }
            }

            if (fw != w || fh != h) continue;
            var ink = tile.Channel.InkColor;
            for (var i = 0; i < w * h; i++)
            {
                var b = film[i * 4];
                var g = film[i * 4 + 1];
                var r = film[i * 4 + 2];
                var luma = (0.114 * b + 0.587 * g + 0.299 * r) / 255.0;
                var cover = 1.0 - luma;
                if (cover <= 0.004) continue;
                canvas[i * 4] = (byte)(canvas[i * 4] * (1 - cover) + ink.B * cover);
                canvas[i * 4 + 1] = (byte)(canvas[i * 4 + 1] * (1 - cover) + ink.G * cover);
                canvas[i * 4 + 2] = (byte)(canvas[i * 4 + 2] * (1 - cover) + ink.R * cover);
            }
        }

        if (canvas is null) return null;
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, canvas, w * 4);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        var path = Path.Combine(Path.GetTempPath(), $"allam-proof-{DateTime.Now:HHmmss}.png");
        using var fs = File.Create(path);
        enc.Save(fs);
        return path;
    }

    // ---- قائمة الزرار اليمين على الكانفس: نفس إجراءات الفوتر بدون تنقّل ----
    [RelayCommand]
    private void ContextPrint()
    {
        if (Channels.Count == 0)
        {
            ShowToast("مفيش أفلام تتطبع — ولّد الأفلام الأول");
            return;
        }

        PrintFilms();
    }

    [RelayCommand]
    private void ClearFilms()
    {
        if (Channels.Count == 0) return;
        var answer = System.Windows.MessageBox.Show(
            $"مسح {Channels.Count} فيلم من الشريط؟ الأفلام على القرص مش بتتمسح — بس الشريط بيتمسح.",
            "تأكيد المسح", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No);
        if (answer != System.Windows.MessageBoxResult.Yes)
        {
            ShowToast("المسح اتلغى");
            return;
        }

        Channels.Clear();
        DetectedSwatches.Clear();
        SelectedTile = null;
        ProofImagePath = null;
        ShowProof = false;
        FilmError = "";
        FilmWarning = "";
        OnPropertyChanged(nameof(HasFilms));
        OnPropertyChanged(nameof(CanvasImagePath));
        OnPropertyChanged(nameof(CanvasImage));
        Status = "اتشالت الأفلام — التصميم لسه مفتوح";
        ShowToast("اتشالت الأفلام (Ctrl+Z مش بيرجّعها — ولّدها تاني)");
    }
}
