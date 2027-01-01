using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Shared;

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
        TotalLabel = MoneyFormat.Amount(row.Total);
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

    /// <summary>سبب رفض السطر أو null — زي تحقق سطور الفاتورة بالظبط.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Description)) return null;   // السطر الفاضي بيتشال أصلاً

        if (!AllamErp.Shared.ArabicInput.TryNumber(Qty, out var qty)) return "الكمية مش رقم";
        if (qty <= 0m) return "الكمية لازم تكون أكبر من صفر";
        if (!AllamErp.Shared.ArabicInput.TryNumber(UnitPrice, out var price)) return "السعر مش رقم";
        if (price < 0m) return "السعر مايكونش بالسالب";
        if (!AllamErp.Shared.ArabicInput.TryNumber(VatPct, out var vat)) return "نسبة الضريبة مش رقم";
        if (vat is < 0m or > 100m) return "نسبة الضريبة بين 0 و100";
        return null;
    }
}

/// <summary>
/// عروض الأسعار: عرض بصلاحية، وتحويله لفاتورة بنفس السعر بضغطة.
/// </summary>
public sealed partial class QuotesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SalesService _sales;
    private readonly IAppDbContext _db;
    private readonly AllamErp.Wpf.Services.DocumentShareService? _share;
    [ObservableProperty] private string printMessage = string.Empty;
    [ObservableProperty] private QuoteRowItem? selectedRow;

    [ObservableProperty] private PartyPick? selectedCustomer;
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string validUntil = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private QuoteRowItem? selectedQuote;
    [ObservableProperty] private string selectedQuoteLines = "اختار عرض سعر لعرض سطوره";

    public QuotesViewModel(SalesService sales, IAppDbContext db,
        AllamErp.Application.Services.SettingsService settings)
    {
        _sales = sales;
        _db = db;
        _share = new AllamErp.Wpf.Services.DocumentShareService(settings);
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-3).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ValidUntil = today.AddDays(14).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Lines.Add(new QuoteLineDraft());
    }

    public ObservableCollection<PartyPick> Customers { get; } = new();
    public ObservableCollection<QuoteRowItem> Rows { get; } = new();
    public ObservableCollection<QuoteLineDraft> Lines { get; } = new();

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
        var completed = false;
        BeginLoadVisual();
    try
    {
        Customers.Clear();
        foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                     .Take(300).Select(c => new { c.Id, c.Name }).ToListAsync())
            Customers.Add(new PartyPick(customer.Id, customer.Name));

        SelectedCustomer ??= Customers.FirstOrDefault();
        await RefreshAsync();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    [RelayCommand]
    private void AddLine() => Lines.Add(new QuoteLineDraft());

    [RelayCommand]
    private void RemoveLine(QuoteLineDraft? line)
    {
        if (line is not null && Lines.Count > 1) Lines.Remove(line);
    }

    private readonly List<QuoteRowItem> _allQuotes = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyQuoteFilter();

    /// <summary>بحث في العروض بالرقم أو اسم العميل — من غير إعادة تحميل.</summary>
    private void ApplyQuoteFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allQuotes)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var quotes = await _sales.ListQuotesAsync(ParseDate(FromDate, today.AddMonths(-3)), ParseDate(ToDate, today));
        _allQuotes.Clear();
        foreach (var quote in quotes) _allQuotes.Add(new QuoteRowItem(quote));
        ApplyQuoteFilter();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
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

        // نفس تحقق الفاتورة: أي سطر فيه نص مش رقم بيتوقف برسالة بتقول رقم السطر
        // بدل ما يتحوّل صفر والخدمة ترد برسالة عامة عن الكمية.
        for (var i = 0; i < Lines.Count; i++)
        {
            var problem = Lines[i].Validate();
            if (problem is null) continue;
            Message = $"السطر {i + 1}: {problem}";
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

        Message = result.IsSuccess ? $"عرض السعر {result.Value.QuoteNumber} اتعمل بإجمالي {ArFormat.Number((result.Value.Total), "N2")}"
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
                             string.Join(" | ", detail.Lines.Select(l => $"{l.Description} × {(l.Qty).ToString("N0", CultureInfo.InvariantCulture)} = {(l.Total).ToString("N2", CultureInfo.InvariantCulture)}"));
    }

    private static decimal ParseDecimal(string value) =>
        ArabicInput.TryNumber(value, out var parsed) ? parsed : 0m;

    /// <summary>قالب عرض سعر جاهز للإرسال: شروط وأحكام ومدة صلاحية وأرقام صفحات (بند ١١٧).</summary>
    [RelayCommand]
    private async Task PrintQuoteAsync()
    {
        if (_share is null)
        {
            PrintMessage = "تعذر تجهيز الطباعة";
            return;
        }

        var row = SelectedRow;
        if (row is null)
        {
            PrintMessage = "اختار عرض سعر من الجدول الأول";
            return;
        }

        var detail = await _sales.QuoteDetailAsync(row.Id);
        if (detail is null)
        {
            PrintMessage = "العرض مش موجود";
            return;
        }

        var lines = detail.Lines.Select(l => new[]
        {
            l.LineNo.ToString(CultureInfo.InvariantCulture), l.Description,
            QtyFormat.Value(l.Qty), l.UnitPrice.ToString("N2", CultureInfo.InvariantCulture),
            l.Total.ToString("N2", CultureInfo.InvariantCulture)
        }).ToList();

        var sections = new List<AllamErp.Infrastructure.Reporting.ExportSection>
        {
            new("بيانات العرض", new[]
            {
                new AllamErp.Infrastructure.Reporting.ExportColumn("البيان", 1f),
                new AllamErp.Infrastructure.Reporting.ExportColumn("القيمة", 1f)
            }, new[]
            {
                new[] { "رقم العرض", detail.Number },
                new[] { "التاريخ", detail.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) },
                new[] { "العميل", detail.CustomerName },
                new[] { "صالحة حتى", detail.ValidUntil?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "بدون" },
                new[] { "الحالة", detail.Status == "invoiced" ? "تحوّل لفاتورة" : "ساري" }
            }, Array.Empty<string>()),
            new("السطور", new[]
            {
                new AllamErp.Infrastructure.Reporting.ExportColumn("#", 0.4f, true),
                new AllamErp.Infrastructure.Reporting.ExportColumn("الوصف", 3f),
                new AllamErp.Infrastructure.Reporting.ExportColumn("الكمية", 0.8f, true),
                new AllamErp.Infrastructure.Reporting.ExportColumn("سعر الوحدة", 1f, true),
                new AllamErp.Infrastructure.Reporting.ExportColumn("الإجمالي", 1f, true)
            }, lines, Array.Empty<string>()),
            new("الشروط والأحكام", new[]
            {
                new AllamErp.Infrastructure.Reporting.ExportColumn("البند", 1f)
            }, new[]
            {
                new[] { "الأسعار بالجنيه المصري وغير شاملة ضريبة القيمة المضافة إلا لو مكتوب غير كده." },
                new[] { "العرض ساري حتى التاريخ المذكور، وبعد كده الأسعار قابلة للتغيير." },
                new[] { "مدة التنفيذ تبدأ من تاريخ استلام مقدم الأمر واعتماد التصميم." },
                new[] { "أي تعديل في التصميم أو الكميات بعد الاعتماد بيغيّر السعر والمدة." },
                new[] { "الدفع: 50٪ مقدم و50٪ عند التسليم، إلا لو فيه اتفاق مكتوب غير كده." }
            }, Array.Empty<string>()),
            new("الإجمالي", new[]
            {
                new AllamErp.Infrastructure.Reporting.ExportColumn("البيان", 1f),
                new AllamErp.Infrastructure.Reporting.ExportColumn("القيمة", 1f, true)
            }, new[]
            {
                new[] { "الإجمالي", ArFormat.Number(detail.Total, "N2") }
            }, Array.Empty<string>())
        };

        var path = AllamErp.Wpf.Services.DocumentShareService.PrintPathFor($"عرض-سعر-{detail.Number}");
        PrintMessage = await _share.ExportPdfAsync($"عرض سعر {detail.Number}", detail.CustomerName, sections, false, path);
        AllamErp.Wpf.Services.DocumentShareService.Open(path);
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}
