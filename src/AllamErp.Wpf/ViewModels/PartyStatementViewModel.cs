using System.Collections.ObjectModel;
using System.IO;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

public sealed class PartyStatementRowItem
{
    public PartyStatementRowItem(PartyStatementRow row)
    {
        DateLabel = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Document = row.Document;
        Description = row.Description;
        DebitLabel = MoneyFormat.OrDash(row.Debit);
        CreditLabel = MoneyFormat.OrDash(row.Credit);
        BalanceLabel = MoneyFormat.Amount(row.Balance);
        IsNegativeBalance = MoneyFormat.IsNegative(row.Balance);
    }

    public string DateLabel { get; }
    public string Document { get; }
    public string Description { get; }
    public string DebitLabel { get; }
    public string CreditLabel { get; }
    public string BalanceLabel { get; }
    public bool IsNegativeBalance { get; }
}

/// <summary>كشف حساب موحّد للعميل والمورد: مستندات ومدفوعات ورصيد في تاريخ، ويتطبع PDF.</summary>
public sealed partial class PartyStatementViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly SettingsService _settings;
    private readonly IAppDbContext _db;

    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private PartyPick? selectedParty;
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string openingLabel = "0.00";
    [ObservableProperty] private string debitLabel = "0.00";
    [ObservableProperty] private string creditLabel = "0.00";
    [ObservableProperty] private string closingLabel = "0.00";
    [ObservableProperty] private string message = string.Empty;
    /// <summary>بند ١٤٨: الفترة اللي بتظهر في ترويسة الطباعة.</summary>
    [ObservableProperty] private string periodText = string.Empty;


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

    public PartyStatementViewModel(SalesService sales, SettingsService settings, IAppDbContext db)
    {
        _sales = sales;
        _settings = settings;
        _db = db;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-3).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<PartyPick> Parties { get; } = new();
    public ObservableCollection<PartyStatementRowItem> Rows { get; } = new();

    private readonly List<PartyStatementRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في حركات كشف الحساب (البيان أو المرجع) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter() => LocalSearch.Apply(Rows, _allRows, SearchText);

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        Parties.Clear();
        if (Kind == "supplier")
        {
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted).OrderBy(s => s.Name)
                         .Take(300).Select(s => new { s.Id, s.Name }).ToListAsync())
                Parties.Add(new PartyPick(supplier.Id, supplier.Name));
        }
        else
        {
            foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                         .Take(300).Select(c => new { c.Id, c.Name }).ToListAsync())
                Parties.Add(new PartyPick(customer.Id, customer.Name));
        }

        SelectedParty = Parties.FirstOrDefault();
        await RefreshAsync();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task SwitchKindAsync(string value)
    {
        Kind = value;
        await LoadAsync();
    }

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allRows.Clear();
        Rows.Clear();
        if (SelectedParty is null) return;

        var today = DateOnly.FromDateTime(DateTime.Today);
        var result = await _sales.StatementAsync(Kind, SelectedParty.Id, ParseDate(FromDate, today.AddMonths(-3)),
            ParseDate(ToDate, today));
        if (result is null) return;

        foreach (var row in result.Rows) _allRows.Add(new PartyStatementRowItem(row));
        ApplyRowFilter();
        OpeningLabel = MoneyFormat.Amount(result.OpeningBalance);
        DebitLabel = MoneyFormat.Amount(result.TotalDebit);
        CreditLabel = MoneyFormat.Amount(result.TotalCredit);
        ClosingLabel = MoneyFormat.Amount(result.ClosingBalance);
        Message = $"{result.PartyName} · {result.Rows.Count} حركة";
        PeriodText = $"من {FromDate} إلى {ToDate}";
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>بند ١٤٠: أزرار فترة سريعة بدل كتابة تاريخين كل مرة.</summary>
    [RelayCommand]
    private async Task SetPeriodAsync(string days)
    {
        if (!AllamErp.Shared.ArabicInput.TryInt(days, out var count)) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddDays(-count).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        if (SelectedParty is null) return;

        var today = DateOnly.FromDateTime(DateTime.Today);
        var statement = await _sales.StatementAsync(Kind, SelectedParty.Id, ParseDate(FromDate, today.AddMonths(-3)),
            ParseDate(ToDate, today));
        if (statement is null) return;

        var company = new CompanyHeader(
            await _settings.GetAsync(SettingKeys.CompanyName) ?? "علام تكستايل",
            await _settings.GetAsync(SettingKeys.CompanyAddress) ?? string.Empty,
            await _settings.GetAsync(SettingKeys.CompanyTaxNo),
            await _settings.GetAsync(SettingKeys.CompanyPhone));

        var model = new PartyStatementPrintModel(company,
            Kind == "supplier" ? "كشف حساب مورد" : "كشف حساب عميل", statement.PartyName, statement.PartyCode,
            statement.From, statement.To, statement.OpeningBalance,
            statement.Rows.Select(r => new PartyStatementPrintRow(r.Date, r.Document, r.Description, r.Debit,
                r.Credit, r.Balance)).ToList(),
            statement.TotalDebit, statement.TotalCredit, statement.ClosingBalance);

        try
        {
            var path = Path.Combine(PrintService.PrintFolder, $"statement-{statement.PartyCode}-{today:yyyyMMdd}.pdf");
            SalesDocuments.PartyStatement(model).GeneratePdf(path);
            Message = PrintService.Open(path) is { } error ? $"اتحفظ بس مقدرش يفتح: {error}" : $"اتطبع: {path}";
        }
        catch (Exception ex)
        {
            Message = $"تعذر تجهيز الطباعة: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
        }
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show(Kind == "supplier" ? "Parties" : "Sales");
}
