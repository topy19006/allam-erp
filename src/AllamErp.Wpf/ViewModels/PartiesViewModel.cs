using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class PartyRowItem
{
    public PartyRowItem(PartyRow row)
    {
        Id = row.Id;
        Code = row.Code;
        Name = row.Name;
        Phone = row.Phone;
        Address = row.Address;
        LastDocument = row.LastDocument;
        Balance = MoneyFormat.Amount(row.Balance);
        BalanceValue = row.Balance;
        BalanceSign = row.Balance > 0 ? "debit" : row.Balance < 0 ? "credit" : "zero";
        Initials = InitialsOf(row.Name);
        HasBalance = row.Balance != 0;
        Status = row.Balance > 0 ? "عليه مستحقات" : "منتظم";
        PillBackground = row.Balance > 0 ? "#F7E3DC" : "#EAF2ED";
        PillForeground = row.Balance > 0 ? "#A84A32" : "#0B4A38";
    }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public string Phone { get; }
    public string Address { get; }
    public string LastDocument { get; }
    public string Balance { get; }
    public decimal BalanceValue { get; }
    /// <summary>debit = عليه، credit = له، zero = مصفّر — بيتحكم في لون الرصيد.</summary>
    public string BalanceSign { get; }
    public string Initials { get; }
    public bool HasBalance { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }

    /// <summary>أول حرف من أول كلمتين — بيدخل في دايرة الأفاتار.</summary>
    private static string InitialsOf(string name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "؟";
        if (parts.Length == 1) return parts[0].Substring(0, Math.Min(2, parts[0].Length));
        return string.Concat(parts[0][0], parts[1][0]);
    }
}

/// <summary>Customers and suppliers list with balances and paging.</summary>
public sealed partial class PartiesViewModel : ObservableObject
{
    private const int PageSize = 12;

    private readonly PartiesQueryService _parties;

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
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private string title = "العملاء";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool onlyWithBalance;

    // ---- التصفية المتقدمة
    [ObservableProperty] private bool isAdvancedOpen;
    [ObservableProperty] private string minBalanceText = string.Empty;
    [ObservableProperty] private string maxBalanceText = string.Empty;
    [ObservableProperty] private bool withoutPhone;
    [ObservableProperty] private string advancedSummary = string.Empty;
    [ObservableProperty] private bool hasAdvanced;
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;
    [ObservableProperty] private string totalLabel = "0";
    [ObservableProperty] private string withBalanceLabel = "0";
    [ObservableProperty] private string balanceLabel = "0";
    [ObservableProperty] private string newPartyLabel = "عميل جديد";
    [ObservableProperty] private string customersTabLabel = "العملاء";
    [ObservableProperty] private string suppliersTabLabel = "الموردون";

    private int _page = 1;
    private int _total;

    private readonly AllamErp.Wpf.Services.ISupplierEditorDialog _supplierEditor;

    public PartiesViewModel(PartiesQueryService parties, AllamErp.Wpf.Services.ISupplierEditorDialog supplierEditor)
    {
        _parties = parties;
        _supplierEditor = supplierEditor;
    }

    public ObservableCollection<PartyRowItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var page = await _parties.LoadAsync(new PartiesFilter(Kind, SearchText, OnlyWithBalance, _page, PageSize,
                ParseAmount(MinBalanceText), ParseAmount(MaxBalanceText), WithoutPhone));
            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new PartyRowItem(row));

            _total = page.TotalCount;
            Title = Kind == "supplier" ? "الموردون" : "العملاء";
            NewPartyLabel = Kind == "supplier" ? "مورد جديد" : "عميل جديد";
            TotalLabel = page.Summary.Total.ToString("N0", CultureInfo.InvariantCulture);
            WithBalanceLabel = page.Summary.WithBalance.ToString("N0", CultureInfo.InvariantCulture);
            BalanceLabel = page.Summary.TotalBalance.ToString("N0", CultureInfo.InvariantCulture);
            Subtitle = $"{TotalLabel} {Title} · {WithBalanceLabel} عليهم مستحقات · إجمالي {BalanceLabel} ج.م";

            var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"عرض {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)}";
            IsEmpty = Rows.Count == 0;
            await LoadTabCountersAsync();
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>عدّاد كل تبويب: عدد العملاء وعدد الموردين مهما كان التبويب المفتوح.</summary>
    private async Task LoadTabCountersAsync()
    {
        try
        {
            var other = Kind == "supplier" ? "customer" : "supplier";
            var otherPage = await _parties.LoadAsync(new PartiesFilter(other, string.Empty, false, 1, 1));
            var customers = Kind == "customer" ? _total : otherPage.TotalCount;
            var suppliers = Kind == "supplier" ? _total : otherPage.TotalCount;
            CustomersTabLabel = "العملاء " + customers.ToString("N0", CultureInfo.InvariantCulture);
            SuppliersTabLabel = "الموردون " + suppliers.ToString("N0", CultureInfo.InvariantCulture);
        }
        catch
        {
            CustomersTabLabel = "العملاء";
            SuppliersTabLabel = "الموردون";
        }
    }

    public async Task SetKindAsync(string value)
    {
        Kind = value;
        _page = 1;
        await LoadAsync();
    }

    /// <summary>تعديل الطرف المختار من صف الجدول — بيفتح محرر المورد أو العميل حسب التاب.</summary>
    [RelayCommand]
    private async Task EditPartyAsync(int partyId)
    {
        var saved = _supplierEditor.Show(partyId, Kind);
        if (saved == true) await LoadAsync();
    }

    /// <summary>
    /// إضافة طرف من الشاشة. كان الزر بيفتح محرر المورد في كل التابات، فاللي عايز يضيف
    /// عميل من تاب العملاء كان بيضيف مورد بالغلط.
    /// </summary>
    [RelayCommand]
    private async Task NewPartyAsync()
    {
        var saved = _supplierEditor.Show(null, Kind);
        if (saved == true) await LoadAsync();
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
        if (_page >= pages) return;
        _page++;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (_page <= 1) return;
        _page--;
        await LoadAsync();
    }

    /// <summary>«تصدير» و«تصدير Excel» — كل الطرفين المطابقين للفلتر (مش الصفحة المعروضة بس).</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        var page = await _parties.LoadAsync(new PartiesFilter(Kind, SearchText, OnlyWithBalance, 1, 5000));

        var columns = new List<AllamErp.Infrastructure.Reporting.ExportColumn>
        {
            new("الكود", 0.9f),
            new("الاسم", 2.4f),
            new("الهاتف", 1.2f),
            new("العنوان", 2f),
            new("آخر مستند", 1.2f),
            new("الرصيد", 1.2f, true),
            new("الحالة", 1.2f)
        };

        var rows = page.Rows.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Code,
            row.Name,
            row.Phone ?? string.Empty,
            row.Address ?? string.Empty,
            row.LastDocument ?? string.Empty,
            row.Balance.ToString("N2", CultureInfo.InvariantCulture),
            row.Balance > 0 ? "عليه مستحقات" : row.Balance < 0 ? "له مستحقات" : "مصفّر"
        }).ToList();

        var summary = new[]
        {
            $"{Title}: {page.TotalCount.ToString("N0", CultureInfo.InvariantCulture)}",
            $"عليهم مستحقات: {page.Summary.WithBalance.ToString("N0", CultureInfo.InvariantCulture)}",
            $"إجمالي الأرصدة: {ArFormat.Number(page.Summary.TotalBalance, "N2")} ج.م"
        };

        var results = AllamErp.Wpf.Services.ScreenExporter.ExportAll(Title, columns, rows, summary);
        AllamErp.Wpf.Navigation.ShellNavigation.Toast(results.All(r => r.Ok)
            ? "اتحفظت 3 ملفات: Excel و PDF و Word"
            : results.First(r => !r.Ok).Message);
    }

    // فلتر الرصيد: «١٥٠» في مربع البحث لازم تلاقي، والخانة الفاضية معناها «مفيش فلتر» مش صفر.
    private static decimal? ParseAmount(string text) =>
        string.IsNullOrWhiteSpace(text) ? null
            : AllamErp.Shared.ArabicInput.TryNumber(text, out var value) ? value : null;

    /// <summary>زر «تصفية متقدمة»: بيفتح/بيقفل بانل الفلتر المتقدم.</summary>
    [RelayCommand]
    private void ToggleAdvanced() => IsAdvancedOpen = !IsAdvancedOpen;

    /// <summary>تطبيق فلتر الرصيد/التليفون — بيرجع للصفحة الأولى.</summary>
    [RelayCommand]
    private async Task ApplyAdvancedAsync()
    {
        HasAdvanced = ParseAmount(MinBalanceText) is not null || ParseAmount(MaxBalanceText) is not null || WithoutPhone;
        AdvancedSummary = HasAdvanced
            ? $"مفلتر متقدم: {(ParseAmount(MinBalanceText) is decimal min ? $"من {(min).ToString("N0", CultureInfo.InvariantCulture)} " : string.Empty)}" +
              $"{(ParseAmount(MaxBalanceText) is decimal max ? $"لـ {(max).ToString("N0", CultureInfo.InvariantCulture)} " : string.Empty)}" +
              $"{(WithoutPhone ? "· من غير تليفون" : string.Empty)}"
            : string.Empty;

        _page = 1;
        await LoadAsync();
    }

    /// <summary>مسح الفلتر المتقدم بس — البحث و«عليه مستحقات» بيفضلوا زي ما هما.</summary>
    [RelayCommand]
    private async Task ClearAdvancedAsync()
    {
        MinBalanceText = string.Empty;
        MaxBalanceText = string.Empty;
        WithoutPhone = false;
        HasAdvanced = false;
        AdvancedSummary = string.Empty;
        _page = 1;
        await LoadAsync();
    }

    /// <summary>
    /// فلتر شغال فعلاً — عشان الحالة الفاضية ما تقولش «مفيش نتائج للبحث» على نظام مفيهوش أطراف أصلًا.
    /// </summary>
    public bool HasFilter => !string.IsNullOrWhiteSpace(SearchText) || OnlyWithBalance || HasAdvanced;

    /// <summary>نص زرار الحالة الفاضية — فاضي لما مفيش فلتر، فالزرار يختفي.</summary>
    public string ClearFilterText => HasFilter ? "امسح الفلتر" : string.Empty;

    private void NotifyFilterState()
    {
        OnPropertyChanged(nameof(HasFilter));
        OnPropertyChanged(nameof(ClearFilterText));
    }

    /// <summary>بند ٢٩: زر «امسح الفلتر» في حالة «مفيش نتائج للفلتر ده».</summary>
    [RelayCommand]
    private void ClearFilter()
    {
        SearchText = string.Empty;
        OnlyWithBalance = false;
        MinBalanceText = string.Empty;
        MaxBalanceText = string.Empty;
        WithoutPhone = false;
        HasAdvanced = false;
        AdvancedSummary = string.Empty;
        _ = ReloadAsync();
    }

    private readonly AllamErp.Wpf.Services.Debouncer _searchDebounce = new();

    /// <summary>بند ٨٢: تأخير ٢٠٠ مللي + حد أدنى حرفين قبل ما البحث يشغّل استعلام.</summary>
    partial void OnSearchTextChanged(string value)
    {
        NotifyFilterState();
        if (value.Length > 0 && value.Length < AllamErp.Wpf.Services.Debouncer.MinimumLength) return;
        _searchDebounce.Run(() => ReloadAsync());
    }

    partial void OnOnlyWithBalanceChanged(bool value)
    {
        NotifyFilterState();
        _ = ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }
}
