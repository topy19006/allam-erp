using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر شاشة الائتمان: عميل برصيده ومتأخراته وحالته.</summary>
public sealed record CreditBoardUiRow(int CustomerId, string Code, string Name, string Phone, string Balance,
    string Limit, string Overdue, string Days, string State, bool IsOnHold, string HoldReason);

/// <summary>سطر تذكير تحصيل جاهز للإرسال.</summary>
public sealed record ReminderUiRow(int CustomerId, string Name, string Phone, string Overdue, string Bucket,
    string Message, string LastContact);

/// <summary>سطر كشف حساب شهري.</summary>
public sealed record StatementUiRow(int CustomerId, string Name, string Phone, string Balance, string OpenInvoices,
    string Message, string LastSent);

/// <summary>
/// بند ١٢٥ + ١٢٩ + ١٣٨: حد الائتمان وأيام السماح ووقف العميل المتأخر بموافقة تجاوز،
/// تذكيرات التحصيل ٣٠/٦٠/٩٠ بمحتوى جاهز وسجل تواصل، وكشوف الحساب الشهرية بسجل إرسال.
/// </summary>
public sealed partial class SalesCreditViewModel : ObservableObject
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

    public SalesCreditViewModel(SalesService sales, IClock clock)
    {
        _sales = sales;
        _clock = clock;
    }

    public ObservableCollection<CreditBoardUiRow> Rows { get; } = new();
    public ObservableCollection<ReminderUiRow> Reminders { get; } = new();
    public ObservableCollection<StatementUiRow> Statements { get; } = new();

    [ObservableProperty] private CreditBoardUiRow? selected;
    [ObservableProperty] private ReminderUiRow? selectedReminder;
    [ObservableProperty] private string holdReason = string.Empty;
    [ObservableProperty] private string contactResult = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;

    [ObservableProperty] private string overdueTotalLabel = "0.00";
    [ObservableProperty] private string blockedCountLabel = "0";
    [ObservableProperty] private string remindersCountLabel = "0";
    [ObservableProperty] private string statementsCountLabel = "0";
    [ObservableProperty] private string todayLabel = string.Empty;

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private readonly List<CreditBoardUiRow> _allBoard = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyBoardFilter();

    /// <summary>بحث في لوحة الائتمان بالكود أو الاسم أو التليفون — من غير إعادة تحميل.</summary>
    private void ApplyBoardFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allBoard)
        {
            if (term.Length == 0
                || row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Phone.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        TodayLabel = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        var board = await _sales.CreditBoardAsync();

        _allBoard.Clear();
        foreach (var row in board)
        {
            _allBoard.Add(new CreditBoardUiRow(row.CustomerId, row.Code, row.Name, row.Phone ?? "—", Money(row.Balance),
                row.CreditLimit <= 0m ? "بدون حد" : Money(row.CreditLimit), Money(row.Overdue),
                row.WorstOverdueDays <= 0 ? "—" : row.WorstOverdueDays.ToString(CultureInfo.InvariantCulture),
                row.State, row.IsOnHold, row.HoldReason ?? string.Empty));
        }
        ApplyBoardFilter();

        OverdueTotalLabel = Money(board.Sum(r => r.Overdue));
        BlockedCountLabel = board.Count(r => r.IsOnHold).ToString(CultureInfo.InvariantCulture);

        var reminders = await _sales.CollectionRemindersAsync();
        RemindersCountLabel = reminders.Count.ToString(CultureInfo.InvariantCulture);
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task ToggleHoldAsync()
    {
        if (Selected is null)
        {
            Show("اختار عميل من القائمة الأول");
            return;
        }

        var hold = !Selected.IsOnHold;
        var result = await _sales.SetCustomerHoldAsync(Selected.CustomerId, hold, hold ? HoldReason : null);
        if (result.IsFailure)
        {
            Show(result.Error.Message);
            return;
        }

        Show(hold ? $"تم وقف العميل «{Selected.Name}»" : $"تم فك وقف العميل «{Selected.Name}»");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task LoadRemindersAsync()
    {
        var rows = await _sales.CollectionRemindersAsync();
        Reminders.Clear();
        foreach (var row in rows)
        {
            Reminders.Add(new ReminderUiRow(row.CustomerId, row.Name, row.Phone ?? "—", Money(row.Overdue),
                row.Bucket, row.Message,
                row.LastContact is null ? "مفيش تواصل مسجّل" : row.LastContact.Value.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)));
        }

        RemindersCountLabel = rows.Count.ToString(CultureInfo.InvariantCulture);
        Show(rows.Count == 0 ? "مفيش عملاء محتاجين تذكير النهاردة" : $"اتحمّل {rows.Count} تذكير جاهز");
    }

    [RelayCommand]
    private async Task LoadStatementsAsync()
    {
        var today = _clock.Today;
        var rows = await _sales.MonthlyStatementBatchAsync(today.Year, today.Month);

        Statements.Clear();
        foreach (var row in rows)
        {
            Statements.Add(new StatementUiRow(row.CustomerId, row.Name, row.Phone ?? "—", Money(row.Balance),
                row.OpenInvoices.ToString(CultureInfo.InvariantCulture), row.Message,
                row.LastSentOn is null ? "لسه مااتبعتش" : row.LastSentOn.Value.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)));
        }

        StatementsCountLabel = rows.Count.ToString(CultureInfo.InvariantCulture);
        Show(rows.Count == 0 ? "مفيش عملاء عليهم أرصدة في الشهر ده" : $"اتحمّل {rows.Count} كشف حساب");
    }

    [RelayCommand]
    private async Task RecordContactAsync()
    {
        if (SelectedReminder is null)
        {
            Show("اختار تذكير من القائمة");
            return;
        }

        var result = await _sales.RecordCollectionContactAsync(SelectedReminder.CustomerId, "call",
            string.IsNullOrWhiteSpace(ContactResult) ? "تم التواصل" : ContactResult,
            null, _clock.Today.AddDays(7));

        Show(result.IsFailure ? result.Error.Message : $"اتسجل التواصل مع «{SelectedReminder.Name}»");
        if (result.IsSuccess)
        {
            ContactResult = string.Empty;
            await LoadRemindersAsync();
        }
    }

    [RelayCommand]
    private async Task MarkStatementSentAsync()
    {
        if (Selected is null)
        {
            Show("اختار عميل من قائمة الائتمان");
            return;
        }

        var result = await _sales.MarkStatementSentAsync(Selected.CustomerId, _clock.Today, "whatsapp");
        Show(result.IsFailure ? result.Error.Message : $"اتسجل إرسال كشف الحساب لـ«{Selected.Name}»");
        if (result.IsSuccess) await LoadStatementsAsync();
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
