using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record PartyPick(int Id, string Label);

public sealed class QuoteRowItem
{
    public QuoteRowItem(QuoteListRow row)
    {
        Id = row.Id;
        Number = row.Number;
        DateLabel = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        CustomerName = row.CustomerName;
        TotalLabel = row.Total.ToString("N2", CultureInfo.InvariantCulture);
        StatusLabel = row.Status == "invoiced" ? "تحوّل لفاتورة" : "ساري";
        StatusTone = row.Status == "invoiced" ? "success" : "warning";

        // صلاحية العرض: رمادي بعيد، برتقالي آخر أسبوع، أحمر منتهي
        if (row.ValidUntil is { } validUntil && row.Status != "invoiced")
        {
            var days = validUntil.DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
            ValidityLabel = days < 0
                ? $"منتهي من {-days} يوم"
                : days == 0 ? "ينتهي النهارده"
                : $"صالحة حتى {validUntil.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
            ValidityTone = days < 0 ? "danger" : days <= 7 ? "warning" : "neutral";
        }
        else
        {
            ValidityLabel = row.ValidUntil is null ? "بدون صلاحية" : "—";
            ValidityTone = "neutral";
        }
    }

    public int Id { get; }
    public string Number { get; }
    public string DateLabel { get; }
    public string CustomerName { get; }
    public string TotalLabel { get; }
    public string StatusLabel { get; }
    public string StatusTone { get; }
    public string ValidityLabel { get; } = "—";
    public string ValidityTone { get; } = "neutral";
}

public sealed partial class QuoteLineDraft : ObservableObject
{
    [ObservableProperty] private string description = string.Empty;
    [ObservableProperty] private string qty = "1";
    [ObservableProperty] private string unitPrice = "0";
    [ObservableProperty] private string vatPct = "14";
}

/// <summary>
/// عروض الأسعار: عرض بصلاحية، وتحويله لفاتورة بنفس السعر بضغطة.
/// </summary>
public sealed partial class QuotesViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly IAppDbContext _db;

    [ObservableProperty] private PartyPick? selectedCustomer;
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string validUntil = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private QuoteRowItem? selectedQuote;
    [ObservableProperty] private string selectedQuoteLines = "اختار عرض سعر لعرض سطوره";

    public QuotesViewModel(SalesService sales, IAppDbContext db)
    {
        _sales = sales;
        _db = db;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ToDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ValidUntil = today.AddDays(14).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Lines.Add(new QuoteLineDraft());
    }

    public ObservableCollection<PartyPick> Customers { get; } = new();
    public ObservableCollection<QuoteRowItem> Rows { get; } = new();
    public ObservableCollection<QuoteLineDraft> Lines { get; } = new();

    public async Task LoadAsync()
    {
        Customers.Clear();
        foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                     .Take(300).Select(c => new { c.Id, c.Name }).ToListAsync())
            Customers.Add(new PartyPick(customer.Id, customer.Name));

        SelectedCustomer ??= Customers.FirstOrDefault();
        await RefreshAsync();
    }

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    [RelayCommand]
    private void AddLine() => Lines.Add(new QuoteLineDraft());

    [RelayCommand]
    private void RemoveLine(QuoteLineDraft? line)
    {
        if (line is not null && Lines.Count > 1) Lines.Remove(line);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var quotes = await _sales.ListQuotesAsync(ParseDate(FromDate, today.AddMonths(-3)), ParseDate(ToDate, today));
        Rows.Clear();
        foreach (var quote in quotes) Rows.Add(new QuoteRowItem(quote));
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (SelectedCustomer is null)
        {
            Message = "اختار العميل";
            MessageTone = "danger";
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var lineNo = 1;
        var lines = Lines
            .Where(l => !string.IsNullOrWhiteSpace(l.Description))
            .Select(l => new SalesLineRequest(lineNo++, null, l.Description,
                ParseDecimal(l.Qty), ParseDecimal(l.UnitPrice), 0m, ParseDecimal(l.VatPct)))
            .ToList();

        if (lines.Count == 0)
        {
            Message = "اكتب سطر واحد على الأقل";
            MessageTone = "danger";
            return;
        }

        var result = await _sales.CreateQuoteAsync(new QuoteRequest(SelectedCustomer.Id, today,
            ParseDate(ValidUntil, today.AddDays(14)), lines, DiscountKind.None, 0m, 0m, null));

        Message = result.IsSuccess ? $"عرض السعر {result.Value.QuoteNumber} اتعمل بإجمالي {result.Value.Total:N2}"
            : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "success" : "danger";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ConvertAsync(QuoteRowItem? row)
    {
        if (row is null) return;
        var result = await _sales.ConvertQuoteAsync(row.Id);
        Message = result.IsSuccess ? $"اتحوّل لفاتورة {result.Value.InvoiceNumber} بنفس السعر"
            : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "success" : "danger";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ShowQuoteAsync(QuoteRowItem? row)
    {
        if (row is null) return;
        var detail = await _sales.QuoteDetailAsync(row.Id);
        if (detail is null) return;
        SelectedQuote = row;
        SelectedQuoteLines = $"{detail.Number} · {detail.CustomerName} · صالح حتى " +
                             $"{detail.ValidUntil?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—"} · " +
                             $"{detail.StatusLabel} · " +
                             string.Join(" | ", detail.Lines.Select(l => $"{l.Description} × {l.Qty:N0} = {l.Total:N2}"));
    }

    private static decimal ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}
