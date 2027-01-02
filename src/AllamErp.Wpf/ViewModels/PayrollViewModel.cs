using System.Collections.ObjectModel;
using System.Windows;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر موظف في المسير — بالأرقام الخام عشان الإجماليات تتحدّث مع أي تغيير.</summary>
public sealed class PayrollLineItem
{
    public PayrollLineItem(int employeeId, string employee, string wageType, decimal baseAmount, decimal piece,
        decimal bonus, int absenceDays, decimal absenceDeduction, decimal loans, decimal other,
        int unpaidDays, decimal unpaidDeduction, decimal tax, decimal insurance, decimal net, decimal carried)
    {
        EmployeeId = employeeId;
        Employee = employee;
        WageType = wageType;
        BaseValue = baseAmount;
        ExtraValue = piece + bonus;
        // الخصم الكلي = كل اللي بيتخصم فعلاً، بما فيه الضريبة والتأمينات وأيام «بدون أجر».
        // قبل كده كان غياب + سلف + جزاءات بس، فكانت الكروت مش بتتجمع على الصافي.
        DeductionValue = absenceDeduction + loans + other + unpaidDeduction + tax + insurance;
        TaxValue = tax;
        InsuranceValue = insurance;
        UnpaidLeaveValue = unpaidDeduction;
        UnpaidLeaveDays = unpaidDays;
        NetValue = net;
        AbsenceDays = absenceDays;
        HasLoan = loans > 0m;
        HasPenalty = other > 0m;
        Base = Money(baseAmount);
        Piece = Money(piece);
        Bonus = Money(bonus);
        AbsenceDaysLabel = absenceDays.ToString("N0", CultureInfo.InvariantCulture);
        AbsenceDeduction = Money(absenceDeduction);
        Loans = Money(loans);
        Other = Money(other);
        Tax = Money(tax);
        Insurance = Money(insurance);
        // سطر ظاهر لكل خصم: «٣ أيام · 923.08» — الرقم ما ينقصش في صمت.
        UnpaidLeaveLabel = unpaidDays == 0 ? "—" : QtyFormat.Value(unpaidDays) +
            " يوم · " + Money(unpaidDeduction);
        Net = Money(net);
        Carried = Money(carried);
    }

    public int EmployeeId { get; }
    public string Employee { get; }
    public string Initials => Controls.ProdHr.AvatarTile.Initials(Employee);
    public string WageType { get; }
    public decimal BaseValue { get; }
    public decimal ExtraValue { get; }
    public decimal DeductionValue { get; }
    public decimal NetValue { get; }
    public int AbsenceDays { get; }
    public decimal TaxValue { get; }
    public decimal InsuranceValue { get; }
    public decimal UnpaidLeaveValue { get; }
    public int UnpaidLeaveDays { get; }
    public bool HasLoan { get; }
    public bool HasPenalty { get; }
    public string Base { get; }
    public string Piece { get; }
    public string Bonus { get; }
    public string AbsenceDaysLabel { get; }
    public string AbsenceDeduction { get; }
    public string Loans { get; }
    public string Other { get; }
    public string Tax { get; }
    public string Insurance { get; }
    public string UnpaidLeaveLabel { get; }
    public string Net { get; }
    public string Carried { get; }

    public bool HasDues => HasLoan || HasPenalty;

    public string DuesTooltip => HasLoan && HasPenalty ? "عليه سلفة وجزاء الشهر"
        : HasLoan ? "عليه سلفة" : HasPenalty ? "عليه جزاء الشهر" : string.Empty;

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}

public sealed record PayrollBasisOption(string Key, string Label) { public override string ToString() => Label; }

/// <summary>
/// مسير الرواتب: بيحتسب الشهر بالسياسة القديمة (٢٦/٣٠/أيام الشهر/أيام العمل) مع ترحيل المديونية،
/// والخصم والصافي من `PayrollPolicy` في الـDomain — مفيش حساب هنا.
/// وفوق الجدول إجمالي الأساسي والإضافي والخصم والصافي، والموظف اللي عليه سلفة أو جزاء بيبان عليه علامة.
/// </summary>
public sealed partial class PayrollViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveAdjustmentCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly PayrollService _payroll;
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly Services.PayrollPrintService _print;
    private readonly SettingsService _settings;

    public PayrollViewModel(PayrollService payroll, IAppDbContext db, IAuditWriter audit, ICurrentUser currentUser,
        Services.PayrollPrintService print, SettingsService settings)
    {
        _payroll = payroll;
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
        _print = print;
        _settings = settings;
        var today = DateTime.Today;
        foreach (var option in MonthOptions.Around(today.Year, today.Month)) MonthChoices.Add(option);
        SelectedMonthChoice = MonthChoices.FirstOrDefault(o => o.Value == Month) ?? MonthChoices[0];

        foreach (var basis in PayrollPolicy.All)
        {
            Bases.Add(new PayrollBasisOption(basis, PayrollPolicy.Label(basis)));
        }

        // الافتراضي ٢٦ يوم (إعداد محمد) — واللي محفوظ في الإعدادات بيغلب عند أول فتح.
        SelectedBasis = Bases.FirstOrDefault(b => b.Key == PayrollPolicy.Default) ?? Bases[0];
    }

    public ObservableCollection<PayrollLineItem> Lines { get; } = new();

    /// <summary>كل سطور المسير زي ما نزلت من الداتابيز — البحث بيفلتر منها من غير رجوع للداتابيز.</summary>
    private readonly List<PayrollLineItem> _allLines = new();

    /// <summary>فلتر بحث في المسير بالاسم أو نوع الأجر.</summary>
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
        Lines.Clear();
        foreach (var line in _allLines)
        {
            if (term.Length == 0
                || line.Employee.Contains(term, StringComparison.OrdinalIgnoreCase)
                || line.WageType.Contains(term, StringComparison.OrdinalIgnoreCase))
                Lines.Add(line);
        }

        UpdateEmployeesScope();
    }

    /// <summary>
    /// نطاق الإجماليات مكتوب جنب عدد الموظفين: الكروت بتتجمع من كل سطور المسير، والجدول ممكن
    /// يكون مفلتر — إجمالي مالوش نطاق مكتوب بيضلّل حتى لو الرقم صح.
    /// </summary>
    /// <summary>النشط واللي على إجازة من سجل الموظفين — بيتحدثوا مع كل تحميل لمسير.</summary>
    private int _rosterActive;
    private int _rosterOnLeave;

    private void UpdateEmployeesScope()
    {
        var all = _allLines.Count.ToString("N0", CultureInfo.InvariantCulture);
        var roster = _rosterActive + _rosterOnLeave == 0
            ? string.Empty
            : $" · السجل: {_rosterActive.ToString("N0", CultureInfo.InvariantCulture)} نشط"
              + (_rosterOnLeave == 0
                  ? string.Empty
                  : $" + {_rosterOnLeave.ToString("N0", CultureInfo.InvariantCulture)} على إجازة")
              + $" = {(_rosterActive + _rosterOnLeave).ToString("N0", CultureInfo.InvariantCulture)}";

        EmployeesLabel = Lines.Count == _allLines.Count
            ? $"{all} موظف{roster}"
            : $"{all} موظف · المعروض: {Lines.Count.ToString("N0", CultureInfo.InvariantCulture)} — الإجماليات لكل المسير{roster}";
    }

    public ObservableCollection<PayrollBasisOption> Bases { get; } = new();
    public ObservableCollection<EmployeePick> Employees { get; } = new();
    public ObservableCollection<string> AdjustmentReasons { get; } = new()
    {
        "تأخير", "غياب بدون إذن", "خطأ طباعة", "إعادة تشغيل", "مجهود إضافي", "التزام بالجودة"
    };
    public ObservableCollection<string> PresetAmounts { get; } = new() { "25", "50", "100", "200" };

    [ObservableProperty] private string month = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>كومبو الشهر: اللي المستخدم بيشوفه عربي («يناير 2027»)، والقيمة ISO «yyyy-MM».</summary>
    public ObservableCollection<MonthOption> MonthChoices { get; } = new();

    [ObservableProperty] private MonthOption? selectedMonthChoice;

    partial void OnSelectedMonthChoiceChanged(MonthOption? value)
    {
        // القيمة اللي بتوصل للخدمة والمقارنات وأسماء الملفات هي الـISO نفسها — مفيش تمثيل تاني.
        if (value is not null) Month = value.Value;
    }

    partial void OnMonthChanged(string value)
    {
        var match = MonthChoices.FirstOrDefault(o => o.Value == value);
        if (match is null)
        {
            // شهر بره نافذة الكومبو (مسير قديم): بنضيفه عشان الكومبو يعرض اللي الكود شغال عليه.
            match = MonthOptions.FromIso(value);
            if (match is null) return;
            MonthChoices.Insert(0, match);
        }

        if (!ReferenceEquals(match, SelectedMonthChoice)) SelectedMonthChoice = match;
    }
    [ObservableProperty] private PayrollBasisOption? selectedBasis;
    [ObservableProperty] private string runStatus = "لا يوجد مسير";
    [ObservableProperty] private string totalNet = "0.00";
    [ObservableProperty] private string totalAbsence = "0.00";
    [ObservableProperty] private string totalCarried = "0.00";
    [ObservableProperty] private string employeesLabel = "0 موظف";

    /// <summary>
    /// موظفين شغالين (نشط أو إجازة) ومش موجودين في المسودة — بيتلفت نظر المحاسب ليهم،
    /// ومش بيتحسبوا أوتوماتيك: هو اللي يقرر يعمل مسير جديد ولا لأ.
    /// </summary>
    [ObservableProperty] private string notInRunWarning = string.Empty;
    [ObservableProperty] private bool hasNotInRunWarning;
    [ObservableProperty] private string totalBaseLabel = "0.00";
    [ObservableProperty] private string totalExtraLabel = "0.00";
    [ObservableProperty] private string totalDeductionLabel = "0.00";
    /// <summary>إجمالي الاستحقاقات = أساسي + إضافي (قبل أي خصم) — الطرف الأول في معادلة الكروت.</summary>
    [ObservableProperty] private string totalDuesLabel = "0.00";
    /// <summary>ضريبة كسب العمل + حصة العامل في التأمينات — الطرف اللي كان ناقص فالكروت ماكانتش بتتجمع.</summary>
    [ObservableProperty] private string totalTaxLabel = "0.00";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool canCompute = true;
    [ObservableProperty] private bool isLocked;
    [ObservableProperty] private string unlockReasonText = string.Empty;
    [ObservableProperty] private EmployeePick? adjustmentEmployee;
    [ObservableProperty] private string adjustmentReason = "مجهود إضافي";
    [ObservableProperty] private string adjustmentAmount = "50";
    [ObservableProperty] private bool isBonus = true;

    /// <summary>الاختيار التاني في زرار مكافأة/جزاء — عكس IsBonus.</summary>
    public bool IsPenalty
    {
        get => !IsBonus;
        set
        {
            if (!value) return;
            IsBonus = false;
            OnPropertyChanged(nameof(IsPenalty));
        }
    }

    partial void OnIsBonusChanged(bool value) => OnPropertyChanged(nameof(IsPenalty));


    private int? _runId;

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
        _allLines.Clear();
        Lines.Clear();
        await ApplySavedBasisAsync();
        var run = await _db.PayrollRuns.AsNoTracking()
            .Include(r => r.Lines)
            .OrderByDescending(r => r.Month)
            .FirstOrDefaultAsync();

        await LoadEmployeesAsync();

        if (run is null)
        {
            _runId = null;
            RunStatus = "لا يوجد مسير";
            CanCompute = true;
            IsLocked = false;
            TotalNet = "0.00";
            TotalAbsence = "0.00";
            TotalCarried = "0.00";
            TotalBaseLabel = "0.00";
            TotalExtraLabel = "0.00";
            TotalDeductionLabel = "0.00";
            TotalDuesLabel = "0.00";
            TotalTaxLabel = "0.00";
            EmployeesLabel = "0 موظف";
            NotInRunWarning = string.Empty;
            HasNotInRunWarning = false;
            return;
        }

        _runId = run.Id;
        Month = run.Month;
        IsLocked = run.Status == "locked" || run.LockedAt is not null;
        RunStatus = IsLocked ? "مقفول" : "مسودة";
        CanCompute = !IsLocked;

        var employees = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => (e.FullName, e.PayType));

        // عدد الموظفين لازم يتطابق مع سجل الموظفين: شاشة الحضور وملف الموظف بيعدّوا النشط،
        // والمسير بيعدّ سطوره — فالموظف اللي على إجازة كان بيفرق رقمه بين الشاشتين.
        // بنعدّ من السجل ونكتب التفصيل، بدل رقم واحد مبهم في كل شاشة.
        var roster = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && (e.Status == "active" || e.Status == "leave"))
            .Select(e => e.Status).ToListAsync();
        _rosterActive = roster.Count(status => status == "active");
        _rosterOnLeave = roster.Count(status => status == "leave");
        // أيام الغياب من نفس مصدر الخصم في المسير — مش عدّ تاني من سطور الحضور.
        var absenceByEmployee = await AbsenceDaysAsync(run);

        foreach (var line in run.Lines.OrderBy(l => l.Id))
        {
            employees.TryGetValue(line.EmployeeId, out var employee);
            absenceByEmployee.TryGetValue(line.EmployeeId, out var absentDays);
            var wageType = employee.PayType == "monthly" ? "شهري" : "بالقطعة";
            // المديونية المرحّلة = المستحقات − الخصومات − الصافي (لما الصافي يوصل صفر)
            var dues = line.BaseAmount + line.PieceworkAmount + line.BonusAmount + line.OvertimeAmount
                       + line.AllowanceAmount;
            // الضريبة والتأمينات و«بدون أجر» خصومات برضه — من غيرها كان العمود بيعرض
            // مديونية مرحّلة وهمية بمقدارهم بالظبط.
            var deductions = line.AbsenceDeduction + line.LoanDeduction + line.OtherDeductions
                             + line.UnpaidLeaveDeduction + line.IncomeTaxAmount + line.EmployeeInsuranceAmount;
            var carriedValue = Math.Max(0m, RoundingPolicy.Money(dues - deductions - line.NetPay));

            _allLines.Add(new PayrollLineItem(line.EmployeeId, employee.FullName ?? "—", wageType,
                line.BaseAmount + line.AllowanceAmount,
                line.PieceworkAmount + line.OvertimeAmount, line.BonusAmount,
                absentDays, line.AbsenceDeduction, line.LoanDeduction, line.OtherDeductions,
                line.UnpaidLeaveDays, line.UnpaidLeaveDeduction, line.IncomeTaxAmount, line.EmployeeInsuranceAmount,
                line.NetPay, carriedValue));
        }

        ApplySearchFilter();

        // الصافي بيتحسب في RecalculateTotals من نفس صفوف المسير اللي الجدول بيعرضها —
        // مصدر واحد للكارت وللفوتر، ومفيش رقمين لنفس المرتب على نفس الشاشة.
        TotalAbsence = Money(run.Lines.Sum(l => l.AbsenceDeduction));
        TotalCarried = "0.00";
        UpdateEmployeesScope();
        RecalculateTotals();
        await LoadNotInRunWarningAsync(run);

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    /// <summary>
    /// اللي على المسير ومش في المسودة: بيتكتب بالاسم وتاريخ التعيين — مش بيتحسب، ومش بيتنسى.
    /// </summary>
    private async Task LoadNotInRunWarningAsync(PayrollRun run)
    {
        var missing = await _payroll.EmployeesNotInRunAsync(run.Id);

        HasNotInRunWarning = missing.Count > 0;
        NotInRunWarning = HasNotInRunWarning
            ? string.Join(" · ", missing.Select(m =>
                $"موظف مش في المسير: {m.Name} — اتعيّن " +
                m.HireDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)))
            : string.Empty;
    }

    /// <summary>إجمالي الأساسي والإضافي والخصم والصافي — بيتحدّث مع أي تعديل على المسير.</summary>
    private void RecalculateTotals()
    {
        TotalBaseLabel = Money(_allLines.Sum(l => l.BaseValue));
        TotalExtraLabel = Money(_allLines.Sum(l => l.ExtraValue));
        // المعادلة اللي الشاشة بتوعد بيها: الاستحقاقات − الخصومات = الصافي.
        TotalDuesLabel = Money(_allLines.Sum(l => l.BaseValue + l.ExtraValue));
        TotalDeductionLabel = Money(_allLines.Sum(l => l.DeductionValue));
        TotalTaxLabel = Money(_allLines.Sum(l => l.TaxValue + l.InsuranceValue));
        TotalNet = Money(_allLines.Sum(l => l.NetValue));
    }

    private bool _basisLoaded;

    /// <summary>
    /// أساس خصم الغياب الافتراضي في الشاشة = اللي المستخدم حافظه في الإعدادات
    /// (HR.AbsenceDeductionBasis)، مش Bases[1] على العميان. بيتقرا مرة واحدة عند أول فتح،
    /// فاختيار المستخدم في الشاشة بعده بيفضل زي ما هو.
    /// </summary>
    private async Task ApplySavedBasisAsync()
    {
        if (_basisLoaded) return;
        _basisLoaded = true;

        var stored = await _settings.GetAsync(AdminSettingKeys.AbsenceDeductionBasis);
        var key = PayrollService.NormalizeAbsenceBasis(stored);
        if (key is null) return;

        var match = Bases.FirstOrDefault(b => b.Key == key);
        if (match is not null) SelectedBasis = match;
    }

    /// <summary>
    /// أيام الغياب لكل موظف من `PayrollService.DayCountsAsync` — نفس الأيام اللي الخصم اتحسب عليها،
    /// فعمود «غياب» بقى يفسّر مبلغ الخصم اللي جنبه بدل ما يعرض رقم أصغر منه.
    /// </summary>
    private async Task<Dictionary<int, int>> AbsenceDaysAsync(PayrollRun run)
    {
        var counts = await _payroll.DayCountsAsync(run.Id);
        return counts.ToDictionary(x => x.Key, x => x.Value.Absent);
    }

    private async Task LoadEmployeesAsync()
    {
        if (Employees.Count > 0) return;
        foreach (var employee in await _db.Employees.AsNoTracking()
                     .Where(e => !e.IsDeleted && e.Status == "active")
                     .OrderBy(e => e.FullName).ToListAsync())
        {
            Employees.Add(new EmployeePick(employee.Id, employee.FullName));
        }

        AdjustmentEmployee ??= Employees.FirstOrDefault();
    }

    [RelayCommand]
    private async Task ComputeAsync()
    {
        HasMessage = false;
        if (IsLocked)
        {
            Message = "الشهر مقفول — مش ممكن إعادة الاحتساب قبل فتحه.";
            HasMessage = true;
            return;
        }

        var result = await _payroll.ComputeAsync(Month, SelectedBasis?.Key ?? PayrollPolicy.Default);
        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر احتساب المسير.";
            HasMessage = true;
            return;
        }

        Message = $"اتحسب مسير {ArFormat.Isolate(Month)} لـ{result.Value!.Employees} موظف بصافي {Money(result.Value.TotalNet)}.";
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task LockAsync()
    {
        HasMessage = false;
        var run = await _db.PayrollRuns.OrderByDescending(r => r.Month).FirstOrDefaultAsync();
        if (run is null)
        {
            Message = "مفيش مسير مقفول.";
            HasMessage = true;
            return;
        }

        var result = await _payroll.LockAsync(run.Id);
        Message = result.IsFailure ? result.Error?.Message ?? "تعذّر القفل." : "اتقفل المسير.";
        HasMessage = true;
        await LoadAsync();
    }

    /// <summary>فتح شهر مقفول: بصلاحية خاصة + سبب مكتوب بيتسجل باسم المستخدم ووقته.</summary>
    [RelayCommand]
    private async Task UnlockAsync()
    {
        HasMessage = false;
        if (!IsLocked || _runId is null)
        {
            Message = "المسير مش مقفول.";
            HasMessage = true;
            return;
        }

        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
        {
            Message = "فتح شهر مقفول محتاج صلاحية تعديل على المسير.";
            HasMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(UnlockReasonText))
        {
            Message = "اكتب سبب فتح الشهر — بيتسجل في سجل التغييرات.";
            HasMessage = true;
            return;
        }

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "قفل شهر المسير",
            $"{ArFormat.Isolate(Month)} هيرجع مسودة وتقدر تعدّله — السبب: {UnlockReasonText.Trim()}", "افتح الشهر");
        if (!confirmed) return;

        var run = await _db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == _runId);
        if (run is null) return;

        run.Status = "draft";
        run.LockedAt = null;
        await _db.SaveChangesAsync();
        await _audit.WriteAsync("payroll.unlock", "PayrollRun", run.Id.ToString(CultureInfo.InvariantCulture),
            "locked", "draft", UnlockReasonText.Trim());

        Message = $"اتفتح شهر {ArFormat.Isolate(Month)} — السبب: {UnlockReasonText.Trim()}.";
        HasMessage = true;
        UnlockReasonText = string.Empty;
        await LoadAsync();
    }

    /// <summary>مكافأة أو جزاء بضغطتين: سبب من قائمة + مبلغ جاهز.</summary>
    [RelayCommand]
    private async Task SaveAdjustmentAsync()
    {
        HasMessage = false;
        if (IsLocked)
        {
            Message = "الشهر مقفول — افتحه الأول قبل أي مكافأة أو جزاء.";
            HasMessage = true;
            return;
        }

        if (AdjustmentEmployee is null)
        {
            Message = "اختار الموظف.";
            HasMessage = true;
            return;
        }

        if ((string.IsNullOrWhiteSpace(AdjustmentAmount) || !AllamErp.Shared.ArabicInput.TryNumber(AdjustmentAmount, out var amount))
            || amount <= 0m)
        {
            Message = "المبلغ لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        _db.EmployeeAdjustments.Add(new EmployeeAdjustment
        {
            EmployeeId = AdjustmentEmployee.Id,
            Kind = IsBonus ? "bonus" : "penalty",
            Amount = amount,
            Reason = string.IsNullOrWhiteSpace(AdjustmentReason) ? (IsBonus ? "مكافأة" : "جزاء") : AdjustmentReason,
            EffectiveDate = DateOnly.FromDateTime(DateTime.Today),
            Status = "pending",
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        Message = $"اتسجلت {(IsBonus ? "مكافأة" : "جزاء")} {Money(amount)} لـ{AdjustmentEmployee.Name} — {AdjustmentReason}.";
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private void PickAmount(string? amount)
    {
        if (!string.IsNullOrWhiteSpace(amount)) AdjustmentAmount = amount;
    }

    [RelayCommand]
    private void OpenDues(PayrollLineItem? line)
    {
        if (line is null) return;
        AllamErp.Wpf.Navigation.ShellNavigation.Show(line.HasLoan ? "Loans" : "Adjustments");
    }

    /// <summary>كشف راتب الموظف على الورق المعتمد (AllamPaperV2) — بيتولد PDF وبيتفتح للمعاينة.</summary>
    [RelayCommand]
    private async Task OpenPayslipAsync(PayrollLineItem? line) => await PayslipAsync(line, print: false);

    /// <summary>طباعة كشف الموظف على الورق المعتمد — PDF بيتبعت لطابعة الجهاز.</summary>
    [RelayCommand]
    private async Task PrintPayslipAsync(PayrollLineItem? line) => await PayslipAsync(line, print: true);

    private async Task PayslipAsync(PayrollLineItem? line, bool print)
    {
        if (line is null) return;
        if (_runId is not { } runId)
        {
            Message = "مفيش مسير مفتوح — اعمل تحديث الأول.";
            HasMessage = true;
            return;
        }

        var built = await _print.SavePayslipAsync(runId, line.EmployeeId);
        if (built.IsFailure)
        {
            Message = built.Error?.Message ?? "تعذّر تجهيز كشف الراتب.";
            HasMessage = true;
            return;
        }

        var problem = print
            ? Services.PayrollPrintService.Print(built.Value!)
            : Services.PrintService.Open(built.Value!);
        Message = problem is null
            ? $"كشف {line.Employee}: {built.Value}"
            : $"اتحفظ الكشف في {built.Value} — تعذّر فتحه: {problem}";
        HasMessage = true;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}

public sealed record EmployeePick(int Id, string Name);
