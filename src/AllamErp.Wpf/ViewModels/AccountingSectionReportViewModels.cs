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

public sealed class LedgerLineItem
{
    public LedgerLineItem(LedgerLine row)
    {
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Number = row.EntryNumber;
        Description = string.IsNullOrWhiteSpace(row.Description) ? "—" : row.Description!;
        Debit = row.Debit == 0m ? "—" : MoneyFormat.Amount(row.Debit);
        Credit = row.Credit == 0m ? "—" : MoneyFormat.Amount(row.Credit);
        Running = MoneyFormat.Amount(row.Running);
        IsNegative = row.Running < 0m;
    }

    public string Date { get; }
    public string Number { get; }
    public string Description { get; }
    public string Debit { get; }
    public string Credit { get; }
    public string Running { get; }
    public bool IsNegative { get; }
}

/// <summary>دفتر الأستاذ: حساب واحد في فترة، برصيد افتتاحي وحركة ورصيد جاري، وتصدير بنفس هوية التقارير.</summary>
public sealed partial class GeneralLedgerViewModel : ReportPageViewModel
{
    private readonly AccountingSectionService _section;

    public GeneralLedgerViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings,
        AccountingService accounting, JournalPostingService posting, IAuditWriter audit)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _section = new AccountingSectionService(db, accounting, posting, audit, user, clock);
    }

    public override string ReportKey => "ledger";

    public override string ReportTitle => "دفتر الأستاذ";

    public ObservableCollection<AccountRef> Accounts { get; } = new();
    public ObservableCollection<LedgerLineItem> Rows { get; } = new();

    /// <summary>كل حركات الحساب المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<LedgerLineItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش حركة على الحساب».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في حركة الحساب بالبيان أو رقم القيد أو التاريخ — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Description.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [ObservableProperty] private AccountRef? selectedAccount;
    [ObservableProperty] private string subtitle = "اختار حساب لعرض حركته";
    [ObservableProperty] private string openingLabel = "0.00";
    [ObservableProperty] private string debitLabel = "0.00";
    [ObservableProperty] private string creditLabel = "0.00";
    [ObservableProperty] private string closingLabel = "0.00";
    [ObservableProperty] private string closingSide = string.Empty;
    [ObservableProperty] private string accountNature = string.Empty;
    [ObservableProperty] private bool isEmpty;

    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            if (Accounts.Count == 0)
            {
                foreach (var account in await _section.PostableAccountsAsync()) Accounts.Add(account);

                // الحقل مباشرةً، مش الخاصية: `SelectedAccount` ليها OnSelectedAccountChanged اللي
                // بيشغّل تحميل جديد — والتحميل ده كان بيبدأ **جوه** التحميل الشغّال، على نفس
                // الـDbContext، فالاتنين بيتصادموا («A second operation was started on this context»)
                // والشاشة كانت بتحمّل الدفتر مرتين كل فتحة. الإشعار لسه بيتبعت للواجهة.
                if (SelectedAccount is null)
                {
                    selectedAccount = Accounts.FirstOrDefault(a => a.Code == "1210") ?? Accounts.FirstOrDefault();
                    OnPropertyChanged(nameof(SelectedAccount));
                }
            }

            if (SelectedAccount is null)
            {
                IsEmpty = true;
                return;
            }

            var statement = await _section.LedgerAsync(SelectedAccount.Id, From, To);
            if (statement is null)
            {
                IsEmpty = true;
                return;
            }

            _allRows.Clear();
            foreach (var row in statement.Lines) _allRows.Add(new LedgerLineItem(row));
            ApplyFilter();

            OpeningLabel = MoneyFormat.Amount(statement.Opening);
            DebitLabel = MoneyFormat.Amount(statement.TotalDebit);
            CreditLabel = MoneyFormat.Amount(statement.TotalCredit);
            ClosingLabel = MoneyFormat.Amount(Math.Abs(statement.Closing));
            ClosingSide = statement.Closing > 0m ? "مدين" : statement.Closing < 0m ? "دائن" : string.Empty;
            AccountNature = statement.NormalSide == "debit" ? "طبيعة الحساب: مدين" : "طبيعة الحساب: دائن";
            // الكروت فوق بتتحسب من كشف الحساب كامل — البحث بيضيّق الصفوف بس، فلازم يبان النطاق.
            var ledgerScope = string.IsNullOrWhiteSpace(SearchText)
                ? string.Empty
                : $" · الأرقام فوق لكل حركات الحساب — الجدول بيعرض {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} حركة";
            Subtitle = $"{statement.AccountCode} · {statement.AccountName} · {(statement.Lines.Count).ToString("N0", CultureInfo.InvariantCulture)} حركة في {PeriodLabel}{ledgerScope}";
            IsEmpty = statement.Lines.Count == 0;
            MarkUpdated();
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedAccountChanged(AccountRef? value)
    {
        // تغيير المستخدم للحساب: بيتبعت على بوابة الشاشة (مش UiTask.Fire) عشان يترتب ورا
        // أي تحميل شغّال على نفس الـViewModel بدل ما يشتغل معاه في نفس اللحظة على نفس الـDbContext.
        if (value is not null) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        var rows = Rows.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Date, row.Number, row.Description, row.Debit, row.Credit, row.Running
        }).ToList();

        return new[]
        {
            new ExportSection(
                string.IsNullOrWhiteSpace(ClosingSide)
                    ? $"دفتر أستاذ {SelectedAccount?.Label ?? string.Empty}"
                    : $"دفتر أستاذ {SelectedAccount?.Label ?? string.Empty} — الرصيد {ClosingSide}",
                new[]
                {
                    new ExportColumn("التاريخ", 1f), new ExportColumn("رقم القيد", 1.2f),
                    new ExportColumn("البيان", 3f), new ExportColumn("مدين", 1.1f, true),
                    new ExportColumn("دائن", 1.1f, true), new ExportColumn("الرصيد", 1.2f, true)
                },
                rows,
                // الإجماليات تحت أعمدتها: مدين تحت مدين، دائن تحت دائن، والرصيد الختامي تحت الرصيد.
                new[]
                {
                    string.Empty, string.Empty, $"رصيد افتتاحي: {OpeningLabel}",
                    DebitLabel, CreditLabel, ClosingLabel
                })
        };
    }

    protected override IReadOnlyList<string> BuildSummary() => new[]
    {
        $"الرصيد الافتتاحي {OpeningLabel}", $"الرصيد النهائي {ClosingLabel} {ClosingSide}"
    };
}

public sealed class VatMonthItem
{
    public VatMonthItem(VatMonthRow row, int currentMonth)
    {
        Month = row.MonthLabel;
        SalesBase = MoneyFormat.Amount(row.SalesBase);
        OutputVat = MoneyFormat.Amount(row.OutputVat);
        PurchasesBase = MoneyFormat.Amount(row.PurchasesBase);
        InputVat = MoneyFormat.Amount(row.InputVat);
        Payable = MoneyFormat.Amount(Math.Abs(row.Payable));
        IsCredit = row.IsCredit;
        PayableLabel = row.Payable == 0m ? "—" : row.IsCredit ? $"دائن {MoneyFormat.Amount(Math.Abs(row.Payable))}" : $"مستحق {MoneyFormat.Amount(row.Payable)}";
        // عزل اتجاه عشان «بيع/شراء» مايتقلبوش في RTL، وأرقام لاتينية زي باقي الشاشة
        Documents = MoneyFormat.Ltr($"{row.InvoiceCount.ToString("N0", CultureInfo.InvariantCulture)} / " +
                                    $"{row.BillCount.ToString("N0", CultureInfo.InvariantCulture)}");
        HasActivity = row.OutputVat != 0m || row.InputVat != 0m || row.InvoiceCount > 0 || row.BillCount > 0;
        IsCurrent = row.Month == currentMonth;
    }

    public string Month { get; }
    public string SalesBase { get; }
    public string OutputVat { get; }
    public string PurchasesBase { get; }
    public string InputVat { get; }
    public string Payable { get; }
    public string PayableLabel { get; }
    public string Documents { get; }
    public bool IsCredit { get; }
    public bool HasActivity { get; }
    public bool IsCurrent { get; }
}

/// <summary>
/// إقرار ضريبة القيمة المضافة الشهري: شهر بشهر من الدفاتر (مخرجات ومدخلات) مع قاعدة المبيعات
/// والمشتريات وعدد المستندات — الشاشة اللي المحاسب بيقدّم منها الإقرار.
/// </summary>
public sealed partial class VatReturnViewModel : ReportPageViewModel
{
    private readonly AccountingSectionService _section;
    private readonly IClock _clock;

    public VatReturnViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings,
        AccountingService accounting, JournalPostingService posting, IAuditWriter audit)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _section = new AccountingSectionService(db, accounting, posting, audit, user, clock);
        _clock = clock;
        for (var year = clock.Today.Year; year >= clock.Today.Year - 4; year--) Years.Add(year);

        // الحقل مباشرةً: الخاصية `SelectedYear` ليها OnSelectedYearChanged اللي بيبعت تحميل
        // (EnqueueAsync). وقت الإنشاء ده بيبقى تحميل تاني قبل ما الشاشة تتوصل بالشجرة أصلاً.
        selectedYear = Years[0];
    }

    public override string ReportKey => "vat-return";

    public override string ReportTitle => "إقرار ضريبة القيمة المضافة";

    public override bool ShowPeriod => false;

    public ObservableCollection<int> Years { get; } = new();
    public ObservableCollection<VatMonthItem> Months { get; } = new();

    [ObservableProperty] private int selectedYear;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string outputLabel = "0.00";
    [ObservableProperty] private string inputLabel = "0.00";
    [ObservableProperty] private string payableLabel = "0.00";
    [ObservableProperty] private string salesLabel = "0.00";
    [ObservableProperty] private string purchasesLabel = "0.00";
    [ObservableProperty] private string documentsLabel = "0";
    [ObservableProperty] private string payableSide = string.Empty;
    [ObservableProperty] private bool isEmpty;

    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var report = await _section.VatYearAsync(SelectedYear);

            Months.Clear();
            foreach (var month in report.Months)
                Months.Add(new VatMonthItem(month, _clock.Today.Year == SelectedYear ? _clock.Today.Month : 0));

            OutputLabel = MoneyFormat.Amount(report.OutputVat);
            InputLabel = MoneyFormat.Amount(report.InputVat);
            PayableLabel = MoneyFormat.Amount(Math.Abs(report.Payable));
            PayableSide = report.Payable > 0m ? "مستحق للمصلحة" : report.Payable < 0m ? "رصيد دائن لصالحنا" : string.Empty;
            SalesLabel = MoneyFormat.Amount(report.SalesBase);
            PurchasesLabel = MoneyFormat.Amount(report.PurchasesBase);
            DocumentsLabel = $"{(report.InvoiceCount).ToString("N0", CultureInfo.InvariantCulture)} فاتورة · {(report.BillCount).ToString("N0", CultureInfo.InvariantCulture)} فاتورة مورد";
            Subtitle = $"سنة {SelectedYear} — الأرقام من الدفاتر، والمستندات للمطابقة";
            IsEmpty = report.OutputVat == 0m && report.InputVat == 0m;
            MarkUpdated();
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedYearChanged(int value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        var rows = Months.Select(month => (IReadOnlyList<string>)new[]
        {
            month.Month, month.SalesBase, month.OutputVat, month.PurchasesBase, month.InputVat,
            month.PayableLabel, month.Documents
        }).ToList();

        return new[]
        {
            new ExportSection(
                string.IsNullOrWhiteSpace(PayableSide)
                    ? $"إقرار ضريبة القيمة المضافة {SelectedYear}"
                    : $"إقرار ضريبة القيمة المضافة {SelectedYear} — {PayableSide}",
                new[]
                {
                    new ExportColumn("الشهر", 1f), new ExportColumn("قاعدة المبيعات", 1.4f, true),
                    new ExportColumn("ضريبة المخرجات", 1.4f, true), new ExportColumn("قاعدة المشتريات", 1.4f, true),
                    new ExportColumn("ضريبة المدخلات", 1.4f, true), new ExportColumn("الصافي", 1.4f),
                    new ExportColumn("مستندات (بيع/شراء)", 1.2f)
                },
                rows,
                // صف الإجماليات تحت أعمدته: ضريبة المخرجات تحت عمودها، والمدخلات تحت عمودها،
                // والصافي تحت «الصافي». نفس الأرقام، مكانها بس.
                new[]
                {
                    string.Empty, string.Empty, OutputLabel, string.Empty, InputLabel, PayableLabel, string.Empty
                })
        };
    }

    protected override IReadOnlyList<string> BuildSummary() => new[]
    {
        $"سنة {SelectedYear}", $"الصافي المستحق {PayableLabel} {PayableSide}"
    };
}

public sealed class DebtAgingItem
{
    public DebtAgingItem(DebtAgingRowItem row)
    {
        Code = row.Code;
        Name = row.Name;
        Phone = row.Phone;
        Balance = MoneyFormat.Amount(row.Balance);
        Current = MoneyFormat.OrDash(row.Current);
        Days1To30 = MoneyFormat.OrDash(row.Days1To30);
        Days31To60 = MoneyFormat.OrDash(row.Days31To60);
        Days61To90 = MoneyFormat.OrDash(row.Days61To90);
        Over90 = MoneyFormat.OrDash(row.Over90);
        Total = MoneyFormat.Amount(row.Total);
        Worst = row.Worst;
        OldestDays = row.OldestDays.ToString("N0", CultureInfo.InvariantCulture);
        IsOverdue = row.Days1To30 + row.Days31To60 + row.Days61To90 + row.Over90 > 0m;
    }

    public string Code { get; }
    public string Name { get; }
    public string Phone { get; }
    public string Balance { get; }
    public string Current { get; }
    public string Days1To30 { get; }
    public string Days31To60 { get; }
    public string Days61To90 { get; }
    public string Over90 { get; }
    public string Total { get; }
    public string Worst { get; }
    public string OldestDays { get; }
    public bool IsOverdue { get; }
}

/// <summary>أعمار الديون للعملاء والموردين في تاريخ واحد، بخانات ٣٠/٦٠/٩٠ — أساس المتابعة والتحصيل.</summary>
public sealed partial class DebtAgingViewModel : ReportPageViewModel
{
    private readonly AccountingSectionService _section;
    private readonly IClock _clock;

    public DebtAgingViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings,
        AccountingService accounting, JournalPostingService posting, IAuditWriter audit)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _section = new AccountingSectionService(db, accounting, posting, audit, user, clock);
        _clock = clock;
    }

    public override string ReportKey => "debt-aging";

    public override string ReportTitle => "أعمار الديون";

    public override bool ShowPeriod => false;

    public ObservableCollection<DebtAgingItem> Rows { get; } = new();

    /// <summary>كل الأطراف المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<DebtAgingItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش أرصدة».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في الأطراف بالكود أو الاسم أو الهاتف — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Phone.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [ObservableProperty] private bool showSuppliers;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string totalLabel = "0.00";
    [ObservableProperty] private string currentLabel = "0.00";
    [ObservableProperty] private string overdueLabel = "0.00";
    [ObservableProperty] private string worstLabel = "0.00";
    [ObservableProperty] private string overdueCountLabel = "0";
    [ObservableProperty] private bool isEmpty;

    // إجمالي كل خانة عمر — بيتحسب من نفس التوتال اللي الشاشة بتعرضه، وبيتحط تحت عموده في التصدير.
    private string _days30Label = "0.00";
    private string _days60Label = "0.00";
    private string _days90Label = "0.00";
    private string _over90Label = "0.00";
    private string _overdueNote = "0.00";

    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var asOf = _clock.Today;
            var report = await _section.DebtAgingAsync(ShowSuppliers ? "supplier" : "customer", asOf);

            _allRows.Clear();
            foreach (var row in report.Rows) _allRows.Add(new DebtAgingItem(row));
            ApplyFilter();

            TotalLabel = MoneyFormat.Amount(report.Totals.Total);
            CurrentLabel = MoneyFormat.Amount(report.Totals.Current);
            OverdueLabel = MoneyFormat.Amount(report.OverdueTotal);
            _days30Label = MoneyFormat.Amount(report.Totals.Days1To30);
            _days60Label = MoneyFormat.Amount(report.Totals.Days31To60);
            _days90Label = MoneyFormat.Amount(report.Totals.Days61To90);
            _over90Label = MoneyFormat.Amount(report.Totals.Over90);
            _overdueNote = MoneyFormat.Plain(report.OverdueTotal);
            WorstLabel = MoneyFormat.Amount(report.Totals.Over90);
            OverdueCountLabel = QtyFormat.Value(report.OverdueCount);
            // فواتير الموردين مالهاش دفعات بتاريخ، فأعمار الموردين بتتحسب بالرصيد الجاري — لازم تتسمى
            // «حتى الآن» مش «في تاريخ» عشان محدش يقراها ككشف تاريخي.
            // الكروت بتتحسب من كل الأطراف — البحث بيضيّق الصفوف بس، فلازم يبان النطاق.
            var agingScope = string.IsNullOrWhiteSpace(SearchText)
                ? string.Empty
                : $" · الأرقام فوق لكل {report.KindLabel} — الجدول بيعرض {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)}";
            Subtitle = ShowSuppliers
                ? $"أرصدة {report.KindLabel} حتى الآن — {(report.Rows.Count).ToString("N0", CultureInfo.InvariantCulture)} طرف{agingScope}"
                : $"أرصدة {report.KindLabel} في {asOf:dd/MM/yyyy} — {(report.Rows.Count).ToString("N0", CultureInfo.InvariantCulture)} طرف{agingScope}";
            IsEmpty = report.Rows.Count == 0;
            MarkUpdated();
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>الراديو التاني بيلف نفس الاختيار — الاتنين على نفس الخاصية.</summary>
    public bool ShowCustomers
    {
        get => !ShowSuppliers;
        set => ShowSuppliers = !value;
    }

    partial void OnShowSuppliersChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCustomers));
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        var rows = Rows.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Code, row.Name, row.Phone, row.Balance, row.Current, row.Days1To30, row.Days31To60,
            row.Days61To90, row.Over90, row.Total, row.Worst
        }).ToList();

        return new[]
        {
            // «منه متأخر» ملاحظة في عنوان القسم: صف الإجماليات لازم يفضل على قد الأعمدة،
            // و«متأخر» مجموع أربع خانات مش عمود، فمكانه مش في الصف.
            new ExportSection(
                $"{(ShowSuppliers ? "أعمار ديون الموردين" : "أعمار ديون العملاء")} — منه متأخر: {_overdueNote}",
                new[]
                {
                    new ExportColumn("الكود", 0.9f), new ExportColumn("الاسم", 2.2f), new ExportColumn("الهاتف", 1.2f),
                    new ExportColumn("الرصيد", 1.1f, true), new ExportColumn("حالي", 1f, true), new ExportColumn("1-30", 1f, true),
                    new ExportColumn("31-60", 1f, true), new ExportColumn("61-90", 1f, true), new ExportColumn("+90", 1f, true),
                    new ExportColumn("الإجمالي", 1.2f, true), new ExportColumn("أقدم خانة", 1.2f)
                },
                rows,
                // صف الإجماليات: «الإجمالي» في عمود الاسم، وإجمالي كل خانة تحت عمودها،
                // وإجمالي العمود الأخير تحت «الإجمالي». نفس أرقام الكروت بالظبط.
                new[]
                {
                    string.Empty, "الإجمالي", string.Empty, string.Empty,
                    CurrentLabel, _days30Label, _days60Label, _days90Label, _over90Label, TotalLabel,
                    string.Empty
                })
        };
    }

    protected override IReadOnlyList<string> BuildSummary() => new[]
    {
        $"الإجمالي {TotalLabel}", $"المتأخر {OverdueLabel} ({OverdueCountLabel} طرف)"
    };
}
