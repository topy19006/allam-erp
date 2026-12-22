using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed class SilkQualityRowItem
{
    public SilkQualityRowItem(SilkQualityRow row)
    {
        DateLabel = row.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        IssueType = row.IssueType;
        QtyLabel = row.Qty.ToString(CultureInfo.InvariantCulture);
        ReprintLabel = row.ReprintQty.ToString(CultureInfo.InvariantCulture);
        CostLabel = row.Cost.ToString("N2", CultureInfo.InvariantCulture);
        ReprintCostLabel = row.ReprintCost.ToString("N2", CultureInfo.InvariantCulture);
        Reason = row.Reason ?? "—";
        Action = row.Action ?? "—";
    }

    public string DateLabel { get; }
    public string IssueType { get; }
    public string QtyLabel { get; }
    public string ReprintLabel { get; }
    public string CostLabel { get; }
    public string ReprintCostLabel { get; }
    public string Reason { get; }
    public string Action { get; }
}

public sealed class SilkQualityStatItem
{
    public SilkQualityStatItem(SilkQualityTypeStat stat)
    {
        IssueType = stat.IssueType;
        TimesLabel = stat.Times.ToString(CultureInfo.InvariantCulture);
        QtyLabel = stat.Qty.ToString(CultureInfo.InvariantCulture);
        ReprintLabel = stat.ReprintQty.ToString(CultureInfo.InvariantCulture);
        CostLabel = stat.Cost.ToString("N2", CultureInfo.InvariantCulture);
    }

    public string IssueType { get; }
    public string TimesLabel { get; }
    public string QtyLabel { get; }
    public string ReprintLabel { get; }
    public string CostLabel { get; }
}

/// <summary>
/// مشاكل الجودة وإعادة الطباعة: نوع المشكلة والكمية وتكلفة الهالك وتكلفة إعادة الطباعة،
/// وتقرير بأكتر مشكلة بتتكرر في الفترة.
/// </summary>
public sealed partial class SilkQualityViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;
    private readonly IAppDbContext _db;

    [ObservableProperty] private SilkPickOption? selectedJob;
    [ObservableProperty] private string issueType = "تسريب";
    [ObservableProperty] private string quantity = "0";
    [ObservableProperty] private string reprintQty = "0";
    [ObservableProperty] private string cost = "0";
    [ObservableProperty] private string reprintCost = "0";
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string action = string.Empty;
    [ObservableProperty] private string date = string.Empty;
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";

    public SilkQualityViewModel(SilkScreenService silk, IAppDbContext db)
    {
        _silk = silk;
        _db = db;
        var today = DateOnly.FromDateTime(DateTime.Today);
        Date = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        FromDate = today.AddDays(-30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ToDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SilkPickOption> Jobs { get; } = new();
    public ObservableCollection<string> IssueTypes { get; } = new()
    {
        "تسريب", "عدم ثبات", "مقاس غلط", "لون مختلف", "تلوث", "نقص تغطية"
    };
    public ObservableCollection<SilkQualityRowItem> Rows { get; } = new();
    public ObservableCollection<SilkQualityStatItem> Stats { get; } = new();

    public async Task LoadAsync()
    {
        Jobs.Clear();
        foreach (var job in await _db.PrintingJobs.AsNoTracking().Where(j => !j.IsDeleted)
                     .OrderByDescending(j => j.Id).Take(200)
                     .Select(j => new { j.Id, j.JobNumber, j.DesignName }).ToListAsync())
            Jobs.Add(new SilkPickOption(job.Id, $"{job.JobNumber} — {job.DesignName}"));

        SelectedJob ??= Jobs.FirstOrDefault();
        await RefreshAsync();
    }

    private static int ParseInt(string value) => int.TryParse(value, out var parsed) ? parsed : 0;

    private static decimal ParseMoney(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    [RelayCommand]
    private async Task RecordAsync()
    {
        if (SelectedJob is null)
        {
            Message = "اختار أمر الطباعة";
            MessageTone = "#A84A32";
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var result = await _silk.RecordQualityIssueAsync(SelectedJob.Id, ParseDate(Date, today), IssueType,
            ParseInt(Quantity), ParseInt(ReprintQty), ParseMoney(Cost), ParseMoney(ReprintCost), Reason, Action);

        Message = result.IsSuccess ? "المشكلة اتسجلت" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshListAsync() => await RefreshAsync();

    private async Task RefreshAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = ParseDate(FromDate, today.AddDays(-30));
        var to = ParseDate(ToDate, today);

        Rows.Clear();
        foreach (var row in await _silk.ListQualityIssuesAsync(SelectedJob?.Id, from, to))
            Rows.Add(new SilkQualityRowItem(row));

        Stats.Clear();
        foreach (var stat in await _silk.QualityReportAsync(from, to))
            Stats.Add(new SilkQualityStatItem(stat));
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
