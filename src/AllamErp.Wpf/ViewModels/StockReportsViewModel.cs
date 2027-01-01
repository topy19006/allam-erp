using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر تقرير عام: عناوين الأعمدة بتتغير حسب التقرير المختار.</summary>
public sealed record ReportGridRow(string A, string B, string C, string D, string E, string F, string G);

public sealed record ReportKind(string Key, string Label);

/// <summary>
/// تقارير المخزون: التقييم مقابل آخر شراء، المخزون الراكد، صلاحية الأحبار والإيمولشن،
/// وإعادة الطلب بضغطة اللي بتولّد أوامر شراء مسودة للناقص.
/// </summary>
public sealed partial class StockReportsViewModel : ObservableObject
{
    private readonly InventoryQueryService _inventory;
    private readonly InventoryService _movements;

    public StockReportsViewModel(InventoryQueryService inventory, InventoryService movements)
    {
        _inventory = inventory;
        _movements = movements;
        SelectedReport = Reports[0];
    }

    public ObservableCollection<ReportKind> Reports { get; } = new()
    {
        new ReportKind("valuation", "التقييم مقابل آخر شراء"),
        new ReportKind("dead", "المخزون الراكد وأسرع الأصناف حركة"),
        new ReportKind("expiry", "صلاحية الأحبار والإيمولشن"),
        new ReportKind("reorder", "إعادة الطلب")
    };

    public ObservableCollection<ReportGridRow> Rows { get; } = new();

    [ObservableProperty] private ReportKind? selectedReport;
    [ObservableProperty] private string days = "90";
    [ObservableProperty] private string h1 = "الكود";
    [ObservableProperty] private string h2 = "الصنف";
    [ObservableProperty] private string h3 = "الرصيد";
    [ObservableProperty] private string h4 = "المتوسط";
    [ObservableProperty] private string h5 = "القيمة";
    [ObservableProperty] private string h6 = "آخر شراء";
    [ObservableProperty] private string h7 = "الفرق";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string totalLabel = "0";
    [ObservableProperty] private string rowsLabel = "—";
    [ObservableProperty] private bool isReorder;
    [ObservableProperty] private string? message;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCardMessage))]
    private bool hasMessage;
    [ObservableProperty] private string stockValue = "—";
    [ObservableProperty] private string belowMinCount = "—";
    [ObservableProperty] private string idleCount = "—";
    [ObservableProperty] private string? exportMessage;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCardMessage))]
    private bool hasExportMessage;

    /// <summary>
    /// كارت الرسائل (العمود الخامس) بيتخفي خالص لما مفيش رسالة ولا رسالة تصدير،
    /// بدل ما يفضل مستطيل فاضي بعرض ٢* على الشاشة من غير أي محتوى.
    /// </summary>
    public bool HasCardMessage => HasMessage || HasExportMessage;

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
        var completed = false;
        BeginLoadVisual();
    try
    {
        await LoadSummaryCardsAsync();
        await RefreshAsync();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>الكروت التلاتة اللي فوق التقارير: قيمة المخزون، تحت الحد، والراكد — قبل ما تختار التقرير.</summary>
    private async Task LoadSummaryCardsAsync()
    {
        var page = await _inventory.LoadAsync(new InventoryFilter(null, null, null, 1, 1));
        StockValue = MoneyFormat.Amount(page.Summary.TotalValue);
        BelowMinCount = page.Summary.BelowMinimum.ToString("N0", CultureInfo.InvariantCulture);

        var window = AllamErp.Shared.ArabicInput.TryInt(Days, out var parsed)
            ? Math.Max(1, parsed)
            : 90;
        var (dead, _) = await _inventory.DeadAndFastAsync(window);
        IdleCount = dead.Count.ToString("N0", CultureInfo.InvariantCulture);
    }

    /// <summary>تصدير التقرير المعروض بنفس أعمدة الشاشة.</summary>
    [RelayCommand]
    private void Export()
    {
        var columns = new List<ExportColumn>
        {
            new(H1, 1.2f),
            new(H2, 2.2f),
            new(H3, 1.1f, true),
            new(H4, 1.1f, true),
            new(H5, 1.2f, true),
            new(H6, 1.2f, true),
            new(H7, 1.1f, true)
        };

        var rows = Rows.Select(row => (IReadOnlyList<string>)new[]
        {
            row.A, row.B, row.C, row.D, row.E, row.F, row.G
        }).ToList();

        var result = AllamErp.Wpf.Services.ScreenExporter.ExportAll(SelectedReport?.Label ?? "تقرير المخزون", columns, rows,
            new[] { $"الإجمالي: {TotalLabel} · السطور: {RowsLabel}" });
        ExportMessage = (result.All(r => r.Ok) ? "اتحفظت 3 ملفات: Excel و PDF و Word" : result.First(r => !r.Ok).Message);
        HasExportMessage = true;
    }

    partial void OnSelectedReportChanged(ReportKind? value)
    {
        if (value is not null) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        Rows.Clear();
        HasMessage = false;
        var key = SelectedReport?.Key ?? "valuation";
        IsReorder = key == "reorder";
        var window = AllamErp.Shared.ArabicInput.TryInt(Days, out var parsed)
            ? Math.Max(1, parsed)
            : 90;

        if (key == "valuation")
        {
            H1 = "الكود";
            H2 = "الصنف";
            H3 = "الرصيد";
            H4 = "المتوسط";
            H5 = "القيمة الدفترية";
            H6 = "آخر سعر شراء";
            H7 = "الفرق";

            var rows = await _inventory.ValuationVsLastPurchaseAsync();
            foreach (var row in rows)
            {
                Rows.Add(new ReportGridRow(row.Sku, row.Name, QtyFormat.Value(row.Qty), Num(row.AvgCost), Num(row.Value),
                    row.LastPrice is { } last ? Num(last) : "—",
                    row.Difference is { } diff ? Num(diff) : "—"));
            }

            Subtitle = "الرصيد بالمتوسط المرجح مقابل آخر سعر شراء — الفرق الموجب يعني السعر طلع";
            TotalLabel = Num(rows.Sum(r => r.Value));
            RowsLabel = rows.Count.ToString("N0", CultureInfo.InvariantCulture);
        }
        else if (key == "dead")
        {
            H1 = "الكود";
            H2 = "الصنف";
            H3 = "الرصيد";
            H4 = "القيمة";
            H5 = "آخر حركة";
            H6 = "أيام بدون حركة";
            H7 = "ملاحظة";

            var (dead, fast) = await _inventory.DeadAndFastAsync(window);
            foreach (var row in dead)
            {
                Rows.Add(new ReportGridRow(row.Sku, row.Name, QtyFormat.Value(row.Qty), Num(row.Value),
                    row.LastMovement?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—",
                    // مفيش صرف مسجّل: «—» مش ٣٠. الرقم ٣٠ كان بيطلع على صنف اتورّد النهاردة
                    // ومحصّلش صرف، فيقراه المستخدم «راكد شهر» وهو مش راكد. نفس عُرف شاشة
                    // ReportIdleStockViewModel اللي بتعرض «—» لما الأيام مش مقاسة.
                    row.DaysIdle?.ToString("N0", CultureInfo.InvariantCulture) ?? "—",
                    row.LastMovement is null ? "لم يُصرف بعد" : "راكد"));
            }

            foreach (var row in fast)
            {
                Rows.Add(new ReportGridRow(row.Sku, row.Name, QtyFormat.Value(row.QtyOut), Num(row.ValueOut),
                    "آخر " + window.ToString("N0", CultureInfo.InvariantCulture) + " يوم", "—", "أسرع حركة"));
            }

            Subtitle = $"أصناف بدون حركة {window} يوم، وأسرع الأصناف حركة في نفس الفترة";
            TotalLabel = Num(dead.Sum(r => r.Value));
            RowsLabel = (dead.Count + fast.Count).ToString("N0", CultureInfo.InvariantCulture);
        }
        else if (key == "expiry")
        {
            H1 = "الكود";
            H2 = "الصنف";
            H3 = "الشحنة";
            H4 = "الصلاحية";
            H5 = "الكمية";
            H6 = "أيام متبقية";
            H7 = "الحالة";

            var rows = await _inventory.ExpiringBatchesAsync(window);
            foreach (var row in rows)
            {
                Rows.Add(new ReportGridRow(row.Sku, row.Name, row.LotNo,
                    row.ExpiryDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—",
                    QtyFormat.Value(row.QtyRemaining), row.DaysLeft.ToString("N0", CultureInfo.InvariantCulture), row.Status));
            }

            Subtitle = $"شحنات بتنتهي خلال {window} يوم — الصرف من شحنة منتهية ممنوع";
            TotalLabel = Num(rows.Sum(r => r.QtyRemaining * r.UnitCost));
            RowsLabel = rows.Count.ToString("N0", CultureInfo.InvariantCulture);
        }
        else
        {
            H1 = "الكود";
            H2 = "الصنف";
            H3 = "الرصيد";
            H4 = "الحد الأدنى";
            H5 = "الكمية المقترحة";
            H6 = "آخر مورد";
            H7 = "آخر سعر";

            var rows = await _inventory.ReorderSuggestionsAsync();
            foreach (var row in rows)
            {
                Rows.Add(new ReportGridRow(row.Sku, row.Name, QtyFormat.Value(row.Qty), QtyFormat.Value(row.MinQty), QtyFormat.Value(row.SuggestedQty),
                    row.Supplier ?? "—", Num(row.LastPrice)));
            }

            Subtitle = "الأصناف تحت الحد الأدنى — الكمية المقترحة ترجّع الرصيد لضعف الحد الأدنى";
            TotalLabel = rows.Count.ToString("N0", CultureInfo.InvariantCulture);
            RowsLabel = rows.Count.ToString("N0", CultureInfo.InvariantCulture);
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>One button: a draft purchase order per supplier for everything below the minimum.</summary>
    [RelayCommand]
    private async Task GenerateOrdersAsync()
    {
        HasMessage = false;
        var result = await _movements.GenerateReorderPurchaseOrdersAsync(null, DateOnly.FromDateTime(DateTime.Today));
        if (result.IsFailure)
        {
            Message = result.Error.Message;
            HasMessage = true;
            return;
        }

        var generation = result.Value;
        Message = generation.OrderNumbers.Count == 0
            ? "مفيش أصناف تحت الحد الأدنى تحتاج طلب."
            : $"اتعملت {generation.OrderNumbers.Count} أوامر شراء مسودة ({string.Join(", ", generation.OrderNumbers)}) " +
              $"لـ{generation.ItemsCovered} صنف" +
              (generation.ItemsWithoutSupplier > 0
                  ? $"، و{generation.ItemsWithoutSupplier} صنف ملهاش مورد سابق."
                  : ".");
        HasMessage = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Stock");

    private static string Num(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
