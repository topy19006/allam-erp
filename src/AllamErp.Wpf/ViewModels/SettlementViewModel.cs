using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

public sealed record SettlementEmployeeOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// مخالصة نهاية الخدمة: مستحقات، سلف متبقية، بدل إجازات، خصومات — بسند وتوقيع.
/// </summary>
public sealed partial class SettlementViewModel : ObservableObject
{
    private const string EntitlementKey = "hr.leave.annual.days";

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private bool _loading;

    private readonly SettlementService _settlement;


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

    public SettlementViewModel(IAppDbContext db, IClock clock, SettlementService settlement)
    {
        _db = db;
        _clock = clock;
        _settlement = settlement;
    }

    public ObservableCollection<SettlementEmployeeOption> Employees { get; } = new();

    [ObservableProperty] private SettlementEmployeeOption? selectedEmployee;
    [ObservableProperty] private string employeeLabel = "—";
    [ObservableProperty] private string hireLabel = "—";
    [ObservableProperty] private string baseSalaryLabel = "0.00";
    /// <summary>آخر أجر = الأساسي + البدل الثابت (نفس اللي مكافأة نهاية الخدمة بتتحسب عليه).</summary>
    [ObservableProperty] private string allowanceLabel = "0.00";
    [ObservableProperty] private string lastWageLabel = "—";
    /// <summary>من إيه اتكوّن آخر أجر — رقم من غير تركيبه مش رقم.</summary>
    [ObservableProperty] private string lastWageBasisLabel = string.Empty;
    /// <summary>أيام الإجازات، أو سبب إن القيمة مش معروفة.</summary>
    [ObservableProperty] private string leaveBasisLabel = string.Empty;
    /// <summary>سبب المكافأة: مدة الخدمة × شهور الأجر — السبب أهم من الرقم.</summary>
    [ObservableProperty] private string awardBasisLabel = string.Empty;
    /// <summary>المكافآت صفر هنا صفر حقيقي (مفيش مكافأة معتمدة)، مش قيمة مش معروفة.</summary>
    [ObservableProperty] private string bonusesBasisLabel = "معتمدة في السنة — صفر يعني مفيش مكافآت معتمدة";
    [ObservableProperty] private string custodyLabel = "0.00";
    [ObservableProperty] private string otherDeductionLabel = "0.00";
    [ObservableProperty] private string leaveDaysLabel = "0";
    [ObservableProperty] private string leaveValueLabel = "0.00";
    [ObservableProperty] private string loanRemainingLabel = "0.00";
    [ObservableProperty] private string penaltiesLabel = "0.00";
    [ObservableProperty] private string bonusesLabel = "0.00";
    /// <summary>مكافأة نهاية الخدمة المحسوبة بقانون العمل — نفس رقم القيد اللي بيتحسب في المسير.</summary>
    [ObservableProperty] private string awardLabel = "0.00";
    [ObservableProperty] private string otherDeductionText = "0";
    /// <summary>سبب الخروج — بيتسجل في ملف الموظف وفي القيد.</summary>
    [ObservableProperty] private string exitReason = "استقالة";
    [ObservableProperty] private string netLabel = "0.00";
    /// <summary>ملخص التصفية: المستحقات − الخصومات − السلف = الصافي.</summary>
    [ObservableProperty] private string grossLabel = "0.00";
    [ObservableProperty] private string deductionsLabel = "0.00";
    [ObservableProperty] private string loansLabel = "0.00";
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
                         .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).ToListAsync())
            {
                Employees.Add(new SettlementEmployeeOption(employee.Id, employee.FullName));
            }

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

    /// <summary>
    /// مدة الخدمة بالنص: «4 سنين و6 شهور». بتتحوّل من نفس كسر السنين اللي الحساب بيستخدمه
    /// (شهور ÷ ١٢)، عشان اللي يقرأ يشوف المدة اللي المكافأة اتحسبت عليها.
    /// </summary>
    private static string YearsText(decimal years)
    {
        var months = (int)Math.Round(years * 12m, MidpointRounding.AwayFromZero);
        var wholeYears = months / 12;
        var restMonths = months % 12;
        if (wholeYears == 0 && restMonths == 0) return "أقل من شهر";
        var parts = new List<string>();
        if (wholeYears > 0) parts.Add($"{wholeYears.ToString(CultureInfo.InvariantCulture)} سنة");
        if (restMonths > 0) parts.Add($"{restMonths.ToString(CultureInfo.InvariantCulture)} شهر");
        return string.Join(" و", parts);
    }

    partial void OnSelectedEmployeeChanged(SettlementEmployeeOption? value)
    {
        if (!_loading && value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(SettlementViewModel));
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        if (SelectedEmployee is null) return;

        // كل الأرقام من خدمة المخالصة نفسها اللي بتعتمد وترحّل القيد — مفيش حساب تاني في الشاشة.
        var result = await _settlement.CalculateAsync(SelectedEmployee.Id, _clock.Today);
        if (result is null) return;

        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == SelectedEmployee.Id);
        if (employee is null) return;

        EmployeeLabel = result.EmployeeName;
        HireLabel = employee.HireDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        // «الأجر الأساسي» يعني الأساسي. البدل الثابت سطر مستقل على الشاشة وعلى الورقة —
        // قبل كده الاتنين كانوا تحت اسم «الأساسي»، والورقة اللي الموظف بيوقّعها كانت بتسمّي الرقم باسم غير اسمه.
        BaseSalaryLabel = Money(employee.BaseSalaryOrRate);
        AllowanceLabel = Money(employee.FixedAllowance);

        LastWageLabel = Money(result.LastWage);
        // التركيب + الفترة اللي الرقم بيغطيها. آخر شهر بيتناسب على آخر يوم عمل من سجل الحضور؛
        // ولو مفيش سجل حضور في الشهر، بنقول إنه شهر كامل بالسبب بدل ما الرقم يبان من غير تفسير.
        var wageBasis = employee.FixedAllowance > 0m
            ? $"أساسي {Money(employee.BaseSalaryOrRate)} + بدل {Money(employee.FixedAllowance)}"
            : "أساسي فقط";
        var wagePeriod = result.LastWageFullMonth
            ? "شهر كامل (مفيش سجل حضور في شهر الخروج)"
            : $"{result.LastWageDays.ToString("N0", CultureInfo.InvariantCulture)} من " +
              $"{result.LastWageDaysInMonth.ToString("N0", CultureInfo.InvariantCulture)} يومًا";
        LastWageBasisLabel = $"{wageBasis} · {wagePeriod}";

        LeaveDaysLabel = result.LeaveDays.ToString("0.#", CultureInfo.InvariantCulture);
        // رصيد السنة مش مرحّل ⇒ القيمة مش معروفة: «—» وسببها، مش صفر كأنه حقيقة.
        LeaveValueLabel = result.LeaveBalanceMissing ? "—" : Money(result.LeaveValue);
        LeaveBasisLabel = result.LeaveBalanceMissing
            ? "رصيد السنة مش مرحّل — شغّل ترحيل الإجازات وأعد الحساب"
            : $"أيام متبقية: {result.LeaveDays.ToString("0.#", CultureInfo.InvariantCulture)}";
        LoanRemainingLabel = Money(result.LoanRemaining);
        BonusesLabel = Money(result.Bonuses);
        // المكافأة اللي المسير دفعها بتفضل معروضة — بس بتقول مسيرها، عشان محمد يشوفها ومايظنهاش ضاعت.
        BonusesBasisLabel = result.BonusesPaidInPayroll > 0m
            ? $"مدفوعة في مسير رقم {string.Join("، ", result.BonusesPaidRunIds ?? new List<int>())} — مش محسوبة هنا"
            : "معتمدة في السنة — صفر يعني مفيش مكافآت معتمدة";
        PenaltiesLabel = Money(result.Penalties);
        // تاريخ تعيين مش مسجّل ⇒ المكافأة مش معروفة، مش صفر.
        var hireDateRecorded = employee.HireDate.Year >= 1900;
        AwardLabel = hireDateRecorded ? Money(result.EndOfServiceAward) : "—";
        AwardBasisLabel = !hireDateRecorded
            ? "تاريخ التعيين مش مسجّل — سجّله وأعد الحساب"
            : result.YearsOfService <= 0m
                ? "أقل من شهر خدمة — مفيش مكافأة"
                : $"خدمة {YearsText(result.YearsOfService)} · {result.AwardMonths.ToString("0.##", CultureInfo.InvariantCulture)} شهر أجر";

        var other = AllamErp.Shared.ArabicInput.TryNumber(OtherDeductionText, out var otherValue) ? otherValue : 0m;
        var net = result.NetSettlement - other;
        // السالب مش صفر: موظف سلفه أكبر من مستحقاته الشاشة كانت بتقول «صافي 0.00» —
        // وده إخفاء دين في شاشة مخالصة. السالب بيظهر سالب ومكتوب عليه «عليه».
        NetLabel = net < 0m ? "عليه " + Money(-net) : Money(net);
        GrossLabel = Money(result.LastWage + result.LeaveValue + result.EndOfServiceAward + result.Bonuses);
        DeductionsLabel = Money(result.Penalties + result.CustodyValue + other);
        LoansLabel = Money(result.LoanRemaining);
        CustodyLabel = Money(result.CustodyValue);
        OtherDeductionLabel = Money(other);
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
        if (SelectedEmployee is null)
        {
            Message = "اختر الموظف.";
            HasMessage = true;
            return;
        }

        await RefreshAsync();

        var model = new SettlementPrintModel(CompanyHeader.Default, EmployeeLabel, HireLabel, _clock.Today,
            BaseSalaryLabel, AllowanceLabel, LeaveDaysLabel, LeaveValueLabel, AwardLabel, LoanRemainingLabel,
            BonusesLabel, PenaltiesLabel, OtherDeductionText, NetLabel);

        var path = AskPath($"مخالصة-{EmployeeLabel}.pdf");
        if (path is null) return;

        SettlementPrints.EndOfService(model).GeneratePdf(path);
        Message = $"اتطبع المخالصة: {path}";
        HasMessage = true;
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null)
        {
            Message = "اختر الموظف.";
            HasMessage = true;
            return;
        }

        // الاعتماد بيمر على خدمة المخالصة: بتقفل الموظف والسلف وترحّل قيد المخالصة على الدفاتر.
        var result = await _settlement.FinalizeAsync(SelectedEmployee.Id, _clock.Today,
            string.IsNullOrWhiteSpace(ExitReason) ? "استقالة" : ExitReason);
        if (result.IsFailure)
        {
            Message = result.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتعملت مخالصة {EmployeeLabel}، واتقفلت سلفه، واترحّل قيد المخالصة على الحسابات.";
        HasMessage = true;
        await LoadAsync();
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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
