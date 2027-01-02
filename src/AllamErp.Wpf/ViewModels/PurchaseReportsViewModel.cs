using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Services;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record PurchaseReportKind(string Key, string Label);

public sealed record PurchaseReportOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// تقارير المشتريات: مقارنة أسعار الموردين لنفس الخامة، متابعة مواعيد التوريد ومين المسؤول،
/// وكشف حساب المورد وأعمار مستحقاته.
/// </summary>
public sealed partial class PurchaseReportsViewModel : ObservableObject
{
    private readonly PurchasesQueryService _purchases;
    private readonly IAppDbContext _db;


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

    public PurchaseReportsViewModel(PurchasesQueryService purchases, IAppDbContext db)
    {
        _purchases = purchases;
        _db = db;
        selectedReport = Reports[0];
    }

    public ObservableCollection<PurchaseReportKind> Reports { get; } = new()
    {
        new PurchaseReportKind("prices", "مقارنة أسعار الموردين"),
        new PurchaseReportKind("delivery", "متابعة مواعيد التوريد"),
        new PurchaseReportKind("statement", "كشف حساب المورد وأعمار المستحقات")
    };

    public ObservableCollection<ReportGridRow> Rows { get; } = new();
    public ObservableCollection<PurchaseReportOption> Suppliers { get; } = new();

    [ObservableProperty] private PurchaseReportKind? selectedReport;
    [ObservableProperty] private PurchaseReportOption? selectedSupplier;
    [ObservableProperty] private string search = string.Empty;
    [ObservableProperty] private string h1 = "الكود";
    [ObservableProperty] private string h2 = "الصنف";
    [ObservableProperty] private string h3 = "المورد";
    [ObservableProperty] private string h4 = "آخر سعر";
    [ObservableProperty] private string h5 = "أرخص سعر";
    [ObservableProperty] private string h6 = "الفرق";
    [ObservableProperty] private string h7 = "ملاحظة";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private bool showValueKpis = true;
    [ObservableProperty] private string currentLabel = "0";
    [ObservableProperty] private string lateLabel = "0";
    [ObservableProperty] private string totalLabel = "0";
    [ObservableProperty] private string rowsLabel = "0";
    [ObservableProperty] private bool isStatement;
    /// <summary>سطر «عرض أول ٥٠٠ من ...» — فاضي لما الليستة كلها ظاهرة.</summary>
    [ObservableProperty] private string capNote = string.Empty;

    private bool _loading;
    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            Suppliers.Clear();
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
                         .OrderBy(s => s.Name).Take(300).ToListAsync())
            {
                Suppliers.Add(new PurchaseReportOption(supplier.Id, supplier.Name));
            }

            SelectedSupplier ??= Suppliers.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedReportChanged(PurchaseReportKind? value)
    {
        if (value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(PurchaseReportsViewModel));
    }

    partial void OnSelectedSupplierChanged(PurchaseReportOption? value)
    {
        if (!_loading && value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(PurchaseReportsViewModel));
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        await _gate.WaitAsync();
        try
        {
            await RefreshCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private async Task RefreshCoreAsync()
    {
        Rows.Clear();
        var key = SelectedReport?.Key ?? "prices";
        IsStatement = key == "statement";
        // تقرير «أسعار اتغيرت» مفيهوش إجمالي قيمة ولا متأخر/مستحق — الكروت دي كانت بتتعرض
        // بـ«0.00» ثابت، يعني رقم كداب. بنخفيها بدل ما نعرض صفر مش حقيقي.
        ShowValueKpis = key != "prices";

        if (key == "prices")
        {
            H1 = "الكود";
            H2 = "الصنف";
            H3 = "المورد";
            H4 = "آخر سعر";
            H5 = "أرخص سعر";
            H6 = "الفرق";
            H7 = "آخر تاريخ";

            var page = await _purchases.SupplierPriceComparisonAsync(Search);
            foreach (var row in page.Items)
            {
                Rows.Add(new ReportGridRow(row.Sku, row.Name, row.Supplier, Num(row.LastPrice), Num(row.BestPrice),
                    Num(row.Difference), row.LastDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)));
            }

            CapNote = page.Note;

            Subtitle = "آخر سعر شراء لكل مورد لنفس الخامة — الفرق الموجب يعني المورد أغلى من أرخص عرض";
            // كارت «الإجمالي» بيعرض مبلغ — والتقرير ده بيقارن أسعار ومفيهوش إجمالي مبلغ،
            // فبيعرض «—». اللي كان بيحصل: عدد الصفوف بيتعرض تحت اسم «الإجمالي»، فمحمد
            // بيقرا «4» ويفتكر إنه صرف ٤ جنيه. عدد الصفوف مكانه كارت «السطور».
            TotalLabel = MoneyFormat.Placeholder;
            RowsLabel = QtyFormat.Value(page.Total);
            CurrentLabel = MoneyFormat.Placeholder;
            LateLabel = MoneyFormat.Placeholder;
        }
        else if (key == "delivery")
        {
            H1 = "رقم الأمر";
            H2 = "المورد";
            H3 = "التوريد المتوقع";
            H4 = "تأخير بالأيام";
            H5 = "المتبقي بالقيمة";
            H6 = "المسؤول";
            H7 = "الحالة";

            var page = await _purchases.DeliveryFollowUpAsync();
            foreach (var row in page.Items)
            {
                Rows.Add(new ReportGridRow(row.Number, row.Supplier,
                    row.ExpectedDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—",
                    row.DaysLate.ToString("N0", CultureInfo.InvariantCulture), Num(row.RemainingValue),
                    row.Owner, row.DaysLate > 0 ? "متأخر" : "في الميعاد"));
            }

            CapNote = page.Note;
            Subtitle = "الأوامر اللي فات ميعاد توريدها، وعدد أيام التأخير، ومين مسؤول المتابعة";
            LateLabel = page.Items.Count(r => r.DaysLate > 0).ToString("N0", CultureInfo.InvariantCulture);
            TotalLabel = Num(page.Items.Sum(r => r.RemainingValue));

            // «مستحق حالي» كارت مبلغ — كان بياخد عدد الصفوف. التقرير مابيحسبش مستحق
            // منفصل عن الإجمالي، فبيقول «—» بدل رقم غلط تحت اسم مبلغ.
            CurrentLabel = MoneyFormat.Placeholder;
        }
        else
        {
            H1 = "التاريخ";
            H2 = "المستند";
            H3 = "النوع";
            H4 = "مدين";
            H5 = "دائن";
            H6 = "الرصيد";
            H7 = "—";

            CapNote = string.Empty;
            if (SelectedSupplier is null)
            {
                Subtitle = "اختار المورد.";
                return;
            }

            var statement = await _purchases.SupplierStatementAsync(SelectedSupplier.Id);
            foreach (var row in statement.Rows)
            {
                Rows.Add(new ReportGridRow(row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    row.Document, row.Type, Num(row.Debit), Num(row.Credit), Num(row.Balance), "—"));
            }

            Subtitle = $"{statement.Supplier} — الرصيد {Num(statement.Balance)} ج.م · " +
                       $"مستحق حالي {Num(statement.Aging.Current)} · 30 يوم {Num(statement.Aging.Days30)} · " +
                       $"60 يوم {Num(statement.Aging.Days60)} · أكثر {Num(statement.Aging.Days90Plus)}";
            CurrentLabel = Num(statement.Aging.Current);
            LateLabel = Num(statement.Aging.Days90Plus);
            TotalLabel = Num(statement.Aging.Total);
            RowsLabel = statement.Rows.Count.ToString("N0", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// «تصدير الكل»: بيجيب الليستة كاملة (من غير سقف العرض) ويصدّرها Excel وPDF وWord
    /// بنفس أعمدة الجدول الظاهرة.
    /// </summary>
    [RelayCommand]
    private async Task ExportAllAsync()
    {
        var key = SelectedReport?.Key ?? "prices";
        var rows = new List<IReadOnlyList<string>>();

        if (key == "prices")
        {
            var all = await _purchases.SupplierPriceComparisonAsync(Search, int.MaxValue);
            rows.AddRange(all.Items.Select(row => (IReadOnlyList<string>)new[]
            {
                row.Sku, row.Name, row.Supplier, Num(row.LastPrice), Num(row.BestPrice), Num(row.Difference),
                row.LastDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            }));
        }
        else if (key == "delivery")
        {
            var all = await _purchases.DeliveryFollowUpAsync(int.MaxValue);
            rows.AddRange(all.Items.Select(row => (IReadOnlyList<string>)new[]
            {
                row.Number, row.Supplier,
                row.ExpectedDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—",
                row.DaysLate.ToString("N0", CultureInfo.InvariantCulture), Num(row.RemainingValue), row.Owner,
                row.DaysLate > 0 ? "متأخر" : "في الميعاد"
            }));
        }
        else
        {
            if (SelectedSupplier is null) return;
            var statement = await _purchases.SupplierStatementAsync(SelectedSupplier.Id);
            rows.AddRange(statement.Rows.Select(row => (IReadOnlyList<string>)new[]
            {
                row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), row.Document, row.Type,
                Num(row.Debit), Num(row.Credit), Num(row.Balance), "—"
            }));
        }

        var columns = new[]
        {
            new ExportColumn(H1, 120), new ExportColumn(H2, 220), new ExportColumn(H3, 160),
            new ExportColumn(H4, 110, Numeric: true), new ExportColumn(H5, 110, Numeric: true),
            new ExportColumn(H6, 110, Numeric: true), new ExportColumn(H7, 140)
        };

        var summary = new[]
        {
            $"{SelectedReport?.Label}: {rows.Count.ToString("N0", CultureInfo.InvariantCulture)} صف"
        };

        var results = ScreenExporter.ExportAll(SelectedReport?.Label ?? "تقرير المشتريات", columns, rows, summary);
        ShellNavigation.Toast(results.All(r => r.Ok)
            ? "اتحفظت ملفات التصدير (Excel و PDF و Word)"
            : results.First(r => !r.Ok).Message);
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");

    private static string Num(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
