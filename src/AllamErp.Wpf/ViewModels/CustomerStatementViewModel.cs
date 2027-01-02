using AllamErp.Application.Abstractions;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.EntityFrameworkCore;

using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed class StatementRowItem
{
    public StatementRowItem(CustomerStatementRow row)
    {
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Document = row.Document;
        Kind = row.Kind;
        Debit = row.Debit == 0m ? "—" : row.Debit.ToString("N2", CultureInfo.InvariantCulture);
        Credit = row.Credit == 0m ? "—" : row.Credit.ToString("N2", CultureInfo.InvariantCulture);
        Balance = MoneyFormat.Amount(row.Balance);
    }

    public string Date { get; }
    public string Document { get; }
    public string Kind { get; }
    public string Debit { get; }
    public string Credit { get; }
    public string Balance { get; }
}

/// <summary>سطر رصيد شهر في كشف العميل.</summary>
public sealed class MonthlyBalanceItem
{
    public MonthlyBalanceItem(CustomerMonthlyBalance row)
    {
        Month = row.Month;
        Opening = MoneyFormat.Amount(row.Opening);
        Change = MoneyFormat.Amount(row.Change);
        Closing = MoneyFormat.Amount(row.Closing);
    }

    public string Month { get; }
    public string Opening { get; }
    public string Change { get; }
    public string Closing { get; }
}

/// <summary>كشف حساب العميل: الفواتير والتحصيلات والمرتجعات والرصيد الجاري.</summary>
public sealed partial class CustomerStatementViewModel : ReportPageViewModel
{
    /// <summary>أثناء التحميل بنمنع أي تحميل تاني على نفس الـDbContext.</summary>
    private bool _suppressReload;
    private readonly ReportsAnalyticsService _service;
    private CustomerStatement? _statement;

    [ObservableProperty] private string customerName = "اختر العميل";
    [ObservableProperty] private string customerPhone = string.Empty;
    [ObservableProperty] private string customerAddress = string.Empty;
    [ObservableProperty] private string balanceLabel = "الرصيد";
    [ObservableProperty] private string balance = "0.00";
    [ObservableProperty] private string creditBalance = "0.00";
    [ObservableProperty] private string totalDebit = "—";
    [ObservableProperty] private string totalCredit = "—";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private CustomerOption? selectedCustomer;

    /// <summary>ملاحظة فوق أرصدة الشهور — بتقول للمستخدم إن الملخص مش مبني فيتعيد بناؤه.</summary>
    [ObservableProperty] private string summaryNote = string.Empty;

    // ملخص أعمار الديون فوق الكشف (بند ١٠٩)
    [ObservableProperty] private string agingCurrent = "—";
    [ObservableProperty] private string aging30 = "—";
    [ObservableProperty] private string aging60 = "—";
    [ObservableProperty] private string aging90 = "—";
    [ObservableProperty] private string agingOver90 = "—";

    private readonly AppDbContext _agingDb;

    public CustomerStatementViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);
        _agingDb = db;
    }

    public override string ReportKey => "statement";

    public override string ReportTitle => "كشف حساب عميل";

    public ObservableCollection<CustomerOption> Customers { get; } = new();
    public ObservableCollection<StatementRowItem> Rows { get; } = new();

    /// <summary>أرصدة الشهور: أول الشهر، فرق الشهر، آخر الشهر.</summary>
    public ObservableCollection<MonthlyBalanceItem> MonthlyBalances { get; } = new();

    private readonly List<StatementRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في حركات كشف الحساب (البيان أو المرجع) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter() => LocalSearch.Apply(Rows, _allRows, SearchText);

    public sealed record CustomerOption(int Id, string Name)
    {
        public override string ToString() => Name;
    }

    public override async Task LoadAsync()
    {
        _suppressReload = true;
        try
        {
            IsLoading = true;
            try
            {
                if (Customers.Count == 0)
                {
                    foreach (var (id, name) in await _service.CustomerListAsync())
                        Customers.Add(new CustomerOption(id, name));
                }

                // الشاشة بتتفتح من الرئيسية بطلب فيه رقم العميل — بناخده مرة واحدة.
                var requested = Navigation.ScreenRequest.Take("CustomerStatement");
                if (requested is { } wantedId && Customers.Any(c => c.Id == wantedId))
                    SelectedCustomer = Customers.First(c => c.Id == wantedId);
                else if (SelectedCustomer is null)
                    SelectedCustomer = Customers.FirstOrDefault();

                if (SelectedCustomer is null)
                {
                    Subtitle = "مفيش عملاء مسجّلين لسه.";
                    _allRows.Clear();
                    Rows.Clear();
                    return;
                }

                _statement = await _service.StatementAsync(SelectedCustomer.Id, From, To);
                if (_statement is null)
                {
                    Subtitle = "العميل مش موجود.";
                    return;
                }

                CustomerName = _statement.Customer;
                CustomerPhone = _statement.Phone;
                CustomerAddress = _statement.Address;
                Balance = MoneyFormat.Amount(_statement.Balance);
                CreditBalance = MoneyFormat.Amount(_statement.CreditBalance);
                TotalDebit = MoneyFormat.Amount(_statement.TotalDebit);
                TotalCredit = MoneyFormat.Amount(_statement.TotalCredit);

                _allRows.Clear();
                foreach (var row in _statement.Rows) _allRows.Add(new StatementRowItem(row));
                ApplyRowFilter();

                await LoadMonthlyBalancesAsync(SelectedCustomer.Id);
                await LoadAgingAsync(SelectedCustomer.Id);

                BalanceLabel = $"الرصيد حتى {_statement.To:dd/MM/yyyy}";
                Subtitle = $"{PeriodLabel} · {(_statement.Rows.Count).ToString("N0", CultureInfo.InvariantCulture)} حركة · {BalanceLabel} {ArFormat.Number((_statement.Balance), "N2")} ج.م";
                SetStatus(string.Empty);
                MarkUpdated();
            }
            finally
            {
                IsLoading = false;
            }
    
        }
        finally
        {
            _suppressReload = false;
        }
    }

    /// <summary>
    /// أرصدة الشهور من الملخص الشهري (صف لكل شهر). لو الملخص مش مبني للعميل، الأرقام
    /// بتتحسب من الحركات والشاشة بتقول للمستخدم يعيد بناء الملخصات من حالة النظام.
    /// </summary>
    private async Task LoadMonthlyBalancesAsync(int customerId)
    {
        MonthlyBalances.Clear();
        SummaryNote = string.Empty;

        var balances = await _service.MonthlyBalancesAsync(customerId, From, To);
        foreach (var row in balances.Rows) MonthlyBalances.Add(new MonthlyBalanceItem(row));

        if (!balances.SummaryBuilt)
            SummaryNote = "الملخص الشهري مش مبني للعميل ده — الأرقام محسوبة من الحركات. " +
                          "اضغط «إعادة بناء الملخصات» في شاشة حالة النظام.";
    }

    partial void OnSelectedCustomerChanged(CustomerOption? value)
    {
        if (!_suppressReload) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        if (_statement is null) return Array.Empty<ExportSection>();

        var columns = new List<ExportColumn>
        {
            new("التاريخ", 1f), new("المستند", 1.4f), new("النوع", 1f), new("مدين", 1.2f, true),
            new("دائن", 1.2f, true), new("الرصيد", 1.2f, true)
        };
        var rows = _statement.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), r.Document, r.Kind,
            r.Debit.ToString("N2", CultureInfo.InvariantCulture), r.Credit.ToString("N2", CultureInfo.InvariantCulture),
            r.Balance.ToString("N2", CultureInfo.InvariantCulture)
        }).ToList();

        return new[]
        {
            // صف الإجماليات بيتحاذى تحت أعمدته: كل رقم في خلية عموده، والباقي فاضي.
            // نفس الأرقام اللي كانت بتطلع قبل كده بالظبط — مكانها بس اللي اتظبط.
            new ExportSection(
                string.IsNullOrWhiteSpace(_statement.Phone)
                    ? $"كشف حساب — {_statement.Customer}"
                    : $"كشف حساب — {_statement.Customer} — {_statement.Phone}",
                columns, rows, new[]
                {
                    string.Empty, "الإجمالي", string.Empty,
                    _statement.TotalDebit.ToString("N2", CultureInfo.InvariantCulture),
                    _statement.TotalCredit.ToString("N2", CultureInfo.InvariantCulture),
                    _statement.Balance.ToString("N2", CultureInfo.InvariantCulture)
                })
        };
    }

    /// <summary>
    /// أعمار الديون لحد آخر الفترة المختارة (مش النهاردة): المتبقي لكل فاتورة = إجماليها −
    /// التحصيلات لحد التاريخ − الإشعارات الدائنة لحد التاريخ. الحساب في الخدمة عشان الاختبار
    /// يتحقق من نفس الأرقام اللي الشاشة بتعرضها.
    /// </summary>
    private async Task LoadAgingAsync(int customerId)
    {
        var asOf = _statement?.To ?? DateOnly.FromDateTime(DateTime.Today);
        var aging = await _service.CustomerAgingAsync(customerId, asOf);

        AgingCurrent = aging.Current.ToString("N2", CultureInfo.InvariantCulture);
        Aging30 = aging.Days1To30.ToString("N2", CultureInfo.InvariantCulture);
        Aging60 = aging.Days31To60.ToString("N2", CultureInfo.InvariantCulture);
        Aging90 = aging.Days61To90.ToString("N2", CultureInfo.InvariantCulture);
        AgingOver90 = aging.Over90.ToString("N2", CultureInfo.InvariantCulture);
    }
}
