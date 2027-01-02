using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Services;
using AllamErp.Wpf.Formatting;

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

    public override string ToString() => Label;
}

public sealed partial class SilkMixRowItem : ObservableObject
{
    [ObservableProperty] private string colorName = string.Empty;
    [ObservableProperty] private string inkType = "بلاستيزول";
    [ObservableProperty] private string screenNo = string.Empty;
    [ObservableProperty] private string printOrder = "1";
    [ObservableProperty] private string colorNo = "1";

    public int ColorNoValue => AllamErp.Shared.ArabicInput.TryInt(ColorNo, out var value) ? value : 1;
    public int PrintOrderValue => AllamErp.Shared.ArabicInput.TryInt(PrintOrder, out var value) ? value : 1;
}

public sealed partial class SilkSizeRowItem : ObservableObject
{
    [ObservableProperty] private string sizeName = string.Empty;
    [ObservableProperty] private string qty = "0";
    [ObservableProperty] private string dropNeck = "0";
    [ObservableProperty] private string dropSleeve = "0";
    [ObservableProperty] private string dropWidth = "0";

    public int QtyValue => AllamErp.Shared.ArabicInput.TryInt(Qty, out var value) ? value : 0;
    public decimal NeckValue => AllamErp.Shared.ArabicInput.TryNumber(DropNeck, out var v) ? v : 0m;
    public decimal SleeveValue => AllamErp.Shared.ArabicInput.TryNumber(DropSleeve, out var v) ? v : 0m;
    public decimal WidthValue => AllamErp.Shared.ArabicInput.TryNumber(DropWidth, out var v) ? v : 0m;
}

public sealed partial class SilkFabricRowItem : ObservableObject
{
    [ObservableProperty] private string fabricColorName = string.Empty;
    [ObservableProperty] private string printOrder = "1";
    [ObservableProperty] private string colorsPrinted = string.Empty;
    [ObservableProperty] private string notes = string.Empty;

    public int PrintOrderValue => AllamErp.Shared.ArabicInput.TryInt(PrintOrder, out var value) ? value : 1;
}

/// <summary>
/// المواصفات الفنية لأمر الطباعة: جدول الخلطة (اللون والشبلونة ونوع الحبر وترتيب الطباعة)،
/// جدول السقوط لكل مقاس، ومصفوفة ألوان القماش — وكلها بتتطبع مع كارت التشغيل.
/// </summary>
public sealed partial class SilkTechViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SilkScreenService _silk;
    private readonly AllamErp.Wpf.Services.DocumentShareService _share;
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
    [ObservableProperty] private string messageTone = "neutral";

    // معاينة الورقة الفنية قبل الطباعة (A4) ومعاينة مصفوفة الألوان (A4 عرضي) بتكبير
    [ObservableProperty] private bool showPreview;
    [ObservableProperty] private bool showMatrixPreview;
    [ObservableProperty] private string previewMessage = string.Empty;

    public SilkTechViewModel(SilkScreenService silk, AllamErp.Application.Abstractions.IAppDbContext db,
        AllamErp.Application.Services.SettingsService settings)
    {
        _silk = silk;
        _share = new AllamErp.Wpf.Services.DocumentShareService(settings);
        _db = db;
    }

    public ObservableCollection<SilkJobOptionItem> Jobs { get; } = new();
    public ObservableCollection<SilkMixRowItem> Mix { get; } = new();
    public ObservableCollection<SilkSizeRowItem> Sizes { get; } = new();
    public ObservableCollection<SilkFabricRowItem> Fabrics { get; } = new();

    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);
    private bool _loading;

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

    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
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

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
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
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadSheetAsync);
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
                ScreenNo = ArFormat.Isolate(line.ScreenNo ?? string.Empty),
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
    private void AddMix()
    {
        Mix.Add(new SilkMixRowItem
        {
            ColorNo = (Mix.Count + 1).ToString(CultureInfo.InvariantCulture),
            PrintOrder = (Mix.Count + 1).ToString(CultureInfo.InvariantCulture)
        });
        RenumberMix();
    }

    /// <summary>
    /// قاعدة المصنع: الأسود آخر لون. بعد أي إضافة بنعيد ترقيم البرس، والأسود بيتأخر لآخر خطوة
    /// حتى لو اتضاف بعده ألوان — والمستخدم يقدر يعدّل الترتيب بإيده بعد كده عادي.
    /// </summary>
    private void RenumberMix()
    {
        var orders = AllamErp.Domain.Common.SilkPressOrder.Renumber(Mix.Select(row => (string?)row.ColorName));
        for (var index = 0; index < Mix.Count; index++)
            Mix[index].PrintOrder = orders[index].ToString(CultureInfo.InvariantCulture);
    }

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
        if (SelectedJob is null)
        {
            Message = "اختار أمر الطباعة الأول.";
            MessageTone = "danger";
            return;
        }

        // مقاسات فيها نص مش رقم كانت بتتحفظ بصفر من غير ما حد ياخد باله.
        foreach (var size in Sizes.Where(x => !string.IsNullOrWhiteSpace(x.SizeName)))
        {
            if (!AllamErp.Shared.ArabicInput.TryInt(size.Qty, out var sizeQty) || sizeQty < 0)
            {
                Message = $"مقاس «{size.SizeName}»: الكمية لازم تكون رقم صفر أو أكتر.";
                MessageTone = "danger";
                return;
            }

            if (!AllamErp.Shared.ArabicInput.TryNumber(size.DropNeck, out var neck) || neck < 0m ||
                !AllamErp.Shared.ArabicInput.TryNumber(size.DropSleeve, out var sleeve) || sleeve < 0m ||
                !AllamErp.Shared.ArabicInput.TryNumber(size.DropWidth, out var width) || width < 0m)
            {
                Message = $"مقاس «{size.SizeName}»: أطوال الرقبة/الكم/العرض لازم تكون أرقام.";
                MessageTone = "danger";
                return;
            }
        }

        // ترتيب الطباعة ورقم اللون في الخلطة نفس القاعدة.
        foreach (var ink in Mix.Where(m => !string.IsNullOrWhiteSpace(m.ColorName)))
        {
            if (!AllamErp.Shared.ArabicInput.TryInt(ink.PrintOrder, out var order) || order < 1 ||
                !AllamErp.Shared.ArabicInput.TryInt(ink.ColorNo, out var colorNo) || colorNo < 1)
            {
                Message = $"خلطة «{ink.ColorName}»: رقم اللون وترتيب الطباعة لازم يكونوا أرقام من 1 وأكثر.";
                MessageTone = "danger";
                return;
            }
        }

        var mix = Mix.Where(m => !string.IsNullOrWhiteSpace(m.ColorName))
            .Select(m => new SilkMixLine(m.ColorNoValue, m.ColorName.Trim(),
                string.IsNullOrWhiteSpace(m.InkType) ? null : m.InkType,
                string.IsNullOrWhiteSpace(m.ScreenNo) ? null : m.ScreenNo, m.PrintOrderValue))
            .ToList();

        // السقوط بيتطبع على كارت التشغيل. النص اللي مش رقم كان بيتحوّل صفر وبيتطبع
        // «0» جنب المقاس — الصفر رقم حقيقي، فالمستخدم مش هيعرف إن اللي كتبه ضاع.
        foreach (var row in Sizes.Where(s => !string.IsNullOrWhiteSpace(s.SizeName)))
        {
            foreach (var (label, text) in new[] { ("الرقبة", row.DropNeck), ("الكم", row.DropSleeve), ("العرض", row.DropWidth) })
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                if (!AllamErp.Shared.ArabicInput.TryNumber(text, out _))
                {
                    Message = $"مقاس «{row.SizeName.Trim()}»: سقوط {label} «{text}» مش رقم — صحّحه قبل الحفظ.";
                    MessageTone = "danger";
                    return;
                }
            }
        }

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
        MessageTone = result.IsSuccess ? "success" : "danger";
    }

    /// <summary>تعديل الأمر بعد الحفظ: سبب وموافقة مسجّلة، وكل حقل بيتغير بيتكتب في سجل التغييرات.</summary>
    [RelayCommand]
    private async Task SaveEditAsync()
    {
        if (SelectedJob is null)
        {
            Message = "اختار أمر الطباعة الأول.";
            MessageTone = "danger";
            return;
        }

        var job = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(_db.PrintingJobs),
            j => j.Id == SelectedJob.Id);
        if (job is null) return;

        // نص غلط في الكمية أو السعر كان بيرجع للقيمة القديمة بصمت، والمستخدم فاكر إنه عدّل.
        var qty = job.QtyRequired;
        if (!string.IsNullOrWhiteSpace(EditQty) &&
            (!AllamErp.Shared.ArabicInput.TryInt(EditQty, out qty) || qty <= 0))
        {
            Message = "الكمية لازم تكون رقم أكبر من صفر — أو سيبها فاضية تفضل زي ما هي.";
            MessageTone = "danger";
            return;
        }

        var price = job.SalePricePerPiece;
        if (!string.IsNullOrWhiteSpace(EditPrice) &&
            (!AllamErp.Shared.ArabicInput.TryNumber(EditPrice, out price) || price < 0m))
        {
            Message = "سعر القطعة لازم يكون رقم صفر أو أكتر — أو سيبه فاضي يفضل زي ما هو.";
            MessageTone = "danger";
            return;
        }

        var request = new SilkJobRequest(job.ProductionOrderId, job.CustomerId, job.DesignName ?? string.Empty,
            qty, job.ColorsCount, job.ScreensCount, job.InkType ?? string.Empty, job.PrintLocation ?? string.Empty,
            job.MeshCount?.ToString(CultureInfo.InvariantCulture), job.DryerTemp?.ToString(CultureInfo.InvariantCulture),
            job.DesignImage, job.FilmReady, job.ScreensReady, EditNotes, price,
            // تعديل المواصفات مش مكان إعادة حساب التكلفة: بنعيد إنتاج تكلفة القطعة المحفوظة زي ما هي
            // عشان ما نخترعش أرقام وما نمسحش تكلفة اتحسبت في شاشة القسم.
            new AllamErp.Domain.Calculators.SilkScreenCostingParams(
                Quantity: qty,
                ColorsCount: Math.Max(1, job.ColorsCount),
                ScreensCount: Math.Max(1, job.ScreensCount),
                InkCostPerKg: job.CostPerPiece,
                InkGramsPerPrint: 1000m,
                FilmCostPerColor: 0m,
                EmulsionCostPerScreen: 0m,
                LaborCostPerPiece: 0m,
                ElectricityCostPerPiece: 0m,
                CleaningSolventsCostTotal: 0m,
                SellingPricePerPiece: price));

        var result = await _silk.UpdateWithApprovalAsync(SelectedJob.Id, request, EditReason, EditApprover);
        Message = result.IsSuccess ? "التعديل اتحفظ في سجل التغييرات" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "success" : "danger";
        await LoadSheetAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");

    /// <summary>معاينة الورقة الفنية كاملة قبل الطباعة (بند ٨٥).</summary>
    [RelayCommand]
    private void ShowTechPreview()
    {
        ShowPreview = true;
        ShowMatrixPreview = false;
    }

    /// <summary>معاينة مصفوفة ألوان القماش على ورقة عرضية بتكبير ٥٠-٢٠٠٪ (بند ٨٦).</summary>
    [RelayCommand]
    private void ShowMatrix()
    {
        ShowPreview = true;
        ShowMatrixPreview = true;
    }

    /// <summary>رجوع لشاشة التحرير.</summary>
    [RelayCommand]
    private void ShowEditor()
    {
        ShowPreview = false;
        ShowMatrixPreview = false;
    }

    /// <summary>طباعة المصفوفة لوحدها على ورقة أفقية (بند ٨٦).</summary>
    [RelayCommand]
    private async Task PrintMatrixAsync()
    {
        var rows = Fabrics.Select(f => new[]
        {
            f.PrintOrder,
            f.FabricColorName,
            string.IsNullOrWhiteSpace(f.ColorsPrinted) ? "—" : f.ColorsPrinted,
            string.IsNullOrWhiteSpace(f.Notes) ? "—" : f.Notes
        }).ToList();

        var section = new AllamErp.Infrastructure.Reporting.ExportSection("مصفوفة ألوان القماش", new[]
        {
            new AllamErp.Infrastructure.Reporting.ExportColumn("ترتيب", 0.6f, true),
            new AllamErp.Infrastructure.Reporting.ExportColumn("لون القماش", 1.6f),
            new AllamErp.Infrastructure.Reporting.ExportColumn("الألوان المطبوعة عليه", 3f),
            new AllamErp.Infrastructure.Reporting.ExportColumn("ملاحظات", 2f)
        }, rows, Array.Empty<string>());

        var path = AllamErp.Wpf.Services.DocumentShareService.PrintPathFor("مصفوفة-ألوان-القماش");
        PreviewMessage = await _share.ExportPdfAsync("مصفوفة ألوان القماش", JobInfo,
            new[] { section }, true, path);
    }

    /// <summary>طباعة الورقة الفنية كاملة (A4 طولي).</summary>
    [RelayCommand]
    private async Task PrintTechSheetAsync()
    {
        var mix = Mix.Select(m => new[] { m.PrintOrder, m.ColorName, m.InkType, m.ScreenNo }).ToList();
        var sizes = Sizes.Select(s => new[] { s.SizeName, s.Qty, s.DropNeck, s.DropSleeve, s.DropWidth }).ToList();
        var fabrics = Fabrics.Select(f => new[] { f.FabricColorName, f.ColorsPrinted, f.Notes }).ToList();

        var sections = new List<AllamErp.Infrastructure.Reporting.ExportSection>
        {
            new("جدول الخلطة (شبلونة ولون)", new[]
            {
                new AllamErp.Infrastructure.Reporting.ExportColumn("ترتيب", 0.6f, true),
                new AllamErp.Infrastructure.Reporting.ExportColumn("اللون", 2f),
                new AllamErp.Infrastructure.Reporting.ExportColumn("الحبر", 1.2f),
                new AllamErp.Infrastructure.Reporting.ExportColumn("الشبلونة", 1f)
            }, mix, Array.Empty<string>()),
            new("السقوط للمقاسات (سم)", new[]
            {
                new AllamErp.Infrastructure.Reporting.ExportColumn("المقاس", 1f),
                new AllamErp.Infrastructure.Reporting.ExportColumn("الكمية", 0.8f, true),
                new AllamErp.Infrastructure.Reporting.ExportColumn("من الرقبة", 1f, true),
                new AllamErp.Infrastructure.Reporting.ExportColumn("من الكم", 1f, true),
                new AllamErp.Infrastructure.Reporting.ExportColumn("العرض", 0.8f, true)
            }, sizes, Array.Empty<string>()),
            new("ألوان القماش", new[]
            {
                new AllamErp.Infrastructure.Reporting.ExportColumn("لون القماش", 1.6f),
                new AllamErp.Infrastructure.Reporting.ExportColumn("الألوان المطبوعة عليه", 3f),
                new AllamErp.Infrastructure.Reporting.ExportColumn("ملاحظات", 2f)
            }, fabrics, Array.Empty<string>())
        };

        var path = AllamErp.Wpf.Services.DocumentShareService.PrintPathFor($"ورقة-فنية-{SelectedJob?.Label}");
        PreviewMessage = await _share.ExportPdfAsync("مواصفات أمر الطباعة", JobInfo, sections, false, path);
    }
}
