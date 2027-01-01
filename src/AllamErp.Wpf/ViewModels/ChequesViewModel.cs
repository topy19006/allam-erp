using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class ChequeItem
{
    public ChequeItem(ChequeRow row)
    {
        Id = row.Id;
        Number = row.ChequeNumber;
        Direction = row.DirectionTitle;
        Bank = row.BankName ?? "—";
        Due = row.DueDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        DueDate = row.DueDate;
        IsPending = row.Status == "pending";
        AmountValue = row.Amount;
        PartyId = row.PartyId;
        Amount = MoneyFormat.Amount(row.Amount);
        Status = row.StatusTitle;
        Party = row.PartyName ?? "—";
        Box = row.CashBoxName ?? "—";
        Days = row.IsOverdue ? $"متأخر {Math.Abs(row.DaysToDue)} يوم" :
            row.DaysToDue == 0 ? "مستحق النهاردة" : $"باقي {row.DaysToDue} يوم";
        DueKind = row.IsOverdue ? "overdue"
            : row.DaysToDue <= 0 ? "today"
            : row.DaysToDue <= 7 ? "soon"
            : "later";
        IsNear = DueKind is "overdue" or "today" or "soon";
    }

    /// <summary>بند ١٣٦: شارة على الشيك القريب — متأخر / النهاردة / خلال أسبوع.</summary>
    public string DueKind { get; }
    public bool IsNear { get; }

    public int Id { get; }
    public string Number { get; }
    public string Direction { get; }
    public string Bank { get; }
    public string Due { get; }
    public string Amount { get; }
    public decimal AmountValue { get; }
    public int? PartyId { get; }
    public string Status { get; }
    public string Party { get; }
    public string Box { get; }
    public string Days { get; }
    public DateOnly DueDate { get; }
    public bool IsPending { get; }
}

/// <summary>بند ١٣٦: يوم في تقويم الاستحقاق — العدد اللي مستحق فيه.</summary>
public sealed class ChequeDayItem
{
    public ChequeDayItem(DateOnly date, int count, bool isToday)
    {
        Count = count;
        HasItems = count > 0;
        DayLabel = date.ToString("dd/MM", CultureInfo.InvariantCulture);
        WeekdayLabel = date.DayOfWeek switch
        {
            DayOfWeek.Saturday => "سبت",
            DayOfWeek.Sunday => "حد",
            DayOfWeek.Monday => "اثنين",
            DayOfWeek.Tuesday => "ثلاثاء",
            DayOfWeek.Wednesday => "أربع",
            DayOfWeek.Thursday => "خميس",
            _ => "جمعة"
        };
        IsToday = isToday;
    }

    public string DayLabel { get; }
    public string WeekdayLabel { get; }
    public int Count { get; }
    public bool HasItems { get; }
    public bool IsToday { get; }
}

/// <summary>سجل الشيكات: وارد وصادر، استحقاق وحالة، وتنبيه قبل الاستحقاق.</summary>
public sealed partial class ChequesViewModel : ObservableObject
{
    private readonly ChequeService _cheques;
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
    [ObservableProperty] private string directionFilter = string.Empty;
    [ObservableProperty] private string statusFilter = string.Empty;
    [ObservableProperty] private string dueSoonLabel = "0";
    [ObservableProperty] private string newNumber = string.Empty;
    [ObservableProperty] private string newDirection = "in";
    [ObservableProperty] private string newBank = string.Empty;
    [ObservableProperty] private string newDue = string.Empty;
    [ObservableProperty] private string newAmount = string.Empty;
    [ObservableProperty] private int newCashBoxId;
    [ObservableProperty] private ChequeItem? selected;

    public ChequesViewModel(ChequeService cheques, IAppDbContext db, IClock clock)
    {
        _cheques = cheques;
        _db = db;
        _clock = clock;
        NewDue = _clock.Today.AddDays(30).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<ChequeItem> Rows { get; } = new();

    /// <summary>كل الشيكات المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<ChequeItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش شيكات».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في الشيكات بالرقم أو البنك أو الطرف أو الحالة — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Bank.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Party.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Box.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Direction.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Due.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Amount.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>بند ١٣٦: تقويم صغير للاستحقاقات (١٤ يوم جاي).</summary>
    public ObservableCollection<ChequeDayItem> DueCalendar { get; } = new();
    public ObservableCollection<OptionItem> Boxes { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Boxes.Clear();
            foreach (var box in await _db.CashBoxes.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync())
            {
                Boxes.Add(new OptionItem(box.Id, box.Name));
            }

            if (NewCashBoxId == 0) NewCashBoxId = Boxes.FirstOrDefault()?.Id ?? 0;

            var rows = await _cheques.ListAsync(
                string.IsNullOrWhiteSpace(DirectionFilter) ? null : DirectionFilter,
                string.IsNullOrWhiteSpace(StatusFilter) ? null : StatusFilter,
                _clock.Today.AddMonths(-6), _clock.Today.AddMonths(6));

            _allRows.Clear();
            foreach (var row in rows) _allRows.Add(new ChequeItem(row));
            ApplyFilter();

            DueSoonLabel = (await _cheques.DueSoonAsync(7)).Count.ToString(CultureInfo.InvariantCulture);

            // بند ١٣٦: تقويم استحقاقات الأسبوعين الجايين
            DueCalendar.Clear();
            var start = _clock.Today;
            for (var offset = 0; offset < 14; offset++)
            {
                var day = start.AddDays(offset);
                var count = _allRows.Count(r => r.IsPending && r.DueDate == day);
                DueCalendar.Add(new ChequeDayItem(day, count, offset == 0));
            }
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (!DateOnly.TryParseExact(NewDue, AppDate.AcceptedFormats, out var due))
        {
            StatusMessage = "تاريخ الاستحقاق بصيغة يوم/شهر/سنة";
            return;
        }

        if ((string.IsNullOrWhiteSpace(NewAmount) || !AllamErp.Shared.ArabicInput.TryNumber(NewAmount, out var amount)))
        {
            StatusMessage = "القيمة مش رقم صحيح";
            return;
        }

        var result = await _cheques.RegisterAsync(NewNumber, NewDirection, NewBank, due, amount, null, null,
            NewCashBoxId == 0 ? null : NewCashBoxId, null);

        StatusMessage = result.IsSuccess ? $"اتسجل شيك {NewNumber}" : result.Error.Message;
        if (result.IsSuccess)
        {
            NewNumber = string.Empty;
            NewAmount = string.Empty;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task CollectAsync(ChequeItem? row)
    {
        if (row is null) return;
        var result = await _cheques.ChangeStatusAsync(row.Id, ChequeStatus.Collected, _clock.Today);
        StatusMessage = result.IsSuccess ? $"اتحصل شيك {row.Number}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ReturnAsync(ChequeItem? row)
    {
        if (row is null) return;
        var result = await _cheques.ChangeStatusAsync(row.Id, ChequeStatus.Returned, _clock.Today);
        StatusMessage = result.IsSuccess ? $"اتسجل ارتجاع شيك {row.Number}" : result.Error.Message;
        await LoadAsync();
    }

    /// <summary>
    /// بند ١٤٦: الشيك المحصّل بيعرض سند التحصيل اللي اترحّل معاه — عرض وطباعة بس.
    /// مفيش سند جديد بيتفتح، عشان التحصيل نفسه بيرحّل قيده ومحدش يترحّل مرتين.
    /// </summary>
    [RelayCommand]
    private async Task CollectionVoucherAsync(ChequeItem? row)
    {
        if (row is null) return;
        if (row.Status != "محصّل")
        {
            StatusMessage = "سند التحصيل بيتعرض بعد تحصيل الشيك بس.";
            return;
        }

        var entry = await _cheques.CollectionEntryAsync(row.Id);
        if (entry is null)
        {
            StatusMessage = "مفيش قيد تحصيل مسجل للشيك ده.";
            return;
        }

        AllamErp.Wpf.Views.CollectionVoucherWindow.ShowFor(entry, System.Windows.Application.Current?.MainWindow);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
