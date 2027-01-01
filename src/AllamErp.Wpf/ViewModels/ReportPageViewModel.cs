using System.Diagnostics;
using System.Windows;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// أساس شاشات التقارير: فترة من/إلى، تحميل، وتصدير موحد PDF أو Excel أو Word
/// بنفس هيدر الشركة وشعارها، مع تسجيل كل ملف في «أحدث التقارير».
/// </summary>
public abstract partial class ReportPageViewModel : ObservableObject
{
    private readonly ReportCatalogService? _catalog;
    private readonly SettingsService? _settings;

    [ObservableProperty] private DateTime? fromDate;
    [ObservableProperty] private DateTime? toDate;
    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>
    /// العلامة مابتظهرش قبل ١٨٠ مللي: التقرير اللي بيتحمّل في ٥٠ مللي كانه بيعمل وميض،
    /// والوميض أسوأ من إننا نسيب الشاشة زي ما هي. الشاشة البطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا. قابلة للتغيير عشان الاختبارات
    /// تبقى حتمية (صفر = فوري) من غير ما تعتمد على توقيت.
    /// </summary>
    public int VisualDelayMs { get; set; } = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            Services.LoadTrace.Begin(this);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
        Services.LoadTrace.End(this);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>
    /// التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث». الفشل مش «تحديث»:
    /// شاشة من غير بيانات لازم تفضل على الهيكل الرمادي، لأن ستارة «الأرقام دي من آخر تحديث»
    /// على شاشة فاضية كذب.
    /// </summary>
    protected void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;

    /// <summary>بند ١٨٥: «آخر تحديث ١٢:٣٠» — بيتغير مع كل تحميل ناجح.</summary>
    [ObservableProperty] private string lastUpdatedLabel = "لسه محصّلش";

    // بند ١٧٧: فلتر الفترة الموحد — النهارده / الأسبوع / الشهر / مخصص
    [ObservableProperty] private bool isTodayPreset;
    [ObservableProperty] private bool isWeekPreset;
    [ObservableProperty] private bool isMonthPreset = true;
    [ObservableProperty] private bool isCustomPreset;

    protected ReportPageViewModel()
    {
        var today = DateTime.Today;
        FromDate = new DateTime(today.Year, today.Month, 1);
        ToDate = today;
    }

    protected ReportPageViewModel(ReportCatalogService? catalog, SettingsService? settings) : this()
    {
        _catalog = catalog;
        _settings = settings;
    }

    /// <summary>مفتاح التقرير في الفهرس — بيتسجل بيه في سجل التشغيل.</summary>
    public abstract string ReportKey { get; }

    public abstract string ReportTitle { get; }

    /// <summary>بعض التقارير مش بتعتمد على فترة (زي المخزون الراكد) فبتخفي اختيار التاريخ.</summary>
    public virtual bool ShowPeriod => true;

    protected DateOnly From => DateOnly.FromDateTime(FromDate ?? DefaultFrom);

    protected DateOnly To => DateOnly.FromDateTime(ToDate ?? DateTime.Today);

    /// <summary>بداية الشهر الحالي — الافتراضي لما المستخدم يفضّي تاريخ البداية.</summary>
    private static DateTime DefaultFrom
    {
        get
        {
            var today = DateTime.Today;
            return new DateTime(today.Year, today.Month, 1);
        }
    }

    protected string PeriodLabel => $"{From:dd/MM/yyyy} — {To:dd/MM/yyyy}";

    public abstract Task LoadAsync();

    /// <summary>الأقسام اللي بتتصدّر — بتتبني من نفس الداتا المعروضة على الشاشة.</summary>
    protected abstract IReadOnlyList<ExportSection> BuildSections();

    protected virtual IReadOnlyList<string> BuildSummary() => Array.Empty<string>();

    public IReadOnlyList<ExportSection> ExportSections() => BuildSections();

    protected void SetStatus(string message)
    {
        StatusMessage = message;
        HasStatus = !string.IsNullOrWhiteSpace(message);
    }

    /// <summary>
    /// فترة مقلوبة (من بعد إلى): بنقلبها لوحدنا ونوري تنبيه صغير، والفترة الفاضية بترجع الشهر الحالي.
    /// المستخدم مش محتاج يفكر في التواريخ — قرار ٢٧ ديسمبر.
    /// </summary>
    private void NormalizePeriod()
    {
        if (!ShowPeriod) return;

        var range = ReportPeriod.Normalize(
            FromDate is null ? null : DateOnly.FromDateTime(FromDate.Value),
            ToDate is null ? null : DateOnly.FromDateTime(ToDate.Value),
            DateOnly.FromDateTime(DateTime.Today));

        if (range.WasEmpty || range.WasReversed)
        {
            FromDate = range.From.ToDateTime(TimeOnly.MinValue);
            ToDate = range.To.ToDateTime(TimeOnly.MinValue);
        }

        if (range.Notice is not null) SetStatus(range.Notice);
    }

    [RelayCommand]
    private Task RefreshAsync()
    {
        NormalizePeriod();

        // على بوابة الشاشة: التحديث اليدوي كان بينادي LoadAsync مباشرة، فلو فيه تحميل شغّال
        // (أول فتح/إعادة تحميل من الكاش) الاتنين بيقروا من نفس الـDbContext في نفس اللحظة.
        return ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    [RelayCommand]
    private Task ExportPdfAsync() => ExportAsync("pdf");

    [RelayCommand]
    private Task ExportExcelAsync() => ExportAsync("xlsx");

    [RelayCommand]
    private Task ExportWordAsync() => ExportAsync("docx");

    private async Task ExportAsync(string format)
    {
        try
        {
            NormalizePeriod();
            var sections = BuildSections();

            // سقف الطباعة: PDF لتقرير كبير بيتطبع ملخص، والمستخدم بيختار قبلها بنفسه.
            if (format == "pdf")
            {
                var choice = await PrintSizePrompt.AskAsync(ReportTitle, sections);
                if (choice == PrintSizeChoice.Cancel) return;
                if (choice == PrintSizeChoice.Excel)
                {
                    await ExportWithAsync("xlsx", sections);
                    return;
                }
            }

            await ExportWithAsync(format, sections);
        }
        catch (Exception ex)
        {
            SetStatus($"التصدير فشل: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
    }

    private async Task ExportWithAsync(string format, IReadOnlyList<ExportSection> sections)
    {
        var path = await ExportFileAsync(format, sections);
        if (path is null) return;
        SetStatus($"اتحفظ: {path}");
        Open(path);
    }

    /// <summary>بيطلع الملف بأي صيغة ويرجّع مساره — الطباعة والواتساب والتصدير كلهم بيمروا من هنا.</summary>
    private async Task<string?> ExportFileAsync(string format, IReadOnlyList<ExportSection>? built = null)
    {
        NormalizePeriod();

        var sections = built ?? BuildSections();
        if (sections.Count == 0)
        {
            SetStatus("مفيش بيانات تتصدّر في الفترة دي.");
            return null;
        }

        var header = await BuildHeaderAsync();
        var subtitle = $"{PeriodLabel} · طُبع {DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}";

        var path = format switch
        {
            "xlsx" => ReportExporter.Excel(ReportTitle, subtitle, sections, header),
            "docx" => ReportExporter.Word(ReportTitle, subtitle, sections, header),
            _ => ReportExporter.Pdf(ReportTitle, subtitle, sections, header)
        };

        if (_catalog is not null)
        {
            await _catalog.RecordRunAsync(ReportKey, ReportTitle, format, path, PeriodLabel, "manual");
        }

        return path;
    }

    /// <summary>بيتنده في آخر تحميل كل تقرير عشان يكتب «آخر تحديث».</summary>
    protected void MarkUpdated()
    {
        MarkLoaded();
        LastUpdatedLabel = $"آخر تحديث {DateTime.Now:HH:mm}";
    }

    /// <summary>بند ١٧٧: نفس فلتر الفترة في كل تقرير — النهارده، الأسبوع، الشهر، أو مخصص.</summary>
    [RelayCommand]
    private async Task SelectPeriodAsync(string? preset)
    {
        var today = DateTime.Today;
        switch (preset)
        {
            case "today":
                FromDate = today;
                ToDate = today;
                break;
            case "week":
                FromDate = today.AddDays(-6);
                ToDate = today;
                break;
            case "month":
                FromDate = new DateTime(today.Year, today.Month, 1);
                ToDate = today;
                break;
            default:
                IsTodayPreset = false;
                IsWeekPreset = false;
                IsMonthPreset = false;
                IsCustomPreset = true;
                return;
        }

        IsTodayPreset = preset == "today";
        IsWeekPreset = preset == "week";
        IsMonthPreset = preset == "month";
        IsCustomPreset = false;
        await ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    /// <summary>بند ١٧٨: طباعة التقرير — بيطلع PDF ويبعته للطابعة، ولو الطباعة المباشرة مش متاحة بيفتح الملف.</summary>
    [RelayCommand]
    private async Task PrintAsync()
    {
        try
        {
            NormalizePeriod();
            var sections = BuildSections();

            // قبل الطباعة: لو التقرير أكبر من سقف الطباعة، المستخدم بيختار ملخص ولا Excel.
            var choice = await PrintSizePrompt.AskAsync(ReportTitle, sections);
            if (choice == PrintSizeChoice.Cancel) return;
            if (choice == PrintSizeChoice.Excel)
            {
                await ExportWithAsync("xlsx", sections);
                return;
            }

            var path = await ExportFileAsync("pdf", sections);
            if (path is null) return;

            try
            {
                Process.Start(new ProcessStartInfo(path) { Verb = "print", UseShellExecute = true });
                SetStatus($"اتبعت للطابعة: {path}");
            }
            catch
            {
                Open(path);
                SetStatus($"الطباعة المباشرة مش متاحة على الجهاز — الملف اتفتح للطباعة: {path}");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"الطباعة فشلت: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
    }

    /// <summary>
    /// بند ١٧٨: إرسال التقرير على واتساب — بيطلع PDF، بينسخ مساره، وبيفتح واتساب برسالة الملخص.
    /// واتساب مش بيقبل مرفق من لينك، فالملف بيتبعت من المسار المنسوخ.
    /// </summary>
    [RelayCommand]
    private async Task WhatsAppAsync()
    {
        try
        {
            var path = await ExportFileAsync("pdf");
            if (path is null) return;

            var summary = BuildSummary();
            var lines = new List<string> { $"تقرير {ReportTitle}", $"الفترة {PeriodLabel}" };
            lines.AddRange(summary);
            lines.Add($"الملف: {System.IO.Path.GetFileName(path)}");

            try
            {
                Clipboard.SetText(path);
            }
            catch
            {
                // الحافظة ممكن تكون مشغولة — المسار مكتوب في شريط الحالة برضه
            }

            var text = Uri.EscapeDataString(string.Join("\n", lines));
            Process.Start(new ProcessStartInfo($"https://wa.me/?text={text}") { UseShellExecute = true });
            SetStatus($"الملف اتحفظ في {path} — مساره اتنسخ، ابعته كملف من واتساب.");
        }
        catch (Exception ex)
        {
            SetStatus($"إرسال واتساب فشل: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
    }

    protected async Task<ExportHeader> BuildHeaderAsync()
    {
        var name = "علام تكستايل";
        var address = "بلبيس - الشرقية";
        string? tax = null;
        string? phone = null;

        if (_settings is not null)
        {
            var storedName = await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyName);
            var storedAddress = await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyAddress);
            tax = await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyTaxNo);
            phone = await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyPhone);
            if (!string.IsNullOrWhiteSpace(storedName)) name = storedName!;
            if (!string.IsNullOrWhiteSpace(storedAddress)) address = storedAddress!;
        }

        return new ExportHeader(name, address, tax, phone, LogoFile());
    }

    /// <summary>شعار الشركة لو المستخدم حاطّه في مجلد البرنامج — ولو مفيش، بيتطبع بدله علامة الاسم.</summary>
    private static string? LogoFile()
    {
        try
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var candidate in new[] { "logo.png", "logo.jpg" })
            {
                var path = System.IO.Path.Combine(root, "AllamERP", candidate);
                if (System.IO.File.Exists(path)) return path;
            }
        }
        catch
        {
            // the header falls back to the drawn mark
        }

        return null;
    }

    protected static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // the file is saved either way and the path is shown on the screen
        }
    }
}
