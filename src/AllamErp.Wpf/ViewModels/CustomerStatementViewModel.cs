using AllamErp.Application.Abstractions;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;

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
        Balance = row.Balance.ToString("N2", CultureInfo.InvariantCulture);
    }

    public string Date { get; }
    public string Document { get; }
    public string Kind { get; }
    public string Debit { get; }
    public string Credit { get; }
    public string Balance { get; }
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
    [ObservableProperty] private string balance = "0.00";
    [ObservableProperty] private string creditBalance = "0.00";
    [ObservableProperty] private string totalDebit = "0.00";
    [ObservableProperty] private string totalCredit = "0.00";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private CustomerOption? selectedCustomer;

    public CustomerStatementViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);
    }

    public override string ReportKey => "statement";

    public override string ReportTitle => "كشف حساب عميل";

    public ObservableCollection<CustomerOption> Customers { get; } = new();
    public ObservableCollection<StatementRowItem> Rows { get; } = new();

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
                Balance = _statement.Balance.ToString("N2", CultureInfo.InvariantCulture);
                CreditBalance = _statement.CreditBalance.ToString("N2", CultureInfo.InvariantCulture);
                TotalDebit = _statement.TotalDebit.ToString("N2", CultureInfo.InvariantCulture);
                TotalCredit = _statement.TotalCredit.ToString("N2", CultureInfo.InvariantCulture);

                Rows.Clear();
                foreach (var row in _statement.Rows) Rows.Add(new StatementRowItem(row));

                Subtitle = $"{PeriodLabel} · {_statement.Rows.Count:N0} حركة · الرصيد الحالي {_statement.Balance:N2} ج.م";
                SetStatus(string.Empty);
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

    partial void OnSelectedCustomerChanged(CustomerOption? value)
    {
        if (!_suppressReload) _ = LoadAsync();
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        if (_statement is null) return Array.Empty<ExportSection>();

        var columns = new List<ExportColumn>
        {
            new("التاريخ", 1f, true), new("المستند", 1.4f), new("النوع", 1f), new("مدين", 1.2f, true),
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
            new ExportSection($"كشف حساب — {_statement.Customer}",
                columns, rows, new[]
                {
                    $"مدين {_statement.TotalDebit:N2}", $"دائن {_statement.TotalCredit:N2}",
                    $"الرصيد {_statement.Balance:N2}", _statement.Phone
                })
        };
    }
}
