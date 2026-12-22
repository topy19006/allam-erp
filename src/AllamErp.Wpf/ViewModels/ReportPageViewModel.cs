using System.Diagnostics;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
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
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;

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

    protected DateOnly From => DateOnly.FromDateTime(FromDate ?? DateTime.Today);

    protected DateOnly To => DateOnly.FromDateTime(ToDate ?? DateTime.Today);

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

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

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
            var sections = BuildSections();
            if (sections.Count == 0)
            {
                SetStatus("مفيش بيانات تتصدّر في الفترة دي.");
                return;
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

            SetStatus($"اتحفظ: {path}");
            Open(path);
        }
        catch (Exception ex)
        {
            SetStatus($"التصدير فشل: {ex.Message}");
        }
    }

    protected async Task<ExportHeader> BuildHeaderAsync()
    {
        var name = "مطبعة علام";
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
