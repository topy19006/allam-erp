using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record ReturnDecisionUiRow(string Note, string Description, string Qty, string Action, string ScrapCost);

/// <summary>
/// بند ١٣٠: مرتجع العميل بقرار جودة — يرجع مخزون / تالف / إعادة تشغيل،
/// وكل قرار بقيده وأثره على التكلفة.
/// </summary>
public sealed partial class SalesReturnsQualityViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateReturnCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SalesService _sales;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;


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

    public SalesReturnsQualityViewModel(SalesService sales, IAppDbContext db, IClock clock)
    {
        _sales = sales;
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<KeyValuePair<int, string>> Invoices { get; } = new();
    public ObservableCollection<KeyValuePair<int, string>> Items { get; } = new();
    public ObservableCollection<ReturnDecisionUiRow> Decisions { get; } = new();

    [ObservableProperty] private KeyValuePair<int, string> selectedInvoice;
    [ObservableProperty] private KeyValuePair<int, string> selectedItem;
    [ObservableProperty] private string action = "restock";
    [ObservableProperty] private string qty = "1";
    [ObservableProperty] private string amount = "0";
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string restockTotalLabel = "0.00";
    [ObservableProperty] private string scrapTotalLabel = "0.00";

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private readonly List<ReturnDecisionUiRow> _allDecisions = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyDecisionFilter();

    /// <summary>بحث في قرارات المرتجعات برقم الإشعار أو الوصف — من غير إعادة تحميل.</summary>
    private void ApplyDecisionFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Decisions.Clear();
        foreach (var row in _allDecisions)
        {
            if (term.Length == 0
                || row.Note.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Description.Contains(term, StringComparison.OrdinalIgnoreCase))
                Decisions.Add(row);
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        if (Invoices.Count == 0)
        {
            var invoices = await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && i.Status != InvoiceStatus.Cancelled && i.Total - i.PaidAmount > 0m)
                .OrderByDescending(i => i.InvoiceDate).Take(100)
                .Select(i => new { i.Id, i.InvoiceNumber, i.CustomerId }).ToListAsync();
            var customers = await _db.Customers.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
            foreach (var invoice in invoices)
                Invoices.Add(new KeyValuePair<int, string>(invoice.Id,
                    $"{invoice.InvoiceNumber} — {customers.GetValueOrDefault(invoice.CustomerId, "—")}"));
        }

        if (Items.Count == 0)
        {
            var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Name).Take(200)
                .Select(i => new { i.Id, i.Name }).ToListAsync();
            foreach (var item in items) Items.Add(new KeyValuePair<int, string>(item.Id, item.Name));
        }

        var today = _clock.Today;
        var rows = await _sales.ReturnDecisionsAsync(new DateOnly(today.Year, today.Month, 1), today);
        _allDecisions.Clear();
        foreach (var row in rows)
        {
            _allDecisions.Add(new ReturnDecisionUiRow(row.NoteNumber, row.Description,
                row.Qty.ToString("0.###", CultureInfo.InvariantCulture), ReturnActionLabel(row.Action),
                Money(row.ScrapCost)));
        }
        ApplyDecisionFilter();

        ScrapTotalLabel = Money(rows.Sum(r => r.ScrapCost));
        RestockTotalLabel = rows.Count(r => r.Action != ReturnAction.Scrap)
            .ToString(CultureInfo.InvariantCulture);
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task CreateReturnAsync()
    {
        if (SelectedInvoice.Key == 0)
        {
            Show("اختار الفاتورة");
            return;
        }

        if (string.IsNullOrWhiteSpace(Reason))
        {
            Show("سبب المرتجع مطلوب");
            return;
        }

        var quantity = AllamErp.Shared.ArabicInput.TryNumber(Qty, out var parsedQty)
            ? parsedQty
            : 0m;
        var value = AllamErp.Shared.ArabicInput.TryNumber(Amount, out var parsedAmount)
            ? parsedAmount
            : 0m;

        if (quantity <= 0m || value <= 0m)
        {
            Show("الكمية والمبلغ لازم يكونوا أكبر من صفر");
            return;
        }

        var lines = new[]
        {
            new ReturnLineRequest(SelectedItem.Key == 0 ? null : SelectedItem.Key, SelectedItem.Value, quantity, value,
                Action)
        };

        var result = await _sales.CreateReturnWithQualityAsync(SelectedInvoice.Key, _clock.Today, Reason, lines);
        if (result.IsFailure)
        {
            Show(result.Error.Message);
            return;
        }

        Show($"اتعمل مرتجع {result.Value.NoteNumber} — مخزون {ArFormat.Number((result.Value.RestockedCost), "N2")} · تالف {ArFormat.Number((result.Value.ScrapCost), "N2")}");
        await LoadAsync();
    }

    private static string ReturnActionLabel(string action) => action switch
    {
        ReturnAction.Scrap => "تالف",
        ReturnAction.Rework => "إعادة تشغيل",
        _ => "يرجع مخزون"
    };

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}

public sealed record QuoteFollowUpUiRow(int Id, string Number, string Customer, string Phone, string Date,
    string NextFollowUp, string Status, string Total);

/// <summary>
/// بند ١٣٢ + ١٣٣ + ١٣٤: متابعة العروض بحالتها وميعادها، تحويلها لأمر تشغيل أو فاتورة مرة واحدة،
/// وطباعة عرض السعر الإنجليزي.
/// </summary>
public sealed partial class SalesQuoteFollowUpViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly IClock _clock;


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

    public SalesQuoteFollowUpViewModel(SalesService sales, IClock clock)
    {
        _sales = sales;
        _clock = clock;
    }

    public ObservableCollection<QuoteFollowUpUiRow> Rows { get; } = new();
    public ObservableCollection<QuoteEnLineUiRow> EnglishLines { get; } = new();

    private readonly List<QuoteFollowUpUiRow> _allRows = new();

    /// <summary>بحث محلي في القايمة — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    [ObservableProperty] private QuoteFollowUpUiRow? selected;
    [ObservableProperty] private string status = "sent";
    [ObservableProperty] private string nextFollowUp = string.Empty;
    [ObservableProperty] private string lostReason = string.Empty;
    [ObservableProperty] private string dueDate = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string countLabel = "0";

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    [RelayCommand]
    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        if (NextFollowUp.Length == 0) NextFollowUp = _clock.Today.AddDays(3).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        if (DueDate.Length == 0) DueDate = _clock.Today.AddDays(14).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        var rows = await _sales.QuotesToFollowUpAsync();
        _allRows.Clear();
        foreach (var row in rows)
        {
            _allRows.Add(new QuoteFollowUpUiRow(row.Id, row.Number, row.Customer, row.Phone ?? "—",
                row.QuoteDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                row.NextFollowUp?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—", row.StatusLabel, Money(row.Total)));
        }

        ApplySearch();
        CountLabel = rows.Count.ToString(CultureInfo.InvariantCulture);
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>بحث محلي بالرقم أو العميل أو التليفون أو الحالة — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Customer.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Phone.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private async Task UpdateStatusAsync()
    {
        if (Selected is null)
        {
            Show("اختار عرض من القائمة");
            return;
        }

        DateOnly? next = ArabicInput.TryDate(NextFollowUp, out var parsed) ? parsed : null;
        var result = await _sales.UpdateQuoteFollowUpAsync(Selected.Id, Status, next, LostReason);
        Show(result.IsFailure ? result.Error.Message : "تم تحديث حالة العرض");
        if (result.IsSuccess) await LoadAsync();
    }

    [RelayCommand]
    private async Task ConvertToOrderAsync()
    {
        if (Selected is null)
        {
            Show("اختار عرض من القائمة");
            return;
        }

        if (!ArabicInput.TryDate(DueDate, out var due))
        {
            Show("تاريخ التسليم لازم يكون بصيغة يوم/شهر/سنة");
            return;
        }

        var result = await _sales.ConvertQuoteToOrderAsync(Selected.Id, due);
        Show(result.IsFailure ? result.Error.Message : $"اتحول لأمر تشغيل {result.Value.OrderNumber}");
        if (result.IsSuccess) await LoadAsync();
    }

    [RelayCommand]
    private async Task LoadEnglishAsync()
    {
        if (Selected is null)
        {
            Show("اختار عرض من القائمة");
            return;
        }

        var data = await _sales.QuoteEnDataAsync(Selected.Id);
        if (data is null)
        {
            Show("العرض غير موجود");
            return;
        }

        EnglishLines.Clear();
        foreach (var line in data.Lines)
        {
            EnglishLines.Add(new QuoteEnLineUiRow(line.LineNo, line.Description,
                line.Qty.ToString("0.###", CultureInfo.InvariantCulture), Money(line.UnitPrice), Money(line.Total)));
        }

        Show($"عرض إنجليزي: {data.QuoteNumber} — الإجمالي {ArFormat.Number((data.Total), "N2")} (قالب LTR جاهز للطباعة)");
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}

public sealed record QuoteEnLineUiRow(int LineNo, string Description, string Qty, string UnitPrice, string Total);
