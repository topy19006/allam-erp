using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Reporting;
using QuestPDF.Fluent;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record DuesEmployeeOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر مستحق: بيتعلّم مدفوع لو اتحسب في مسير رواتب.</summary>
public sealed class DuesRow
{
    public DuesRow(string date, string orderNumber, string stage, int qtyGood, decimal rate, decimal wage, bool isPaid)
    {
        Date = date;
        OrderNumber = orderNumber;
        Stage = stage;
        QtyGood = qtyGood.ToString("N0", CultureInfo.InvariantCulture);
        Rate = rate.ToString("N2", CultureInfo.InvariantCulture);
        Wage = MoneyFormat.Amount(wage);
        WageValue = wage;
        IsPaid = isPaid;
        StatusLabel = isPaid ? "مصروف" : "مستحق";
    }

    public string Date { get; }
    public string OrderNumber { get; }
    public string Stage { get; }
    public string QtyGood { get; }
    public string Rate { get; }
    public string Wage { get; }
    public decimal WageValue { get; }
    public bool IsPaid { get; }
    public string StatusLabel { get; }
}

/// <summary>
/// كشف مستحقات العامل من إنتاجه بالقطعة لكل عامل، أسبوعي أو شهري، يطبع A4 ويتوقّع.
/// </summary>
public sealed partial class WorkerDuesViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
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

    public WorkerDuesViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<DuesEmployeeOption> Employees { get; } = new();
    public ObservableCollection<DuesRow> Rows { get; } = new();

    /// <summary>بنود الفترة بعد فلتر الحالة — البحث بيفلتر منها من غير رجوع للداتابيز.</summary>
    private readonly List<DuesRow> _allRows = new();

    /// <summary>فلتر بحث في البنود برقم الأمر أو المرحلة أو التاريخ.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.OrderNumber.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Stage.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }

        UpdateTotalsScope();
    }

    /// <summary>
    /// الإجماليات فوق بتتحسب من كل الصفوف مش من المفلتر — نطاقها بيتكتب جنبها، وإلا المستخدم
    /// بيفلتر ل٥ صفوف وبيشوف إجمالي الشهر كله ويحسبه على المعروض.
    /// </summary>
    private void UpdateTotalsScope()
    {
        var all = _allRows.Sum(r => r.WageValue).ToString("N2", CultureInfo.InvariantCulture);
        var period = $"{FromText} — {ToText}";
        PeriodLabel = Rows.Count == _allRows.Count
            ? $"{period} · كل الصفوف ({_allRows.Count.ToString("N0", CultureInfo.InvariantCulture)})"
            : $"{period} · كل الصفوف: {all} — المعروض: "
              + $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} صف بإجمالي "
              + $"{Rows.Sum(r => r.WageValue).ToString("N2", CultureInfo.InvariantCulture)}";
    }

    [ObservableProperty] private DuesEmployeeOption? selectedEmployee;
    [ObservableProperty] private string fromText = string.Empty;
    [ObservableProperty] private string toText = string.Empty;
    [ObservableProperty] private string totalLabel = "0.00";
    [ObservableProperty] private string qtyLabel = "0";
    [ObservableProperty] private string daysLabel = "0";
    [ObservableProperty] private string periodLabel = string.Empty;
    public ObservableCollection<string> StatusOptions { get; } = new() { "الكل", "مستحق", "مصروف" };
    [ObservableProperty] private string selectedStatus = "الكل";
    [ObservableProperty] private string unpaidLabel = "0.00";
    [ObservableProperty] private string paidLabel = "0.00";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            Employees.Clear();
            foreach (var employee in await _db.Employees.AsNoTracking()
                         .Where(e => !e.IsDeleted).OrderBy(e => e.FullName).ToListAsync())
            {
                Employees.Add(new DuesEmployeeOption(employee.Id, employee.FullName));
            }

            var today = _clock.Today;
            FromText = new DateOnly(today.Year, today.Month, 1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
            ToText = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
            SelectedEmployee ??= Employees.FirstOrDefault();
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

    partial void OnSelectedEmployeeChanged(DuesEmployeeOption? value)
    {
        if (!_loading && value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(WorkerDuesViewModel));
    }

    partial void OnSelectedStatusChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(WorkerDuesViewModel));

    [RelayCommand]
    private Task ChangePeriodAsync() => RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        Rows.Clear();
        if (SelectedEmployee is null) return;

        var from = ParseDate(FromText, _clock.Today.AddDays(-30));
        var to = ParseDate(ToText, _clock.Today);
        if (to < from) (from, to) = (to, from);

        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.EmployeeId == SelectedEmployee.Id && l.WorkDate >= from && l.WorkDate <= to)
            .OrderBy(l => l.WorkDate).ToListAsync();
        var orders = await _db.ProductionOrders.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.OrderNumber);
        var stages = await _db.ProductionStages.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name);

        var all = new List<DuesRow>();
        foreach (var log in logs)
        {
            all.Add(new DuesRow(log.WorkDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                orders.TryGetValue(log.ProductionOrderId, out var number) ? number : "—",
                log.StageId is not null && stages.TryGetValue(log.StageId.Value, out var stage) ? stage : "—",
                log.QtyGood, log.PieceRate, log.Wage, log.PayrollLineId is not null));
        }

        _allRows.Clear();
        foreach (var row in all.Where(r => SelectedStatus == "الكل"
                                           || (SelectedStatus == "مصروف" && r.IsPaid)
                                           || (SelectedStatus == "مستحق" && !r.IsPaid)))
        {
            _allRows.Add(row);
        }

        ApplySearchFilter();

        PaidLabel = all.Where(r => r.IsPaid).Sum(r => r.WageValue).ToString("N2", CultureInfo.InvariantCulture);
        UnpaidLabel = all.Where(r => !r.IsPaid).Sum(r => r.WageValue).ToString("N2", CultureInfo.InvariantCulture);
        TotalLabel = all.Sum(r => r.WageValue).ToString("N2", CultureInfo.InvariantCulture);
        QtyLabel = logs.Sum(l => l.QtyGood).ToString("N0", CultureInfo.InvariantCulture);
        DaysLabel = logs.Select(l => l.WorkDate).Distinct().Count().ToString("N0", CultureInfo.InvariantCulture);
        PeriodLabel = $"من {from:dd/MM/yyyy} إلى {to:dd/MM/yyyy}";
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null || Rows.Count == 0)
        {
            Message = "مفيش مستحقات في الفترة دي.";
            HasMessage = true;
            return;
        }

        var from = ParseDate(FromText, _clock.Today.AddDays(-30));
        var to = ParseDate(ToText, _clock.Today);
        var path = AskPath($"كشف-مستحقات-{SelectedEmployee.Label}.pdf");
        if (path is null) return;

        var model = new WorkerDuesPrintModel(CompanyHeader.Default, SelectedEmployee.Label, from, to,
            Rows.Select(r => new DuesPrintRow(r.Date, r.OrderNumber, r.Stage,
                AllamErp.Shared.ArabicInput.TryInt(r.QtyGood, out var qty) ? qty : 0,
                AllamErp.Shared.ArabicInput.TryNumber(r.Rate, out var rate) ? rate : 0m,
                AllamErp.Shared.ArabicInput.TryNumber(r.Wage, out var wage) ? wage : 0m))
                .ToList(),
            AllamErp.Shared.ArabicInput.TryNumber(TotalLabel, out var total) ? total : 0m,
            PeriodLabel);

        ProductionPrints.WorkerDues(model).GeneratePdf(path);
        Message = $"اتطبع الكشف: {path}";
        HasMessage = true;
        await Task.CompletedTask;
    }

    private static DateOnly ParseDate(string? text, DateOnly fallback) =>
        DateOnly.TryParseExact(text?.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var value)
            ? value
            : fallback;

    private static string? AskPath(string suggested)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = suggested.Replace('/', '-'),
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf"
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
