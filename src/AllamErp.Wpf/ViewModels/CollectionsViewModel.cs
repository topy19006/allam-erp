using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels;

/// <summary>عميل عليه متبقي — للتحصيل السريع من الصف.</summary>
public sealed class DebtorRowItem
{
    public DebtorRowItem(int customerId, string name, decimal balance)
    {
        CustomerId = customerId;
        Name = name;
        Balance = balance;
        BalanceLabel = MoneyFormat.Amount(balance);
    }

    public int CustomerId { get; }
    public string Name { get; }
    public decimal Balance { get; }
    public string BalanceLabel { get; }
}

public sealed class CollectionRowItem
{
    public CollectionRowItem(CollectionAllocation allocation)
    {
        InvoiceNumber = allocation.InvoiceNumber;
        DateLabel = allocation.InvoiceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        AmountLabel = MoneyFormat.Amount(allocation.Amount);
    }

    public string InvoiceNumber { get; }
    public string DateLabel { get; }
    public string AmountLabel { get; }
}

/// <summary>
/// تحصيل كامل من الخزنة: مبلغ وطريقة دفع وخزنة/بنك ومرجع، بيتوزّع على الفواتير المفتوحة
/// بالأقدم أولًا، بقيد واحد وترصيد تلقائي.
/// </summary>
public sealed partial class CollectionsViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly IAppDbContext _db;

    [ObservableProperty] private PartyPick? selectedCustomer;
    [ObservableProperty] private SilkPickOption? selectedCashBox;
    [ObservableProperty] private string method = "cash";
    [ObservableProperty] private string amount = "0";
    [ObservableProperty] private string reference = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string date = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";

    // شريط التحصيل: المتوقع / المحصّل / المتبقي للفترة + شريط تقدم
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string expectedLabel = "0.00";
    [ObservableProperty] private string collectedLabel = "0.00";
    [ObservableProperty] private string remainingLabel = "0.00";
    [ObservableProperty] private double progressPct;
    [ObservableProperty] private string periodLabel = string.Empty;
    [ObservableProperty] private string summary = string.Empty;

    public CollectionsViewModel(SalesService sales, IAppDbContext db)
    {
        _sales = sales;
        _db = db;
        var today = DateOnly.FromDateTime(DateTime.Today);
        Date = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        FromDate = new DateOnly(today.Year, today.Month, 1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>العملاء اللي عليهم متبقي — بيظهروا في جدول التحصيل السريع.</summary>
    public ObservableCollection<DebtorRowItem> Debtors { get; } = new();

    private readonly List<DebtorRowItem> _allDebtors = new();

    /// <summary>فلتر البحث في قايمة المديونين.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public ObservableCollection<PartyPick> Customers { get; } = new();
    public ObservableCollection<SilkPickOption> CashBoxes { get; } = new();
    public ObservableCollection<string> Methods { get; } = new() { "cash", "bank", "cheque" };
    public ObservableCollection<CollectionRowItem> Allocations { get; } = new();

    public async Task LoadAsync()
    {
        Customers.Clear();
        foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                     .Take(300).Select(c => new { c.Id, c.Name }).ToListAsync())
            Customers.Add(new PartyPick(customer.Id, customer.Name));

        CashBoxes.Clear();
        foreach (var box in await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Id)
                     .Select(b => new { b.Id, b.Name }).ToListAsync())
            CashBoxes.Add(new SilkPickOption(box.Id, box.Name));

        SelectedCustomer ??= Customers.FirstOrDefault();
        SelectedCashBox ??= CashBoxes.FirstOrDefault();
        await LoadPeriodAsync();
    }

    /// <summary>المتوقع والمحصّل والمتبقي للفترة المختارة + شريط التقدم.</summary>
    private async Task LoadPeriodAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = DateOnly.TryParseExact(FromDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedFrom) ? parsedFrom : new DateOnly(today.Year, today.Month, 1);
        var to = DateOnly.TryParseExact(ToDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedTo) ? parsedTo : today;

        var page = await _sales.SalesOverviewAsync(from, to, null, null, 1, 1);
        ExpectedLabel = page.Summary.Total.ToString("N2", CultureInfo.InvariantCulture);
        CollectedLabel = page.Summary.Collected.ToString("N2", CultureInfo.InvariantCulture);
        RemainingLabel = MoneyFormat.Amount(page.Summary.Outstanding);
        ProgressPct = page.Summary.Total <= 0m
            ? 0d
            : Math.Round((double)(page.Summary.Collected / page.Summary.Total * 100m), 0);
        PeriodLabel = $"{from:dd/MM} — {to:dd/MM}";

        _allDebtors.Clear();
        // الترتيب في الذاكرة: الرصيد مخزّن نص على SQLite، فترتيب SQL بيطلع أبجدي
        // («٩٠٠» قبل «١٠٠٠») وبالتالي «أكبر ٨٠ مديونية» تطلع غلط.
        foreach (var customer in (await _db.Customers.AsNoTracking()
                     .Where(c => !c.IsDeleted && c.Balance - 0m > 0m)
                     .Select(c => new { c.Id, c.Name, c.Balance })
                     .ToListAsync())
                 .OrderByDescending(c => c.Balance)
                 .Take(80))
            _allDebtors.Add(new DebtorRowItem(customer.Id, customer.Name, customer.Balance));

        ApplyDebtorFilter();
    }

    partial void OnFromDateChanged(string value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadPeriodAsync);
    partial void OnToDateChanged(string value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadPeriodAsync);

    partial void OnSearchTextChanged(string value) => ApplyDebtorFilter();

    /// <summary>فلتر بالاسم على قايمة اللي عليهم متبقي — البحث مش بيعيد تحميل الفترة.</summary>
    private void ApplyDebtorFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Debtors.Clear();
        foreach (var row in _allDebtors)
        {
            if (term.Length == 0 || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                Debtors.Add(row);
        }
    }

    /// <summary>تحصيل سريع: بيعبّي العميل والمبلغ المتبقي، وتضغط «تحصيل» في مكانك.</summary>
    [RelayCommand]
    private void QuickCollect(DebtorRowItem? row)
    {
        if (row is null) return;
        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == row.CustomerId)
                           ?? new PartyPick(row.CustomerId, row.Name);
        Amount = MoneyFormat.Amount(row.Balance);
        Message = $"جاهز لتحصيل {row.BalanceLabel} من {row.Name} — راجع الخزنة واضغط تحصيل";
        MessageTone = "success";
    }

    private static decimal ParseDecimal(string value) =>
        ArabicInput.TryNumber(value, out var parsed) ? parsed : 0m;

    [RelayCommand]
    private async Task CollectAsync()
    {
        if (SelectedCustomer is null)
        {
            Message = "اختار العميل";
            MessageTone = "danger";
            return;
        }

        // مراجعة ٢٧/١٢: تاريخ غلط كان بيتحول لليوم الحالي بهدوء، والمبلغ اللي مش رقم لصفر.
        DateOnly date;
        if (string.IsNullOrWhiteSpace(Date))
        {
            date = DateOnly.FromDateTime(DateTime.Today);
        }
        else if (!AllamErp.Shared.ArabicInput.TryDate(Date, out date))
        {
            Message = "التاريخ مش تاريخ صحيح — اكتبه 2026-12-31 أو ٣١/١٢/٢٠٢٦.";
            MessageTone = "danger";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(Amount, out var amount))
        {
            Message = "المبلغ مش رقم صحيح.";
            MessageTone = "danger";
            return;
        }

        var result = await _sales.CollectAsync(SelectedCustomer.Id, amount, date, Method,
            SelectedCashBox?.Id, Reference, Notes);

        Allocations.Clear();
        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "خطأ";
            MessageTone = "danger";
            Summary = string.Empty;
            return;
        }

        foreach (var allocation in result.Value.Allocations) Allocations.Add(new CollectionRowItem(allocation));
        await LoadPeriodAsync();
        Message = "التحصيل اتسجل واتوزّع على الفواتير";
        MessageTone = "success";
        Summary = $"محصّل {(result.Value.Allocated).ToString("N2", CultureInfo.InvariantCulture)} · غير موزّع {(result.Value.Unallocated).ToString("N2", CultureInfo.InvariantCulture)}";
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");

    [RelayCommand]
    private async Task RefreshAsync() => await LoadPeriodAsync();
}
