using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

/// <summary>نوع تقرير في شاشة التقارير المحاسبية.</summary>
public sealed record StatementReportOption(string Key, string Title) { public override string ToString() => Title; }

/// <summary>سطر ميزان المراجعة كما يظهر على الشاشة: افتتاحي وحركة وختامي مدين/دائن.</summary>
public sealed class TrialBalanceRowItem
{
    public TrialBalanceRowItem(TrialBalanceLine line)
    {
        Code = line.Code;
        Name = line.Name;
        OpeningDebit = MoneyFormat.OrDash(line.OpeningDebit);
        OpeningCredit = MoneyFormat.OrDash(line.OpeningCredit);
        Debit = MoneyFormat.OrDash(line.Debit);
        Credit = MoneyFormat.OrDash(line.Credit);
        ClosingDebit = MoneyFormat.OrDash(line.ClosingDebit);
        ClosingCredit = MoneyFormat.OrDash(line.ClosingCredit);
    }

    public string Code { get; }
    public string Name { get; }
    public string OpeningDebit { get; }
    public string OpeningCredit { get; }
    public string Debit { get; }
    public string Credit { get; }
    public string ClosingDebit { get; }
    public string ClosingCredit { get; }
}

/// <summary>سطر دفتر الأستاذ: القيد وتاريخه والحركة والرصيد بعد السطر.</summary>
public sealed class LedgerRowItem
{
    public LedgerRowItem(LedgerLine line)
    {
        Date = line.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Number = line.EntryNumber;
        Description = string.IsNullOrWhiteSpace(line.Description) ? "—" : line.Description!;
        Debit = MoneyFormat.OrDash(line.Debit);
        Credit = MoneyFormat.OrDash(line.Credit);
        Running = MoneyFormat.Amount(line.Running);
    }

    public string Date { get; }
    public string Number { get; }
    public string Description { get; }
    public string Debit { get; }
    public string Credit { get; }
    public string Running { get; }
}

/// <summary>
/// سطر في قائمة مالية (قائمة دخل أو ميزانية): بند عادي، عنوان قسم، إجمالي قسم، أو الإجمالي النهائي.
/// </summary>
public sealed class FinancialStatementRowItem
{
    public const string LineTone = "line";
    public const string HeadingTone = "heading";
    public const string TotalTone = "total";
    public const string GrandTone = "grand";

    public FinancialStatementRowItem(string name, decimal amount, string tone = LineTone)
    {
        Name = name;
        Amount = MoneyFormat.Amount(amount);
        Tone = tone;
    }

    /// <summary>سطر عنوان قسم من غير مبلغ.</summary>
    public FinancialStatementRowItem(string name) : this(name, 0m, HeadingTone)
    {
        Amount = string.Empty;
    }

    public string Name { get; }
    public string Amount { get; private set; }
    public string Tone { get; }
    public bool IsHeading => Tone == HeadingTone;
}

/// <summary>شهر في تقرير ضريبة القيمة المضافة: المستندات مقابل الدفاتر والفرق.</summary>
public sealed class VatMonthRowItem
{
    public VatMonthRowItem(string monthName, MonthlyVatRow row)
    {
        Month = monthName;
        Sales = MoneyFormat.Amount(row.Sales);
        Purchases = MoneyFormat.Amount(row.Purchases);
        DeclaredOutput = MoneyFormat.Amount(row.InvoiceOutputVat);
        DeclaredInput = MoneyFormat.Amount(row.BillInputVat);
        DeclaredNet = MoneyFormat.Amount(row.DeclaredVat);
        LedgerOutput = MoneyFormat.Amount(row.LedgerOutputVat);
        LedgerInput = MoneyFormat.Amount(row.LedgerInputVat);
        LedgerNet = MoneyFormat.Amount(row.LedgerVat);
        Difference = MoneyFormat.Amount(row.Difference);
        HasDifference = row.Difference != 0m;
    }

    public string Month { get; }
    public string Sales { get; }
    public string Purchases { get; }
    public string DeclaredOutput { get; }
    public string DeclaredInput { get; }
    public string DeclaredNet { get; }
    public string LedgerOutput { get; }
    public string LedgerInput { get; }
    public string LedgerNet { get; }
    public string Difference { get; }
    public bool HasDifference { get; }
}

/// <summary>
/// شاشة التقارير المحاسبية: دفتر الأستاذ، ميزان المراجعة، قائمة الدخل، الميزانية العمومية،
/// أعمار الديون (عملاء وموردين)، وتقرير ضريبة القيمة المضافة الشهري — كلهم على شاشة واحدة
/// بنفس شريط الفترة والتصدير (PDF وإكسل) والطباعة.
/// </summary>
public sealed partial class AccountingStatementsViewModel : ReportPageViewModel
{
    private static readonly string[] MonthNames =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    private readonly FinancialReportsService _reports;

    private TrialBalance? _trial;
    private LedgerStatement? _ledger;
    private IncomeStatementResult? _income;
    private BalanceSheetStatement? _balance;
    private AgingResult? _aging;
    private AnnualTaxReview? _vat;

    // نفس الـDbContext بيستخدمه التحميل كله، فمش مسموح بتحميلين في نفس اللحظة.
    private bool _loading;
    private bool _applying;

    public AccountingStatementsViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings,
        FinancialReportsService reports)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _reports = reports;
        var today = clock.Today;
        VatYear = today.Year;
        for (var year = today.Year; year >= today.Year - 4; year--) VatYears.Add(year);
    }

    public IReadOnlyList<StatementReportOption> ReportTypes { get; } = new[]
    {
        new StatementReportOption("trial", "ميزان المراجعة"),
        new StatementReportOption("ledger", "دفتر الأستاذ"),
        new StatementReportOption("income", "قائمة الدخل (أرباح وخسائر)"),
        new StatementReportOption("balance", "الميزانية العمومية"),
        new StatementReportOption("aging", "أعمار الديون"),
        new StatementReportOption("vat", "ضريبة القيمة المضافة الشهرية")
    };

    public ObservableCollection<LedgerAccountOption> Accounts { get; } = new();
    public ObservableCollection<int> VatYears { get; } = new();

    public ObservableCollection<TrialBalanceRowItem> TrialRows { get; } = new();
    public ObservableCollection<LedgerRowItem> LedgerRows { get; } = new();
    public ObservableCollection<FinancialStatementRowItem> IncomeRows { get; } = new();
    public ObservableCollection<FinancialStatementRowItem> BalanceAssets { get; } = new();
    public ObservableCollection<FinancialStatementRowItem> BalanceLiabilities { get; } = new();
    public ObservableCollection<FinancialStatementRowItem> BalanceEquity { get; } = new();
    public ObservableCollection<AgingRowItem> AgingRows { get; } = new();
    public ObservableCollection<VatMonthRowItem> VatRows { get; } = new();

    [ObservableProperty] private StatementReportOption? selectedReport;
    [ObservableProperty] private LedgerAccountOption? selectedAccount;
    [ObservableProperty] private int vatYear;

    [ObservableProperty] private bool isTrialReport;
    [ObservableProperty] private bool isLedgerReport;
    [ObservableProperty] private bool isIncomeReport;
    [ObservableProperty] private bool isBalanceReport;
    [ObservableProperty] private bool isAgingReport;
    [ObservableProperty] private bool isVatReport;

    // ميزان المراجعة
    [ObservableProperty] private string trialState = "—";
    [ObservableProperty] private bool trialBalanced;
    [ObservableProperty] private string trialOpeningDebitTotal = "—";
    [ObservableProperty] private string trialOpeningCreditTotal = "—";
    [ObservableProperty] private string trialDebitTotal = "—";
    [ObservableProperty] private string trialCreditTotal = "—";
    [ObservableProperty] private string trialClosingDebitTotal = "—";
    [ObservableProperty] private string trialClosingCreditTotal = "—";

    // دفتر الأستاذ
    [ObservableProperty] private string ledgerAccountLabel = "—";
    [ObservableProperty] private string ledgerOpening = "—";
    [ObservableProperty] private string ledgerOpeningSide = "—";
    [ObservableProperty] private string ledgerDebitTotal = "—";
    [ObservableProperty] private string ledgerCreditTotal = "—";
    [ObservableProperty] private string ledgerClosing = "—";
    [ObservableProperty] private string ledgerDirection = "—";

    // قائمة الدخل والميزانية
    [ObservableProperty] private string incomeState = "—";
    [ObservableProperty] private string balanceState = "—";
    [ObservableProperty] private bool balanceIsBalanced;

    // أعمار الديون
    [ObservableProperty] private bool agingSuppliers;
    [ObservableProperty] private string agingTotal = "—";
    [ObservableProperty] private string agingCurrent = "—";
    [ObservableProperty] private string agingDays30 = "—";
    [ObservableProperty] private string agingDays60 = "—";
    [ObservableProperty] private string agingDays90 = "—";
    [ObservableProperty] private string agingOver90 = "—";

    // الضريبة
    [ObservableProperty] private string vatState = "—";
    [ObservableProperty] private string vatOutputTotal = "—";
    [ObservableProperty] private string vatInputTotal = "—";
    [ObservableProperty] private string vatNetTotal = "—";
    [ObservableProperty] private string vatDifferenceTotal = "—";

    /// <summary>نص الفترة اللي بيتطبع في ترويسة التقرير.</summary>
    public string PeriodLabelText => PeriodLabel;

    public override string ReportKey => "accounting-" + (SelectedReport?.Key ?? "trial");

    public override string ReportTitle => SelectedReport?.Title ?? "التقارير المحاسبية";

    partial void OnSelectedReportChanged(StatementReportOption? value)
    {
        ApplyType(value?.Key ?? "trial");
        if (_applying) return;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    partial void OnSelectedAccountChanged(LedgerAccountOption? value)
    {
        if (_applying || !IsLedgerReport) return;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    partial void OnVatYearChanged(int value)
    {
        if (_applying || !IsVatReport) return;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    private void ApplyType(string key)
    {
        IsTrialReport = key == "trial";
        IsLedgerReport = key == "ledger";
        IsIncomeReport = key == "income";
        IsBalanceReport = key == "balance";
        IsAgingReport = key == "aging";
        IsVatReport = key == "vat";
    }

    /// <summary>تبديل العملاء والموردين في تقرير أعمار الديون.</summary>
    [RelayCommand]
    private async Task SwitchAgingKindAsync(string? kind)
    {
        AgingSuppliers = kind == "supplier";
        await LoadAsync();
    }

    public override async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            _applying = true;
            try
            {
                SelectedReport ??= ReportTypes[0];
                ApplyType(SelectedReport.Key);
                if (Accounts.Count == 0) await FillAccountsAsync();
            }
            finally
            {
                _applying = false;
            }

            IsLoading = true;
            switch (SelectedReport.Key)
            {
                case "ledger":
                    await LoadLedgerAsync();
                    break;
                case "income":
                    await LoadIncomeAsync();
                    break;
                case "balance":
                    await LoadBalanceAsync();
                    break;
                case "aging":
                    await LoadAgingAsync();
                    break;
                case "vat":
                    await LoadVatAsync();
                    break;
                default:
                    await LoadTrialAsync();
                    break;
            }

            MarkUpdated();
            OnPropertyChanged(nameof(PeriodLabelText));
            SetStatus(string.Empty);
        }
        catch (Exception ex)
        {
            SetStatus($"التقرير ماقدرش يتحمّل: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
        finally
        {
            IsLoading = false;
            _loading = false;
        }
    }

    private async Task FillAccountsAsync()
    {
        var accounts = await _reports.LedgerAccountsAsync();
        Accounts.Clear();
        foreach (var account in accounts) Accounts.Add(account);
        SelectedAccount ??= Accounts.FirstOrDefault();
    }

    private async Task LoadTrialAsync()
    {
        _trial = await _reports.TrialBalanceAsync(From, To);

        TrialRows.Clear();
        foreach (var line in _trial.Lines) TrialRows.Add(new TrialBalanceRowItem(line));

        TrialOpeningDebitTotal = MoneyFormat.Amount(_trial.Totals.OpeningDebit);
        TrialOpeningCreditTotal = MoneyFormat.Amount(_trial.Totals.OpeningCredit);
        TrialDebitTotal = MoneyFormat.Amount(_trial.Totals.Debit);
        TrialCreditTotal = MoneyFormat.Amount(_trial.Totals.Credit);
        TrialClosingDebitTotal = MoneyFormat.Amount(_trial.Totals.ClosingDebit);
        TrialClosingCreditTotal = MoneyFormat.Amount(_trial.Totals.ClosingCredit);
        TrialBalanced = _trial.Totals.IsBalanced;
        TrialState = _trial.Totals.IsBalanced
            ? "الميزان متوازن — مدين = دائن"
            : $"الميزان مش متوازن، الفرق {MoneyFormat.Amount(_trial.Totals.Difference)} — راجع القيود";
    }

    private async Task LoadLedgerAsync()
    {
        if (SelectedAccount is null)
        {
            LedgerRows.Clear();
            LedgerAccountLabel = "مفيش حسابات مسجّلة";
            return;
        }

        _ledger = await _reports.LedgerAsync(SelectedAccount.Id, From, To);

        LedgerRows.Clear();
        foreach (var line in _ledger.Lines) LedgerRows.Add(new LedgerRowItem(line));

        LedgerAccountLabel = $"{_ledger.AccountCode} — {_ledger.AccountName}";
        LedgerOpening = MoneyFormat.Amount(_ledger.Opening);
        LedgerOpeningSide = _ledger.OpeningDebit > 0m ? "مدين" : _ledger.OpeningCredit > 0m ? "دائن" : "صفر";
        LedgerDebitTotal = MoneyFormat.Amount(_ledger.TotalDebit);
        LedgerCreditTotal = MoneyFormat.Amount(_ledger.TotalCredit);
        LedgerClosing = MoneyFormat.Amount(_ledger.Closing);
        LedgerDirection = _ledger.Direction;
    }

    private async Task LoadIncomeAsync()
    {
        _income = await _reports.IncomeStatementAsync(From, To);

        IncomeRows.Clear();
        AddSection(IncomeRows, _income.Revenue);
        AddSection(IncomeRows, _income.CostOfSales);
        IncomeRows.Add(new FinancialStatementRowItem("إجمالي الربح", _income.GrossProfit, FinancialStatementRowItem.TotalTone));
        AddSection(IncomeRows, _income.Expenses);
        IncomeRows.Add(new FinancialStatementRowItem("صافي الربح (الخسارة)", _income.NetProfit, FinancialStatementRowItem.GrandTone));

        IncomeState = _income.RevenueTotal == 0m && _income.ExpensesTotal == 0m
            ? "مفيش حركة إيراد أو مصروف في الفترة"
            : $"إيراد {MoneyFormat.Amount(_income.RevenueTotal)} · مصروفات {MoneyFormat.Amount(_income.CostOfSalesTotal + _income.ExpensesTotal)} · صافي {MoneyFormat.Amount(_income.NetProfit)}";
    }

    private static void AddSection(ICollection<FinancialStatementRowItem> target, StatementSection section)
    {
        target.Add(new FinancialStatementRowItem(section.Title));
        foreach (var line in section.Lines) target.Add(new FinancialStatementRowItem($"{line.Code} — {line.Name}", line.Amount));
        if (section.Lines.Count == 0) target.Add(new FinancialStatementRowItem("لا توجد حركة في الفترة"));
        target.Add(new FinancialStatementRowItem($"إجمالي {section.Title}", section.Total, FinancialStatementRowItem.TotalTone));
    }

    private async Task LoadBalanceAsync()
    {
        _balance = await _reports.BalanceSheetAsync(To);

        Fill(BalanceAssets, _balance.Assets, "إجمالي الأصول");
        Fill(BalanceLiabilities, _balance.Liabilities, "إجمالي الخصوم");

        BalanceEquity.Clear();
        foreach (var line in _balance.Equity.Lines)
            BalanceEquity.Add(new FinancialStatementRowItem($"{line.Code} — {line.Name}", line.Amount));
        BalanceEquity.Add(new FinancialStatementRowItem("نتيجة النشاط غير المقفلة", _balance.NetProfit));
        BalanceEquity.Add(new FinancialStatementRowItem("إجمالي حقوق الملكية", _balance.Equity.Total, FinancialStatementRowItem.TotalTone));

        BalanceIsBalanced = _balance.IsBalanced;
        BalanceState = _balance.IsBalanced
            ? $"الأصول {MoneyFormat.Amount(_balance.TotalAssets)} = الخصوم + حقوق الملكية {MoneyFormat.Amount(_balance.TotalLiabilitiesAndEquity)}"
            : $"الميزانية مش متساوية: أصول {MoneyFormat.Amount(_balance.TotalAssets)} مقابل {MoneyFormat.Amount(_balance.TotalLiabilitiesAndEquity)} — راجع القيود";
    }

    private static void Fill(ICollection<FinancialStatementRowItem> target, StatementSection section, string totalTitle)
    {
        target.Clear();
        foreach (var line in section.Lines) target.Add(new FinancialStatementRowItem($"{line.Code} — {line.Name}", line.Amount));
        if (section.Lines.Count == 0) target.Add(new FinancialStatementRowItem("مفيش أرصدة في التاريخ ده", 0m));
        target.Add(new FinancialStatementRowItem(totalTitle, section.Total, FinancialStatementRowItem.TotalTone));
    }

    private async Task LoadAgingAsync()
    {
        _aging = await _reports.AgingAsync(AgingSuppliers ? "supplier" : "customer", To);

        AgingRows.Clear();
        foreach (var row in _aging.Rows) AgingRows.Add(new AgingRowItem(row));

        AgingTotal = MoneyFormat.Amount(_aging.Total.Total);
        AgingCurrent = MoneyFormat.Amount(_aging.Total.Current);
        AgingDays30 = MoneyFormat.Amount(_aging.Total.Days1To30);
        AgingDays60 = MoneyFormat.Amount(_aging.Total.Days31To60);
        AgingDays90 = MoneyFormat.Amount(_aging.Total.Days61To90);
        AgingOver90 = MoneyFormat.Amount(_aging.Total.Over90);
    }

    private async Task LoadVatAsync()
    {
        _vat = await _reports.MonthlyVatAsync(VatYear);

        VatRows.Clear();
        foreach (var month in _vat.Months)
            VatRows.Add(new VatMonthRowItem(MonthNames[Math.Clamp(month.Month, 1, 12) - 1], month));

        VatOutputTotal = MoneyFormat.Amount(_vat.LedgerOutputVat);
        VatInputTotal = MoneyFormat.Amount(_vat.LedgerInputVat);
        VatNetTotal = MoneyFormat.Amount(_vat.LedgerVat);
        VatDifferenceTotal = MoneyFormat.Amount(_vat.Difference);
        VatState = _vat.IsClean
            ? $"سنة {VatYear}: كل شهور السنة مطابقة بين المستندات والدفاتر"
            : $"سنة {VatYear}: فرق {MoneyFormat.Amount(_vat.Difference)} بين المستندات والدفاتر في {_vat.Months.Count(m => m.Difference != 0m)} شهر";
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        switch (SelectedReport?.Key)
        {
            case "ledger" when _ledger is not null:
                return new[]
                {
                    new ExportSection(
                        string.IsNullOrWhiteSpace(LedgerDirection)
                            ? $"دفتر الأستاذ — {_ledger.AccountCode} {_ledger.AccountName}"
                            : $"دفتر الأستاذ — {_ledger.AccountCode} {_ledger.AccountName} — الرصيد {LedgerDirection}",
                        new[]
                        {
                            new ExportColumn("التاريخ", 1f), new ExportColumn("القيد", 1.3f),
                            new ExportColumn("البيان", 3f), new ExportColumn("مدين", 1.2f, true),
                            new ExportColumn("دائن", 1.2f, true), new ExportColumn("الرصيد", 1.3f, true)
                        },
                        LedgerRows.Select(r => (IReadOnlyList<string>)new[]
                        {
                            r.Date, r.Number, r.Description, r.Debit, r.Credit, r.Running
                        }).ToList(),
                        // صف الإجماليات تحت أعمدته: مدين تحت مدين، دائن تحت دائن، والرصيد الختامي تحت الرصيد.
                        new[]
                        {
                            string.Empty, string.Empty, $"رصيد افتتاحي {LedgerOpening} ({LedgerOpeningSide})",
                            LedgerDebitTotal, LedgerCreditTotal, LedgerClosing
                        })
                };
            case "income" when _income is not null:
                return new[]
                {
                    Section(_income.Revenue), Section(_income.CostOfSales), Section(_income.Expenses)
                }.Select((section, index) => index == 2
                        ? section with
                        {
                            Summary = new[]
                            {
                                $"إجمالي الربح {MoneyFormat.Amount(_income.GrossProfit)}",
                                $"صافي الربح (الخسارة) {MoneyFormat.Amount(_income.NetProfit)}"
                            }
                        }
                        : section)
                    .ToList();
            case "balance" when _balance is not null:
                return new[]
                {
                    MoneySection(_balance.Assets),
                    MoneySection(_balance.Liabilities),
                    MoneySection(_balance.Equity) with
                    {
                        Summary = new[]
                        {
                            $"نتيجة النشاط غير المقفلة {MoneyFormat.Amount(_balance.NetProfit)}",
                            $"إجمالي حقوق الملكية {MoneyFormat.Amount(_balance.Equity.Total)}",
                            $"الأصول {MoneyFormat.Amount(_balance.TotalAssets)} · الخصوم + حقوق الملكية {MoneyFormat.Amount(_balance.TotalLiabilitiesAndEquity)}",
                            BalanceIsBalanced ? "الميزانية متساوية" : "الميزانية مش متساوية — راجع القيود"
                        }
                    }
                };
            case "aging" when _aging is not null:
                return new[]
                {
                    new ExportSection(
                        $"{(AgingSuppliers ? "أعمار ديون الموردين" : "أعمار ديون العملاء")} — في تاريخ {To:dd/MM/yyyy}",
                        new[]
                        {
                            new ExportColumn("الكود", 0.9f), new ExportColumn("الاسم", 2f),
                            new ExportColumn("الهاتف", 1.2f), new ExportColumn("الرصيد", 1.2f, true),
                            new ExportColumn("حالي", 1.1f, true), new ExportColumn("1-30", 1.1f, true),
                            new ExportColumn("31-60", 1.1f, true), new ExportColumn("61-90", 1.1f, true),
                            new ExportColumn("+90", 1.1f, true), new ExportColumn("أقدم يوم", 0.9f, true)
                        },
                        AgingRows.Select(r => (IReadOnlyList<string>)new[]
                        {
                            r.Code, r.Name, r.Phone, r.BalanceLabel, r.CurrentLabel, r.Days30Label,
                            r.Days60Label, r.Days90Label, r.Over90Label, r.OldestLabel
                        }).ToList(),
                        // صف الإجماليات: الإجمالي تحت «الرصيد»، وكل خانة تحت عمودها.
                        new[]
                        {
                            string.Empty, "الإجمالي", string.Empty, AgingTotal,
                            AgingCurrent, AgingDays30, AgingDays60, AgingDays90, AgingOver90, string.Empty
                        })
                };
            case "vat" when _vat is not null:
                return new[]
                {
                    new ExportSection(
                        string.IsNullOrWhiteSpace(VatState)
                            ? $"ضريبة القيمة المضافة {VatYear}"
                            : $"ضريبة القيمة المضافة {VatYear} — {VatState}",
                        new[]
                        {
                            new ExportColumn("الشهر", 1f), new ExportColumn("المبيعات", 1.3f, true),
                            new ExportColumn("المشتريات", 1.3f, true), new ExportColumn("ضريبة المخرجات (مستندات)", 1.4f, true),
                            new ExportColumn("ضريبة المدخلات (مستندات)", 1.4f, true), new ExportColumn("صافي الإقرار", 1.3f, true),
                            new ExportColumn("مخرجات الدفاتر", 1.4f, true), new ExportColumn("مدخلات الدفاتر", 1.4f, true),
                            new ExportColumn("صافي الدفاتر", 1.3f, true), new ExportColumn("الفرق", 1.1f, true)
                        },
                        VatRows.Select(r => (IReadOnlyList<string>)new[]
                        {
                            r.Month, r.Sales, r.Purchases, r.DeclaredOutput, r.DeclaredInput, r.DeclaredNet,
                            r.LedgerOutput, r.LedgerInput, r.LedgerNet, r.Difference
                        }).ToList(),
                        // صف الإجماليات تحت أعمدته الأربعة الأخيرة (الدفاتر والصافي والفرق).
                        new[]
                        {
                            string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
                            VatOutputTotal, VatInputTotal, VatNetTotal, VatDifferenceTotal
                        })
                };
            default:
                return _trial is null
                    ? Array.Empty<ExportSection>()
                    : new[]
                    {
                        new ExportSection("ميزان المراجعة",
                            new[]
                            {
                                new ExportColumn("الكود", 0.8f), new ExportColumn("الحساب", 2.2f),
                                new ExportColumn("افتتاحي مدين", 1.2f, true), new ExportColumn("افتتاحي دائن", 1.2f, true),
                                new ExportColumn("حركة مدين", 1.2f, true), new ExportColumn("حركة دائن", 1.2f, true),
                                new ExportColumn("رصيد مدين", 1.2f, true), new ExportColumn("رصيد دائن", 1.2f, true)
                            },
                            TrialRows.Select(r => (IReadOnlyList<string>)new[]
                            {
                                r.Code, r.Name, r.OpeningDebit, r.OpeningCredit, r.Debit, r.Credit,
                                r.ClosingDebit, r.ClosingCredit
                            }).ToList(),
                            // صف الإجماليات تحت أعمدته الستة، والحالة في عمود الاسم.
                            new[]
                            {
                                string.Empty, TrialState,
                                TrialOpeningDebitTotal, TrialOpeningCreditTotal, TrialDebitTotal, TrialCreditTotal,
                                TrialClosingDebitTotal, TrialClosingCreditTotal
                            })
                    };
        }
    }

    private static ExportSection Section(StatementSection section) =>
        new(section.Title,
            new[] { new ExportColumn("البند", 3f), new ExportColumn("المبلغ", 1.4f, true) },
            section.Lines
                .Select(line => (IReadOnlyList<string>)new[]
                {
                    $"{line.Code} — {line.Name}", MoneyFormat.Amount(line.Amount)
                })
                .ToList(),
            new[] { $"إجمالي {section.Title} {MoneyFormat.Amount(section.Total)}" });

    private static ExportSection MoneySection(StatementSection section) =>
        new(section.Title,
            new[] { new ExportColumn("البند", 3f), new ExportColumn("المبلغ", 1.4f, true) },
            section.Lines
                .Select(line => (IReadOnlyList<string>)new[]
                {
                    $"{line.Code} — {line.Name}", MoneyFormat.Amount(line.Amount)
                })
                .ToList(),
            new[] { $"إجمالي {section.Title} {MoneyFormat.Amount(section.Total)}" });
}
