using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record SilkPickOption(int Id, string Label);

public sealed class SilkMaterialRowItem
{
    public SilkMaterialRowItem(SilkMaterialRow row)
    {
        Id = row.Id;
        IssueNumber = row.IssueNumber;
        KindLabel = row.KindLabel;
        DateLabel = row.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        LinesLabel = row.LinesCount.ToString(CultureInfo.InvariantCulture);
        TotalLabel = row.TotalCost.ToString("N2", CultureInfo.InvariantCulture);
        Notes = row.Notes ?? "—";
        WarehouseName = row.WarehouseName;
        JournalNumber = row.JournalNumber ?? "—";
        Tone = row.Kind == "return" ? "#F7EDD6" : "#EAF2ED";
        Ink = row.Kind == "return" ? "#8C6420" : "#0B4A38";
    }

    public int Id { get; }
    public string IssueNumber { get; }
    public string KindLabel { get; }
    public string DateLabel { get; }
    public string LinesLabel { get; }
    public string TotalLabel { get; }
    public string Notes { get; }
    public string WarehouseName { get; }
    public string JournalNumber { get; }
    public string Tone { get; }
    public string Ink { get; }
}

/// <summary>
/// صرف وإرجاع خامات الطباعة: كل سند مربوط بأمر طباعة، بيخرج من المخزن بالتكلفة المتوسطة
/// ويعمل قيد، والتكلفة الفعلية للأمر بتتحدث لوحدها.
/// </summary>
public sealed partial class SilkMaterialsViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;
    private readonly IAppDbContext _db;

    [ObservableProperty] private SilkPickOption? selectedJob;
    [ObservableProperty] private SilkPickOption? selectedWarehouse;
    [ObservableProperty] private SilkPickOption? selectedItem;
    [ObservableProperty] private string quantity = "1";
    [ObservableProperty] private string date = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";
    [ObservableProperty] private string jobCostLabel = "0.00";

    public SilkMaterialsViewModel(SilkScreenService silk, IAppDbContext db)
    {
        _silk = silk;
        _db = db;
        Date = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SilkPickOption> Jobs { get; } = new();
    public ObservableCollection<SilkPickOption> Warehouses { get; } = new();
    public ObservableCollection<SilkPickOption> Items { get; } = new();
    public ObservableCollection<SilkMaterialRowItem> Rows { get; } = new();

    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);
    private bool _loading;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            await LoadCoreAsync();
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task LoadCoreAsync()
    {
        Jobs.Clear();
        foreach (var job in await _db.PrintingJobs.AsNoTracking().Where(j => !j.IsDeleted)
                     .OrderByDescending(j => j.Id).Take(200)
                     .Select(j => new { j.Id, j.JobNumber, j.DesignName }).ToListAsync())
            Jobs.Add(new SilkPickOption(job.Id, $"{job.JobNumber} — {job.DesignName}"));

        Warehouses.Clear();
        foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted).OrderBy(w => w.Id)
                     .Select(w => new { w.Id, w.NameAr }).ToListAsync())
            Warehouses.Add(new SilkPickOption(warehouse.Id, warehouse.NameAr));

        Items.Clear();
        foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Name).Take(400)
                     .Select(i => new { i.Id, i.Name, i.Sku }).ToListAsync())
            Items.Add(new SilkPickOption(item.Id, $"{item.Sku} — {item.Name}"));

        SelectedJob ??= Jobs.FirstOrDefault();
        SelectedWarehouse ??= Warehouses.FirstOrDefault();
        SelectedItem ??= Items.FirstOrDefault();
        await RefreshAsync();
    }

    partial void OnSelectedJobChanged(SilkPickOption? value)
    {
        if (!_loading) _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await RefreshAsyncCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RefreshAsyncCoreAsync()
    {
        Rows.Clear();
        if (SelectedJob is null) return;

        foreach (var row in await _silk.ListMaterialIssuesAsync(SelectedJob.Id))
            Rows.Add(new SilkMaterialRowItem(row));

        var job = await _db.PrintingJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == SelectedJob.Id);
        JobCostLabel = (job?.MaterialActualCost ?? 0m).ToString("N2", CultureInfo.InvariantCulture);
    }

    private decimal ParseQty() =>
        decimal.TryParse(Quantity, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0m;

    private DateOnly ParseDate() =>
        DateOnly.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : DateOnly.FromDateTime(DateTime.Today);

    [RelayCommand]
    private async Task IssueAsync()
    {
        if (SelectedJob is null || SelectedWarehouse is null || SelectedItem is null)
        {
            Message = "اختار الأمر والمخزن والصنف";
            MessageTone = "#A84A32";
            return;
        }

        var result = await _silk.IssueMaterialsAsync(SelectedJob.Id, SelectedWarehouse.Id, ParseDate(),
            new[] { (SelectedItem.Id, ParseQty()) }, Notes);
        Message = result.IsSuccess ? $"اتصرف — إجمالي {result.Value.TotalCost:N2}" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ReturnAsync()
    {
        if (SelectedJob is null || SelectedWarehouse is null || SelectedItem is null)
        {
            Message = "اختار الأمر والمخزن والصنف";
            MessageTone = "#A84A32";
            return;
        }

        var result = await _silk.ReturnMaterialsAsync(SelectedJob.Id, SelectedWarehouse.Id, ParseDate(),
            new[] { (SelectedItem.Id, ParseQty()) }, Notes);
        Message = result.IsSuccess ? $"اترجّع — إجمالي {result.Value.TotalCost:N2}" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshListAsync() => await RefreshAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
