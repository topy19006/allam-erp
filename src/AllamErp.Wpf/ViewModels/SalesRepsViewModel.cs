using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record RepUiRow(int Id, string Code, string Name, string Phone, string Pct, string State);

public sealed record CommissionUiRow(int RepId, string Code, string Name, string Pct, int Invoices, string NetSales,
    string Commission, string Posted, string Paid);

/// <summary>
/// بند ١٣١: مندوبين وعمولات — تعريف المندوب ونسبته، تقرير العمولات الشهري،
/// ترحيلها قيد واحد، وصرفها من الخزنة مرة واحدة.
/// </summary>
public sealed partial class SalesRepsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    // أوامر حفظ متعددة (PostCommissionsCommand, SaveRepCommand) — مفيش «احفظ» واحد،
    // فالسؤال بيبقى اتجاهل/رجوع بس. البصمة بتغطي كل الخانات.
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SalesService _sales;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public SalesRepsViewModel(SalesService sales, IAppDbContext db, IClock clock)
    {
        _sales = sales;
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<RepUiRow> Reps { get; } = new();
    public ObservableCollection<CommissionUiRow> Commissions { get; } = new();
    public ObservableCollection<KeyValuePair<int, string>> CashBoxes { get; } = new();

    [ObservableProperty] private RepUiRow? selectedRep;
    [ObservableProperty] private string code = string.Empty;
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string phone = string.Empty;
    [ObservableProperty] private string commissionPct = "0";
    private static readonly string[] MonthNames =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private KeyValuePair<int, string> selectedCashBox;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string totalCommissionLabel = "0.00";

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private readonly List<RepUiRow> _allReps = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRepFilter();

    /// <summary>بحث في المندوبين بالاسم أو الكود أو التليفون — من غير إعادة تحميل.</summary>
    private void ApplyRepFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Reps.Clear();
        foreach (var row in _allReps)
        {
            if (term.Length == 0
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Phone.Contains(term, StringComparison.OrdinalIgnoreCase))
                Reps.Add(row);
        }
    }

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var today = _clock.Today;
        // الشهر بصيغة عربية مقروءة — كان «2026-12» ISO وسط شاشة كل تواريخها dd/MM/yyyy.
        // اسم الشهر من لستة عربية والسنة أرقام غربية زي باقي الشاشات (مش ar-EG لأنها بتطلع أرقام هندية).
        MonthLabel = $"{MonthNames[today.Month - 1]} {today.Year}";

        var reps = await _sales.ListRepsAsync();
        _allReps.Clear();
        foreach (var rep in reps)
        {
            _allReps.Add(new RepUiRow(rep.Id, rep.Code, rep.Name, rep.Phone ?? "—", ArFormat.Percent(rep.CommissionPct, "0.##"),
                rep.IsActive ? "نشط" : "موقوف"));
        }
        ApplyRepFilter();

        var report = await _sales.CommissionReportAsync(today.Year, today.Month);
        Commissions.Clear();
        foreach (var row in report)
        {
            Commissions.Add(new CommissionUiRow(row.RepId, row.Code, row.Name, ArFormat.Percent(row.CommissionPct, "0.##"),
                row.Invoices, Money(row.NetSales), Money(row.Commission), Money(row.Posted), Money(row.Paid)));
        }

        TotalCommissionLabel = Money(report.Sum(r => r.Commission));

        if (CashBoxes.Count == 0)
        {
            var boxes = await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Id)
                .Select(b => new { b.Id, b.Name }).ToListAsync();
            foreach (var box in boxes) CashBoxes.Add(new KeyValuePair<int, string>(box.Id, box.Name));
            if (CashBoxes.Count > 0) SelectedCashBox = CashBoxes[0];
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task SaveRepAsync()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            Show("اسم المندوب مطلوب");
            return;
        }

        var pct = AllamErp.Shared.ArabicInput.TryNumber(CommissionPct, out var parsed) ? parsed : 0m;

        var result = await _sales.SaveRepAsync(SelectedRep?.Id, Code, Name, Phone, pct);
        Show(result.IsFailure ? result.Error.Message : "تم حفظ بيانات المندوب");
        if (result.IsSuccess)
        {
            Name = string.Empty;
            Code = string.Empty;
            Phone = string.Empty;
            CommissionPct = "0";
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task PostCommissionsAsync()
    {
        var today = _clock.Today;
        var result = await _sales.PostCommissionsAsync(today.Year, today.Month, today);
        Show(result.IsFailure ? result.Error.Message : $"اترحّلت عمولات بقيمة {ArFormat.Number((result.Value), "N2")}");
        if (result.IsSuccess) await LoadAsync();
    }

    [RelayCommand]
    private async Task PayCommissionsAsync()
    {
        if (SelectedCashBox.Key == 0)
        {
            Show("اختار الخزنة اللي هتتصرف منها العمولات");
            return;
        }

        var today = _clock.Today;
        var result = await _sales.PayCommissionsAsync(today.Year, today.Month, today, SelectedCashBox.Key);
        Show(result.IsFailure ? result.Error.Message : $"اتصرفت عمولات بقيمة {ArFormat.Number((result.Value), "N2")}");
        if (result.IsSuccess) await LoadAsync();
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
