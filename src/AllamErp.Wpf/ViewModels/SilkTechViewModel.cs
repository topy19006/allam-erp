using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class SilkJobOptionItem
{
    public SilkJobOptionItem(int id, string label)
    {
        Id = id;
        Label = label;
    }

    public int Id { get; }
    public string Label { get; }
}

public sealed partial class SilkMixRowItem : ObservableObject
{
    [ObservableProperty] private string colorName = string.Empty;
    [ObservableProperty] private string inkType = "بلاستيزول";
    [ObservableProperty] private string screenNo = string.Empty;
    [ObservableProperty] private string printOrder = "1";
    [ObservableProperty] private string colorNo = "1";

    public int ColorNoValue => int.TryParse(ColorNo, out var value) ? value : 1;
    public int PrintOrderValue => int.TryParse(PrintOrder, out var value) ? value : 1;
}

public sealed partial class SilkSizeRowItem : ObservableObject
{
    [ObservableProperty] private string sizeName = string.Empty;
    [ObservableProperty] private string qty = "0";
    [ObservableProperty] private string dropNeck = "0";
    [ObservableProperty] private string dropSleeve = "0";
    [ObservableProperty] private string dropWidth = "0";

    public int QtyValue => int.TryParse(Qty, out var value) ? value : 0;
    public decimal NeckValue => decimal.TryParse(DropNeck, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;
    public decimal SleeveValue => decimal.TryParse(DropSleeve, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;
    public decimal WidthValue => decimal.TryParse(DropWidth, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;
}

public sealed partial class SilkFabricRowItem : ObservableObject
{
    [ObservableProperty] private string fabricColorName = string.Empty;
    [ObservableProperty] private string printOrder = "1";
    [ObservableProperty] private string colorsPrinted = string.Empty;
    [ObservableProperty] private string notes = string.Empty;

    public int PrintOrderValue => int.TryParse(PrintOrder, out var value) ? value : 1;
}

/// <summary>
/// المواصفات الفنية لأمر الطباعة: جدول الخلطة (اللون والشبلونة ونوع الحبر وترتيب الطباعة)،
/// جدول السقوط لكل مقاس، ومصفوفة ألوان القماش — وكلها بتتطبع مع كارت التشغيل.
/// </summary>
public sealed partial class SilkTechViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;
    private readonly AllamErp.Application.Abstractions.IAppDbContext _db;

    [ObservableProperty] private SilkJobOptionItem? selectedJob;
    [ObservableProperty] private string jobInfo = "اختار أمر طباعة الأول";
    [ObservableProperty] private bool hasJob;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string editQty = string.Empty;
    [ObservableProperty] private string editPrice = string.Empty;
    [ObservableProperty] private string editNotes = string.Empty;
    [ObservableProperty] private string editReason = string.Empty;
    [ObservableProperty] private string editApprover = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";

    public SilkTechViewModel(SilkScreenService silk, AllamErp.Application.Abstractions.IAppDbContext db)
    {
        _silk = silk;
        _db = db;
    }

    public ObservableCollection<SilkJobOptionItem> Jobs { get; } = new();
    public ObservableCollection<SilkMixRowItem> Mix { get; } = new();
    public ObservableCollection<SilkSizeRowItem> Sizes { get; } = new();
    public ObservableCollection<SilkFabricRowItem> Fabrics { get; } = new();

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
        var filter = new SilkFilter(null, null, null, null, "all", 1, 200);
        var list = await _silk.ListAsync(filter);
        Jobs.Clear();
        foreach (var row in list.Rows) Jobs.Add(new SilkJobOptionItem(row.Id, $"{row.JobNumber} — {row.JobTitle}"));
        SelectedJob ??= Jobs.FirstOrDefault();
        await LoadSheetAsync();
    }

    partial void OnSelectedJobChanged(SilkJobOptionItem? value)
    {
        if (!_loading) _ = LoadSheetAsync();
    }

    private async Task LoadSheetAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await LoadSheetAsyncCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task LoadSheetAsyncCoreAsync()
    {
        Mix.Clear();
        Sizes.Clear();
        Fabrics.Clear();
        HasJob = SelectedJob is not null;
        if (SelectedJob is null)
        {
            JobInfo = "اختار أمر طباعة الأول";
            return;
        }

        var sheet = await _silk.GetTechSheetAsync(SelectedJob.Id);
        if (sheet is null)
        {
            JobInfo = "الأمر غير موجود";
            return;
        }

        JobInfo = $"{sheet.JobNumber} · {sheet.JobTitle} · {sheet.CustomerName}";

        var job = await _silk.GetTicketAsync(SelectedJob.Id);
        if (job is not null)
        {
            EditQty = job.QtyRequired.ToString(CultureInfo.InvariantCulture);
            EditPrice = job.SalePricePerPiece.ToString(CultureInfo.InvariantCulture);
            EditNotes = job.Notes ?? string.Empty;
        }
        foreach (var line in sheet.Mix)
            Mix.Add(new SilkMixRowItem
            {
                ColorNo = line.ColorNo.ToString(CultureInfo.InvariantCulture),
                ColorName = line.ColorName,
                InkType = line.InkType ?? string.Empty,
                ScreenNo = line.ScreenNo ?? string.Empty,
                PrintOrder = line.PrintOrder.ToString(CultureInfo.InvariantCulture)
            });
        foreach (var size in sheet.Sizes)
            Sizes.Add(new SilkSizeRowItem
            {
                SizeName = size.SizeName,
                Qty = size.QtyRequired.ToString(CultureInfo.InvariantCulture),
                DropNeck = size.DropNeckCm.ToString(CultureInfo.InvariantCulture),
                DropSleeve = size.DropSleeveCm.ToString(CultureInfo.InvariantCulture),
                DropWidth = size.DropWidthCm.ToString(CultureInfo.InvariantCulture)
            });
        foreach (var fabric in sheet.FabricColors)
            Fabrics.Add(new SilkFabricRowItem
            {
                FabricColorName = fabric.FabricColorName,
                PrintOrder = fabric.PrintOrder.ToString(CultureInfo.InvariantCulture),
                ColorsPrinted = string.Join("، ", fabric.ColorsPrinted),
                Notes = fabric.Notes ?? string.Empty
            });
    }

    [RelayCommand]
    private void AddMix() => Mix.Add(new SilkMixRowItem
    {
        ColorNo = (Mix.Count + 1).ToString(CultureInfo.InvariantCulture),
        PrintOrder = (Mix.Count + 1).ToString(CultureInfo.InvariantCulture)
    });

    [RelayCommand]
    private void RemoveMix(SilkMixRowItem? row)
    {
        if (row is not null) Mix.Remove(row);
    }

    [RelayCommand]
    private void AddSize() => Sizes.Add(new SilkSizeRowItem { SizeName = "L" });

    [RelayCommand]
    private void RemoveSize(SilkSizeRowItem? row)
    {
        if (row is not null) Sizes.Remove(row);
    }

    [RelayCommand]
    private void AddFabric() => Fabrics.Add(new SilkFabricRowItem
    {
        PrintOrder = (Fabrics.Count + 1).ToString(CultureInfo.InvariantCulture)
    });

    [RelayCommand]
    private void RemoveFabric(SilkFabricRowItem? row)
    {
        if (row is not null) Fabrics.Remove(row);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedJob is null) return;

        var mix = Mix.Where(m => !string.IsNullOrWhiteSpace(m.ColorName))
            .Select(m => new SilkMixLine(m.ColorNoValue, m.ColorName.Trim(),
                string.IsNullOrWhiteSpace(m.InkType) ? null : m.InkType,
                string.IsNullOrWhiteSpace(m.ScreenNo) ? null : m.ScreenNo, m.PrintOrderValue))
            .ToList();

        var sizes = Sizes.Where(s => !string.IsNullOrWhiteSpace(s.SizeName))
            .Select(s => new SilkSizeDrop(s.SizeName.Trim(), s.QtyValue, s.NeckValue, s.SleeveValue, s.WidthValue))
            .ToList();

        var fabrics = Fabrics.Where(f => !string.IsNullOrWhiteSpace(f.FabricColorName))
            .Select(f => new SilkFabricRow(f.FabricColorName.Trim(), f.PrintOrderValue,
                string.IsNullOrWhiteSpace(f.Notes) ? null : f.Notes,
                f.ColorsPrinted.Split(new[] { '،', ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(c => c.Trim()).Where(c => c.Length > 0).ToList()))
            .ToList();

        var result = await _silk.SaveTechSheetAsync(SelectedJob.Id, mix, sizes, fabrics);
        Message = result.IsSuccess ? "المواصفات اتحفظت وبتظهر في كارت التشغيل" : result.Error?.Message ?? "حصل خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
    }

    /// <summary>تعديل الأمر بعد الحفظ: سبب وموافقة مسجّلة، وكل حقل بيتغير بيتكتب في سجل التغييرات.</summary>
    [RelayCommand]
    private async Task SaveEditAsync()
    {
        if (SelectedJob is null) return;

        var job = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(_db.PrintingJobs),
            j => j.Id == SelectedJob.Id);
        if (job is null) return;

        var qty = int.TryParse(EditQty, out var parsedQty) ? parsedQty : job.QtyRequired;
        var price = decimal.TryParse(EditPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedPrice)
            ? parsedPrice
            : job.SalePricePerPiece;

        var request = new SilkJobRequest(job.ProductionOrderId, job.CustomerId, job.DesignName ?? string.Empty,
            qty, job.ColorsCount, job.ScreensCount, job.InkType ?? string.Empty, job.PrintLocation ?? string.Empty,
            job.MeshCount?.ToString(CultureInfo.InvariantCulture), job.DryerTemp?.ToString(CultureInfo.InvariantCulture),
            job.DesignImage, job.FilmReady, job.ScreensReady, EditNotes, price,
            new AllamErp.Domain.Calculators.SilkScreenCostingParams
            {
                Quantity = qty,
                ColorsCount = job.ColorsCount,
                ScreensCount = job.ScreensCount,
                SellingPricePerPiece = price
            });

        var result = await _silk.UpdateWithApprovalAsync(SelectedJob.Id, request, EditReason, EditApprover);
        Message = result.IsSuccess ? "التعديل اتحفظ في سجل التغييرات" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await LoadSheetAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
