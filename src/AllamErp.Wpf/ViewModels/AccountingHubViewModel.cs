using System.Globalization;
using System.Collections.ObjectModel;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class HubEntryItem
{
    public HubEntryItem(AccountingHubEntry entry)
    {
        Id = entry.Id;
        Number = entry.Number;
        Date = entry.DateLabel;
        Description = string.IsNullOrWhiteSpace(entry.Description) ? "—" : entry.Description!;
        Type = entry.TypeLabel;
        Amount = MoneyFormat.Amount(entry.Amount);
        Status = entry.IsPosted ? "مرحّل" : "مسودة";
        IsDraft = !entry.IsPosted;
    }

    public int Id { get; }
    public string Number { get; }
    public string Date { get; }
    public string Description { get; }
    public string Type { get; }
    public string Amount { get; }
    public string Status { get; }
    public bool IsDraft { get; }
}

public sealed class HubAlertItem
{
    public HubAlertItem(AccountingHubAlert alert)
    {
        Title = alert.Title;
        Detail = alert.Detail;
        ScreenKey = alert.ScreenKey;
        Kind = alert.Kind;
    }

    public string Title { get; }
    public string Detail { get; }
    public string ScreenKey { get; }
    public string Kind { get; }
    public bool IsDanger => Kind == "danger";
    public bool IsWarning => Kind == "warning";
    public bool IsInfo => Kind == "info";
}

/// <summary>
/// أول شاشة في قسم الحسابات: أرصدة الدفاتر، صافي الشهر، واللي محتاج تصرف — ومعاها مداخل
/// لكل شاشة في القسم عشان المحاسب ميحتاجش يدور في القائمة.
/// </summary>
public sealed partial class AccountingHubViewModel : ObservableObject
{
    private readonly AccountingSectionService _section;
    private readonly IClock _clock;

    public AccountingHubViewModel(AppDbContext db, AccountingService accounting, JournalPostingService posting,
        IAuditWriter audit, ICurrentUser user, IClock clock)
    {
        _section = new AccountingSectionService(db, accounting, posting, audit, user, clock);
        _clock = clock;
    }

    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string cashLabel = "—";
    [ObservableProperty] private string receivableLabel = "—";
    [ObservableProperty] private string payableLabel = "—";
    [ObservableProperty] private string vatLabel = "—";
    [ObservableProperty] private string inventoryLabel = "—";
    [ObservableProperty] private string revenueLabel = "—";
    [ObservableProperty] private string expenseLabel = "—";
    [ObservableProperty] private string profitLabel = "—";
    [ObservableProperty] private string assetsLabel = "—";
    [ObservableProperty] private string liabilitiesLabel = "—";
    [ObservableProperty] private string trialLabel = "متوازن";
    [ObservableProperty] private string trialDetail = string.Empty;
    [ObservableProperty] private bool trialBalanced = true;
    [ObservableProperty] private string accountsLabel = "—";
    [ObservableProperty] private string postedLabel = "—";
    [ObservableProperty] private string draftsLabel = "—";
    [ObservableProperty] private string periodLabel = string.Empty;
    [ObservableProperty] private bool isLoading;

    public ObservableCollection<HubEntryItem> RecentEntries { get; } = new();
    public ObservableCollection<HubAlertItem> Alerts { get; } = new();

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
        IsLoading = true;
        try
        {
            var today = _clock.Today;
            var snapshot = await _section.HubAsync(today);

            CashLabel = MoneyFormat.Amount(snapshot.CashAndBank);
            ReceivableLabel = MoneyFormat.Amount(snapshot.Receivable);
            PayableLabel = MoneyFormat.Amount(snapshot.Payable);
            VatLabel = MoneyFormat.Amount(snapshot.VatDue);
            InventoryLabel = MoneyFormat.Amount(snapshot.InventoryValue);
            RevenueLabel = MoneyFormat.Amount(snapshot.MonthRevenue);
            ExpenseLabel = MoneyFormat.Amount(snapshot.MonthExpense);
            ProfitLabel = MoneyFormat.Amount(snapshot.MonthProfit);
            AssetsLabel = MoneyFormat.Amount(snapshot.TotalAssets);
            LiabilitiesLabel = MoneyFormat.Amount(snapshot.TotalLiabilities);

            TrialBalanced = snapshot.IsBalanced;
            TrialLabel = snapshot.IsBalanced ? "متوازن" : "فيه فرق";
            TrialDetail = snapshot.IsBalanced
                ? $"مدين {MoneyFormat.Amount(snapshot.TrialDebit)} = دائن {MoneyFormat.Amount(snapshot.TrialCredit)}"
                : $"فرق {MoneyFormat.Amount(Math.Abs(snapshot.TrialDifference))} ج.م بين المدين والدائن";

            AccountsLabel = snapshot.AccountCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            PostedLabel = snapshot.PostedThisMonth.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            DraftsLabel = snapshot.DraftCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            Subtitle = $"أرصدة الدفاتر لحد {today:dd/MM/yyyy} · {(snapshot.LeafAccountCount).ToString("N0", CultureInfo.InvariantCulture)} حساب فرعي";
            PeriodLabel = $"شهر {today:MM/yyyy}";

            RecentEntries.Clear();
            foreach (var entry in snapshot.RecentEntries) RecentEntries.Add(new HubEntryItem(entry));

            Alerts.Clear();
            foreach (var alert in snapshot.Alerts) Alerts.Add(new HubAlertItem(alert));
        }
        finally
        {
            IsLoading = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>فتح شاشة من القسم — كل الأزرار بتمر من هنا.</summary>
    [RelayCommand]
    private static void Open(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key)) ShellNavigation.Show(key!);
    }
}
