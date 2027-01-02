using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record OptionItem(int Id, string Title) { public override string ToString() => Title; }

public sealed class VoucherRowItem
{
    public VoucherRowItem(Voucher voucher, string boxName, string partyName)
    {
        Id = voucher.Id;
        Number = voucher.VoucherNumber;
        Kind = CashBoxService.VoucherTitle(voucher.VoucherType);
        Date = voucher.VoucherDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Amount = MoneyFormat.Amount(voucher.Amount);
        BoxName = boxName;
        PartyName = partyName;
        Notes = voucher.Notes ?? string.Empty;
    }

    public int Id { get; }
    public string Number { get; }
    public string Kind { get; }
    public string Date { get; }
    public string Amount { get; }
    public string BoxName { get; }
    public string PartyName { get; }
    public string Notes { get; }
}

/// <summary>سندات القبض والصرف المستقلة: إنشاء، ترحيل للقيد والخزينة، وطباعة بتوقيع.</summary>
public sealed partial class VouchersViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly VoucherService _vouchers;
    private readonly CashBoxService _cashBoxes;
    private readonly PrintService _print;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل ناجح خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    // ---------------- علامة التحميل متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة ----------------

    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا: الشاشة اللي بتحمّل في أقل من كده
    /// مش بتشوف ومضة خالص — والبطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    private const int VisualDelayMs = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث».</summary>
    private void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool isReceipt = true;
    [ObservableProperty] private OptionItem? selectedBox;
    [ObservableProperty] private OptionItem? selectedParty;
    [ObservableProperty] private string amountText = string.Empty;
    /// <summary>بند ١٣٤: المبلغ بالحروف تحت خانة المبلغ في الشاشة نفسها.</summary>
    [ObservableProperty] private string amountInWords = string.Empty;
    [ObservableProperty] private string dateText = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string totalReceipts = "0";
    [ObservableProperty] private string totalPayments = "0";

    public VouchersViewModel(VoucherService vouchers, CashBoxService cashBoxes, PrintService print,
        IAppDbContext db, IClock clock)
    {
        _vouchers = vouchers;
        _cashBoxes = cashBoxes;
        _print = print;
        _db = db;
        _clock = clock;
        DateText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<OptionItem> Boxes { get; } = new();
    public ObservableCollection<OptionItem> Parties { get; } = new();
    public ObservableCollection<VoucherRowItem> Rows { get; } = new();

    /// <summary>كل السندات المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<VoucherRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش سندات».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في السندات بالرقم أو الطرف أو الخزينة أو النوع — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.PartyName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.BoxName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Kind.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Amount.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Notes.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Boxes.Clear();
            foreach (var box in await _cashBoxes.ListAsync())
            {
                Boxes.Add(new OptionItem(box.Id, $"{box.Name} — {(box.Balance).ToString("N2", CultureInfo.InvariantCulture)}"));
            }

            SelectedBox ??= Boxes.FirstOrDefault();
            await LoadPartiesAsync();
            await LoadRowsAsync();
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadPartiesAsync()
    {
        Parties.Clear();
        if (IsReceipt)
        {
            foreach (var customer in await _db.Customers.AsNoTracking().OrderBy(c => c.Name).Take(300)
                         .Select(c => new { c.Id, c.Name }).ToListAsync())
            {
                Parties.Add(new OptionItem(customer.Id, customer.Name));
            }
        }
        else
        {
            foreach (var supplier in await _db.Suppliers.AsNoTracking().OrderBy(s => s.Name).Take(300)
                         .Select(s => new { s.Id, s.Name }).ToListAsync())
            {
                Parties.Add(new OptionItem(supplier.Id, supplier.Name));
            }
        }

        SelectedParty = Parties.FirstOrDefault();
    }

    private async Task LoadRowsAsync()
    {
        var vouchers = await _db.Vouchers.AsNoTracking()
            .OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.Id).Take(50).ToListAsync();
        var boxes = await _db.CashBoxes.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync();

        // أسماء الأطراف باستعلامين بدل استعلام لكل سند في القائمة (٥٠ سند = ٥٠ استعلام).
        var customerIds = vouchers.Where(v => v.PartyType != "supplier" && v.PartyId is not null)
            .Select(v => v.PartyId!.Value).Distinct().ToList();
        var supplierIds = vouchers.Where(v => v.PartyType == "supplier" && v.PartyId is not null)
            .Select(v => v.PartyId!.Value).Distinct().ToList();
        var customerNames = customerIds.Count == 0
            ? new Dictionary<int, string>()
            : (await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
                    .Select(c => new { c.Id, c.Name }).ToListAsync())
                .ToDictionary(c => c.Id, c => c.Name);
        var supplierNames = supplierIds.Count == 0
            ? new Dictionary<int, string>()
            : (await _db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id))
                    .Select(s => new { s.Id, s.Name }).ToListAsync())
                .ToDictionary(s => s.Id, s => s.Name);

        _allRows.Clear();
        foreach (var voucher in vouchers)
        {
            var boxName = boxes.FirstOrDefault(b => b.Id == voucher.CashBoxId)?.Name ?? "—";
            var partyName = voucher.PartyId is not { } partyId
                ? "—"
                : voucher.PartyType == "supplier"
                    ? (supplierNames.TryGetValue(partyId, out var supplierName) ? supplierName : "—")
                    : (customerNames.TryGetValue(partyId, out var customerName) ? customerName : "—");
            _allRows.Add(new VoucherRowItem(voucher, boxName, partyName));
        }

        ApplyFilter();

        // الخزنة بالجنيه: سند بعملة أجنبية بيتحوّل بمعادله مش بمبلغه بعملته.
        TotalReceipts = vouchers.Where(v => v.VoucherType == "receipt")
            .Sum(v => AllamErp.Domain.Calculators.MoneySums.ToBase(v.Amount, v.FxRate))
            .ToString("N2", CultureInfo.InvariantCulture);
        TotalPayments = vouchers.Where(v => v.VoucherType == "payment")
            .Sum(v => AllamErp.Domain.Calculators.MoneySums.ToBase(v.Amount, v.FxRate))
            .ToString("N2", CultureInfo.InvariantCulture);
    }

    partial void OnAmountTextChanged(string value)
    {
        AmountInWords = decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                        && parsed > 0m
            ? Tafqeet.Amount(parsed)
            : string.Empty;
    }

    /// <summary>عنوان السند في المعاينة (قبض/صرف).</summary>
    public string VoucherKindTitle => IsReceipt ? "قبض" : "صرف";

    partial void OnIsReceiptChanged(bool value)
    {
        OnPropertyChanged(nameof(VoucherKindTitle));
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadPartiesAsync);
    }

    [RelayCommand]
    private void SwitchKind(string kind) => IsReceipt = kind != "payment";

    [RelayCommand]
    private async Task CreateAsync()
    {
        StatusMessage = string.Empty;

        if (SelectedBox is null || SelectedParty is null)
        {
            StatusMessage = "اختر الخزينة والطرف الأول";
            return;
        }

        if ((string.IsNullOrWhiteSpace(AmountText) || !AllamErp.Shared.ArabicInput.TryNumber(AmountText, out var amount))
            || amount <= 0m)
        {
            StatusMessage = "المبلغ مش رقم صحيح أو مش أكبر من صفر";
            return;
        }

        if (!DateOnly.TryParseExact(DateText, AppDate.AcceptedFormats, out var date))
        {
            StatusMessage = "التاريخ بصيغة يوم/شهر/سنة";
            return;
        }

        Result<Voucher> result;
        if (IsReceipt)
        {
            var invoices = await _db.Invoices.AsNoTracking()
                .Where(i => i.CustomerId == SelectedParty.Id && i.Status != "paid" && i.Status != "cancelled")
                .OrderBy(i => i.InvoiceDate).Take(20)
                .Select(i => new { i.Id, i.Total, i.PaidAmount }).ToListAsync();

            var allocations = new List<VoucherAllocationRequest>();
            var remaining = amount;
            foreach (var invoice in invoices)
            {
                if (remaining <= 0m) break;
                var open = invoice.Total - invoice.PaidAmount;
                if (open <= 0m) continue;
                var take = Math.Min(open, remaining);
                allocations.Add(new VoucherAllocationRequest(invoice.Id, take));
                remaining -= take;
            }

            result = await _vouchers.CreateReceiptAsync(SelectedParty.Id, SelectedBox.Id, amount, date, allocations);
        }
        else
        {
            result = await _vouchers.CreatePaymentAsync(SelectedParty.Id, SelectedBox.Id, amount, date, Notes);
        }

        if (result.IsFailure)
        {
            StatusMessage = result.Error.Message;
            return;
        }

        StatusMessage = $"اتعمل {CashBoxService.VoucherTitle(result.Value.VoucherType)} {result.Value.VoucherNumber}";

        var printed = await _print.PrintVoucherAsync(result.Value, SelectedBox.Title, SelectedParty.Title);
        StatusMessage += printed.IsSuccess ? " — والطباعة جاهزة" : $" — {printed.Error.Message}";
        if (printed.IsSuccess) PrintService.Open(printed.Value);

        AmountText = string.Empty;
        Notes = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PrintAsync(VoucherRowItem? row)
    {
        if (row is null) return;

        var voucher = await _db.Vouchers.AsNoTracking().FirstOrDefaultAsync(v => v.Id == row.Id);
        if (voucher is null) return;

        var printed = await _print.PrintVoucherAsync(voucher, row.BoxName, row.PartyName);
        StatusMessage = printed.IsSuccess ? $"الطباعة جاهزة: {printed.Value}" : printed.Error.Message;
        if (printed.IsSuccess) PrintService.Open(printed.Value);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
