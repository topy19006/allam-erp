using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// سطر مسير في قايمة «قسايم الرواتب». بيحمل إجماليات المسير نفسه (صافي/ضريبة/تأمينات) عشان
/// الكروت التلاتة تعرضها من أول ما المسير يتختار — مش تستنى «عرض القسايم».
/// </summary>
public sealed record PayrollRunUiRow(int Id, string Month, string Status, string TotalNet,
    decimal Net, decimal Tax, decimal Insurance, decimal EmployeeInsurance = 0m, decimal EmployerInsurance = 0m);

public sealed record PayslipUiRow(int EmployeeId, string Code, string Name, string Gross, string Tax,
    string Insurance, string Net, string Leave, string LoanRemaining);

/// <summary>
/// بند ١٤٦ + ١٤٧: قسايم الرواتب بتفصيل كامل (مع رصيد الإجازات والسلف) وتصدير ملف تحويل بنكي.
/// </summary>
public sealed partial class HrPayslipsViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly PayslipService _payslips;
    private readonly PayrollBankExportService _bank;
    private readonly IClock _clock;
    private readonly AllamErp.Wpf.Services.PayrollPrintService _print;

    public HrPayslipsViewModel(IAppDbContext db, PayslipService payslips, PayrollBankExportService bank, IClock clock,
        AllamErp.Wpf.Services.PayrollPrintService print)
    {
        _db = db;
        _payslips = payslips;
        _bank = bank;
        _clock = clock;
        _print = print;
    }

    public ObservableCollection<PayrollRunUiRow> Runs { get; } = new();
    public ObservableCollection<PayslipUiRow> Payslips { get; } = new();

    [ObservableProperty] private PayrollRunUiRow? selectedRun;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string totalNetLabel = "0.00";
    [ObservableProperty] private string totalTaxLabel = "0.00";
    [ObservableProperty] private string totalInsuranceLabel = "0.00";
    /// <summary>بحث نصي في كشوف المسير: كود الموظف أو اسمه.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    private readonly List<PayslipUiRow> _allPayslips = new();

    partial void OnSearchTextChanged(string value) => ApplySearch();


    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Payslips.Clear();
        foreach (var row in _allPayslips)
        {
            if (term.Length == 0
                || row.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                || row.Code.Contains(term, StringComparison.CurrentCultureIgnoreCase))
                Payslips.Add(row);
        }
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        var runs = await _db.PayrollRuns.AsNoTracking().OrderByDescending(r => r.Month)
            .Take(24).ToListAsync();
        Runs.Clear();
        foreach (var run in runs)
        {
            Runs.Add(new PayrollRunUiRow(run.Id, run.Month, run.Status == "locked" ? "مقفل" : "محسوب",
                Money(run.TotalNet), run.TotalNet, run.TotalTax,
                run.TotalEmployeeInsurance + run.TotalEmployerInsurance,
                run.TotalEmployeeInsurance, run.TotalEmployerInsurance));
        }

        if (Runs.Count == 0)
        {
            // مفيش مسير خالص: «—» مش «0.00» — الصفر بيوهم إن المسير موجود وفاضي.
            SelectedRun = null;
            TotalNetLabel = TotalTaxLabel = TotalInsuranceLabel = "—";
        }
        else if (SelectedRun is null) SelectedRun = Runs[0];

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    /// <summary>
    /// الكروت التلاتة (صافي/ضريبة/تأمينات) بتتملى من إجماليات المسير المختار لحظة اختياره.
    /// قبل كده كانت بتفضل «0.00» لحد ما المستخدم يضغط «عرض القسايم» — رقم غلط على الشاشة.
    /// </summary>
    partial void OnSelectedRunChanged(PayrollRunUiRow? value)
    {
        if (value is null) return;
        TotalNetLabel = Money(value.Net);
        TotalTaxLabel = Money(value.Tax);
        // حصة الموظف هي الرقم الأساسي — نفس نطاق كارت المسير. حصة الشركة في سطر تحت،
        // فالاتنين مقروءين ومش متناقضين: كارت بيجمع اتنين وكارت بيجمع واحد بيبان غلط.
        TotalInsuranceLabel = Money(value.EmployeeInsurance);
        // نفس نطاق الكارت بعد «عرض القسايم»: حصة الموظف + حصة الشركة من إجماليات المسير.
        // قبل كده كان الرقم نفسه بس من غير ما يقول نطاقه، فيبان وكأنه اتغيّر بعد الضغط.
        TotalInsuranceNote = value.EmployerInsurance > 0m
            ? $"حصة الشركة (منفصلة): {Money(value.EmployerInsurance)}"
            : "حصة الموظف — إجماليات المسير المختار";

        // والقسايم بتتحمّل مع نفس الاختيار: قبل كده كان لازم يضغط «عرض القسايم»، وكانت الشاشة
        // بتفضل «مفيش قسايم معروضة» على مسير محسوب — واللي بيقراها يفهم إن المسير مفيهوش قسايم.
        AllamErp.Wpf.Services.UiTask.Fire(() => LoadPayslipsAsync(), "HrPayslipsView");
    }

    /// <summary>
    /// تفصيل التأمينات: الكارت بيجمع حصة الموظف + حصة الشركة، وكارت المسير بيجمع حصة الموظف بس —
    /// فالاتنين مش نفس الرقم. النطاق لازم يبان وإلا الفرق يبان كأنه خطأ في الحساب.
    /// </summary>
    [ObservableProperty] private string totalInsuranceNote = string.Empty;

    [RelayCommand]
    private async Task LoadPayslipsAsync()
    {
        if (SelectedRun is null)
        {
            Show("اختار مسير من القائمة");
            return;
        }

        var rows = await _payslips.RunPayslipsAsync(SelectedRun.Id);
        _allPayslips.Clear();
        foreach (var row in rows)
        {
            _allPayslips.Add(new PayslipUiRow(row.EmployeeId, row.EmployeeCode, row.EmployeeName, Money(row.Gross),
                Money(row.IncomeTax), Money(row.EmployeeInsurance), Money(row.Net),
                row.LeaveAvailable.ToString("0.#", CultureInfo.InvariantCulture), Money(row.LoanRemaining)));
        }

        ApplySearch();

        // الكروت بتقرا إجماليات المسير المختار (المصدر الرسمي). القسايم بتأكدها بس لما تبقى موجودة:
        // لو المسير مالوش سطور قسايم، جمعها = صفر — وده كان بيصفّر «صافي المسير» على الشاشة.
        // رقم صفر على مسير محسوب معناه إن محمد يشوف مسير رواتب بـ٠٫٠٠ جنيه.
        if (rows.Count == 0) return;

        TotalNetLabel = Money(rows.Sum(r => r.Net));
        TotalTaxLabel = Money(rows.Sum(r => r.IncomeTax));
        // نفس نطاق كارت المسير بالظبط: حصة الموظف. حصة الشركة سطر تحت، مش مدموجة في الرقم.
        TotalInsuranceLabel = Money(rows.Sum(r => r.EmployeeInsurance));
        TotalInsuranceNote = $"حصة الشركة (منفصلة): {Money(rows.Sum(r => r.EmployerInsurance))}";
    }

    /// <summary>كشف راتب موظف على الورق المعتمد — معاينة PDF.</summary>
    [RelayCommand]
    private async Task PreviewPayslipAsync(PayslipUiRow? row) => await PayslipAsync(row, print: false);

    /// <summary>كشف راتب موظف على الورق المعتمد — طباعة.</summary>
    [RelayCommand]
    private async Task PrintPayslipAsync(PayslipUiRow? row) => await PayslipAsync(row, print: true);

    /// <summary>كل قسايم المسير في ملف PDF واحد، صفحة لكل موظف.</summary>
    [RelayCommand]
    private async Task PrintAllPayslipsAsync()
    {
        if (SelectedRun is null)
        {
            Show("اختار مسير من القائمة");
            return;
        }

        var built = await _print.SaveRunPayslipsAsync(SelectedRun.Id);
        if (built.IsFailure)
        {
            Show(built.Error?.Message ?? "تعذّر تجهيز الكشوف");
            return;
        }

        var problem = AllamErp.Wpf.Services.PrintService.Open(built.Value!);
        Show(problem is null ? $"كشوف المسير: {built.Value}" : $"اتحفظت في {built.Value} — تعذّر فتحها: {problem}");
    }

    private async Task PayslipAsync(PayslipUiRow? row, bool print)
    {
        if (row is null || SelectedRun is null)
        {
            Show("اختار مسير وسطر موظف");
            return;
        }

        var built = await _print.SavePayslipAsync(SelectedRun.Id, row.EmployeeId);
        if (built.IsFailure)
        {
            Show(built.Error?.Message ?? "تعذّر تجهيز الكشف");
            return;
        }

        var problem = print
            ? AllamErp.Wpf.Services.PayrollPrintService.Print(built.Value!)
            : AllamErp.Wpf.Services.PrintService.Open(built.Value!);
        Show(problem is null ? $"كشف {row.Name}: {built.Value}" : $"اتحفظ في {built.Value} — تعذّر فتحه: {problem}");
    }

    [RelayCommand]
    private async Task ExportBankFileAsync()
    {
        if (SelectedRun is null)
        {
            Show("اختار مسير من القائمة");
            return;
        }

        var rows = await _payslips.BankTransferFileAsync(SelectedRun.Id);
        if (rows.Count == 0)
        {
            Show("مفيش موظفين بحسابات بنكية في المسير ده");
            return;
        }

        var folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP");
        var path = System.IO.Path.Combine(folder, $"bank-transfers-{SelectedRun.Month}.xlsx");
        var count = _bank.Write(path, rows, "علام تكستايل");
        Show($"اتصدّر ملف تحويل {count} موظف: {path}");
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}

public sealed record TurnoverMonthUiRow(string Month, string Hired, string Exited, string Tenure, string Headcount,
    string Reasons);

/// <summary>
/// بند ١٥٤: دوران العمالة — الداخل والخارج شهريًا، متوسط مدة البقاء، وأسباب الخروج.
/// </summary>
public sealed partial class HrTurnoverViewModel : ObservableObject
{
    private readonly EmployeesQueryService _employees;
    private readonly IClock _clock;

    public HrTurnoverViewModel(EmployeesQueryService employees, IClock clock)
    {
        _employees = employees;
        _clock = clock;
    }

    public ObservableCollection<TurnoverMonthUiRow> Months { get; } = new();
    public ObservableCollection<string> ExitReasons { get; } = new();

    private readonly List<TurnoverMonthUiRow> _allMonths = new();

    /// <summary>بحث محلي في شهور السنة وأسباب الخروج — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    [ObservableProperty] private string yearLabel = string.Empty;
    [ObservableProperty] private string turnoverLabel = "0%";
    [ObservableProperty] private string tenureLabel = "0";
    /// <summary>سطر تحت رقم الخدمة: متوسط اللي مشي، أو إن محدش مشي.</summary>
    [ObservableProperty] private string tenureHintLabel = string.Empty;
    [ObservableProperty] private string headcountLabel = "0";

    /// <summary>رسالة الشاشة: البانر في الأعلى بيظهرها لما التحميل يفشل (كان مربوط ومش موجود).</summary>
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;

    private void ShowMessage(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        try
        {
            var year = _clock.Today.Year;
            YearLabel = year.ToString(CultureInfo.InvariantCulture);

            var report = await _employees.TurnoverAsync(year);
            _allMonths.Clear();
            foreach (var month in report.Months)
            {
                _allMonths.Add(new TurnoverMonthUiRow(month.Month,
                    month.Hired.ToString(CultureInfo.InvariantCulture),
                    month.Exited.ToString(CultureInfo.InvariantCulture),
                    month.AverageTenureYears.ToString("0.##", CultureInfo.InvariantCulture),
                    month.Headcount.ToString(CultureInfo.InvariantCulture),
                    string.Join("، ", month.ExitReasons)));
            }

            ApplySearch();

            ExitReasons.Clear();
            foreach (var reason in report.ExitReasons) ExitReasons.Add(reason);

            TurnoverLabel = ArFormat.Percent(report.TurnoverPct, "0.##");
            // الرقم اللي بيتعرض هو متوسط خدمة الشغالين دلوقتي. متوسط اللي مشي بيتقال في سطر
            // تحت الرقم — قبل كده كان الرقم بيطلع ٠ لما محدش مشي، والمدير بيقراه «خدمة صفر».
            TenureLabel = report.AverageCurrentTenureYears.ToString("0.##", CultureInfo.InvariantCulture);
            TenureHintLabel = report.AverageTenureYears > 0m
                ? $"اللي مشي: {report.AverageTenureYears.ToString("0.##", CultureInfo.InvariantCulture)} سنة"
                : "محدش مشي السنة دي";
            HeadcountLabel = report.EndHeadcount.ToString(CultureInfo.InvariantCulture);
            ShowMessage(string.Empty);
        }
        catch (Exception ex)
        {
            ShowMessage($"تعذّر تحميل تقرير دوران العمالة: {ex.Message}");
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();


    /// <summary>بحث محلي في الشهور وأسباب الخروج — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;
        Months.Clear();
        foreach (var row in _allMonths)
        {
            if (term.Length == 0
                || row.Month.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Reasons.Contains(term, StringComparison.OrdinalIgnoreCase))
                Months.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;
}

public sealed record FieldCollectionUiRow(int Id, string Receipt, string Customer, string Amount, string Method,
    string Status, string Deposited);

/// <summary>
/// بند ١٣٩: التحصيل الميداني — قبض المندوب، توريده للخزنة، ومطابقة آخر اليوم.
/// </summary>
public sealed partial class SalesFieldCollectionsViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public SalesFieldCollectionsViewModel(SalesService sales, IAppDbContext db, IClock clock)
    {
        _sales = sales;
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<KeyValuePair<int, string>> Reps { get; } = new();
    public ObservableCollection<KeyValuePair<int, string>> CashBoxes { get; } = new();
    public ObservableCollection<FieldCollectionUiRow> Rows { get; } = new();

    private readonly List<FieldCollectionUiRow> _allRows = new();

    /// <summary>بحث محلي في وصولات المندوب — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    [ObservableProperty] private KeyValuePair<int, string> selectedRep;
    [ObservableProperty] private KeyValuePair<int, string> selectedCashBox;
    [ObservableProperty] private string workDate = string.Empty;
    [ObservableProperty] private string collectedLabel = "0.00";
    [ObservableProperty] private string depositedLabel = "0.00";
    [ObservableProperty] private string outstandingLabel = "0.00";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        if (WorkDate.Length == 0) WorkDate = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        if (Reps.Count == 0)
        {
            var reps = await _sales.ListRepsAsync();
            foreach (var rep in reps) Reps.Add(new KeyValuePair<int, string>(rep.Id, rep.Name));
            if (Reps.Count > 0) SelectedRep = Reps[0];
        }

        if (CashBoxes.Count == 0)
        {
            var boxes = await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Id)
                .Select(b => new { b.Id, b.Name }).ToListAsync();
            foreach (var box in boxes) CashBoxes.Add(new KeyValuePair<int, string>(box.Id, box.Name));
            if (CashBoxes.Count > 0) SelectedCashBox = CashBoxes[0];
        }

        await RefreshAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task RefreshAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        if (SelectedRep.Key == 0 || !DateOnly.TryParse(WorkDate, out var date)) return;

        var reconciliation = await _sales.FieldDayReconciliationAsync(SelectedRep.Key, date);
        if (reconciliation is null) return;

        _allRows.Clear();
        foreach (var row in reconciliation.Rows)
        {
            _allRows.Add(new FieldCollectionUiRow(row.Id, row.ReceiptNumber, row.Customer, Money(row.Amount),
                AllamErp.Wpf.Converters.StatusToArabicConverter.Translate(row.Method), row.Status == "deposited" ? "موَرَّد" : "في العهدة",
                row.DepositedAt?.ToString(AppDate.DisplayFormatWithTime) ?? "—"));
        }

        ApplySearch();

        CollectedLabel = Money(reconciliation.Collected);
        DepositedLabel = Money(reconciliation.Deposited);
        OutstandingLabel = Money(reconciliation.Outstanding);

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    [RelayCommand]
    private async Task DepositAsync()
    {
        if (SelectedRep.Key == 0 || SelectedCashBox.Key == 0)
        {
            Show("اختار المندوب والخزنة");
            return;
        }

        if (!DateOnly.TryParse(WorkDate, out var date))
        {
            Show("التاريخ لازم يكون بصيغة يوم/شهر/سنة");
            return;
        }

        var result = await _sales.DepositFieldCollectionsAsync(SelectedRep.Key, date, SelectedCashBox.Key);
        Show(result.IsFailure ? result.Error.Message : $"اتورّد {ArFormat.Number((result.Value), "N2")} للخزنة");
        if (result.IsSuccess) await RefreshAsync();
    }

    [RelayCommand]
    private async Task ReloadAsync() => await RefreshAsync();

    partial void OnSearchTextChanged(string value) => ApplySearch();


    /// <summary>بحث محلي برقم الوصل أو اسم العميل أو الحالة — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Receipt.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Customer.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
