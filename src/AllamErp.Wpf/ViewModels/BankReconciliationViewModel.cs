using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class ReconciliationItem
{
    public ReconciliationItem(ReconciliationRow row)
    {
        Id = row.Id;
        Account = row.AccountName;
        Date = row.StatementDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Statement = row.StatementClosing.ToString("N2", CultureInfo.InvariantCulture);
        Ledger = row.LedgerBalance.ToString("N2", CultureInfo.InvariantCulture);
        Difference = row.Difference.ToString("N2", CultureInfo.InvariantCulture);
        Status = row.Status == "closed" ? "مقفولة" : row.Status == "adjusted" ? "اتسوى فرقها" : "مسودة";
        Lines = ArFormat.Isolate($"{row.Cleared}/{row.Lines}");
    }

    public int Id { get; }
    public string Account { get; }
    public string Date { get; }
    public string Statement { get; }
    public string Ledger { get; }
    public string Difference { get; }
    public string Status { get; }
    public string Lines { get; }
}

public sealed class StatementLineItem
{
    public StatementLineItem(StatementLineRow row)
    {
        Date = row.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Reference = row.Reference ?? "—";
        Description = row.Description ?? "—";
        Amount = MoneyFormat.Amount(row.Amount);
        Cleared = row.IsCleared ? "مطابقة" : "غير مطابقة";
        Entry = row.MatchedEntry ?? "—";
        IsCleared = row.IsCleared;
        AmountValue = row.Amount;
    }

    /// <summary>بند ١٣٩: الفرز بين جانب البنك وجانب الدفاتر.</summary>
    public bool IsCleared { get; }
    public decimal AmountValue { get; }

    public string Date { get; }
    public string Reference { get; }
    public string Description { get; }
    public string Amount { get; }
    public string Cleared { get; }
    public string Entry { get; }
}

/// <summary>التسوية البنكية: حركات البنك، المطابقة المقترحة، وترحيل الفرق.</summary>
public sealed partial class BankReconciliationViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly BankReconciliationService _reconciliation;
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
    [ObservableProperty] private string bankSideLabel = "بنك — 0";
    [ObservableProperty] private string bookSideLabel = "دفاتر — 0";
    [ObservableProperty] private string unmatchedLabel = string.Empty;
    [ObservableProperty] private string accountCode = "1120";
    [ObservableProperty] private string statementDate = string.Empty;
    [ObservableProperty] private string statementClosing = "0";
    [ObservableProperty] private string linesText = string.Empty;
    [ObservableProperty] private ReconciliationItem? selected;

    public BankReconciliationViewModel(BankReconciliationService reconciliation, IClock clock)
    {
        _reconciliation = reconciliation;
        _clock = clock;
        StatementDate = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<ReconciliationItem> Items { get; } = new();

    /// <summary>كل التسويات المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<ReconciliationItem> _allItems = new();
    /// <summary>أثناء التحميل مش بنغيّر الاختيار من جوّه الفلتر — التحميل نفسه بيعيّن المحدد.</summary>
    private bool _suppressReselect;

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش تسويات».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في التسويات بالحساب أو التاريخ أو الحالة — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Items.Clear();
        foreach (var row in _allItems)
        {
            if (term.Length == 0
                || row.Account.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Statement.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Ledger.Contains(term, StringComparison.OrdinalIgnoreCase))
                Items.Add(row);
        }

        if (_suppressReselect) return;
        if (Selected is null || !Items.Contains(Selected)) Selected = Items.FirstOrDefault();
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    public ObservableCollection<StatementLineItem> Lines { get; } = new();
    /// <summary>بند ١٣٩: جانب البنك (لسه مش مطابقة) وجانب الدفاتر (مطابقة) جنب بعض.</summary>
    public ObservableCollection<StatementLineItem> BankSide { get; } = new();
    public ObservableCollection<StatementLineItem> BookSide { get; } = new();

    /// <summary>تعيين الحركة من داخل LoadAsync — الحركات بتتحمّل هناك بنفسها.</summary>
    private bool _suppressSelectionReload;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _suppressReselect = true;
            try
            {
                var rows = await _reconciliation.ListAsync();
                _allItems.Clear();
                foreach (var row in rows) _allItems.Add(new ReconciliationItem(row));
                ApplyFilter();

                // الحارس: تعيين الحركة بيفجّر OnSelectedChanged اللي بيبعت LoadLinesAsync على
                // بوابة الشاشة — وLoadAsync بينادي LoadLinesAsync بنفسه بعد سطرين، فالحركة كانت
                // بتتحمّل مرتين.
                _suppressSelectionReload = true;
                try
                {
                    Selected = Items.FirstOrDefault();
                }
                finally
                {
                    _suppressSelectionReload = false;
                }
            }
            finally
            {
                _suppressReselect = false;
            }

            await LoadLinesAsync();
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadLinesAsync()
    {
        Lines.Clear();
        if (Selected is null) return;
        foreach (var row in await _reconciliation.LinesAsync(Selected.Id)) Lines.Add(new StatementLineItem(row));

        BankSide.Clear();
        BookSide.Clear();
        foreach (var line in Lines)
        {
            if (line.IsCleared) BookSide.Add(line);
            else BankSide.Add(line);
        }

        BankSideLabel = $"بنك — {BankSide.Count} حركة بإجمالي {ArFormat.Number((BankSide.Sum(l => l.AmountValue)), "N2")}";
        BookSideLabel = $"دفاتر — {BookSide.Count} حركة بإجمالي {ArFormat.Number((BookSide.Sum(l => l.AmountValue)), "N2")}";
        UnmatchedLabel = BankSide.Count == 0
            ? "كل الحركات مطابقة"
            : $"{BankSide.Count} حركة في البنك لسه مش في الدفاتر";
    }

    partial void OnSelectedChanged(ReconciliationItem? value)
    {
        if (_suppressSelectionReload) return;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadLinesAsync);
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (!DateOnly.TryParseExact(StatementDate, AppDate.AcceptedFormats, out var date)
            || (string.IsNullOrWhiteSpace(StatementClosing) || !AllamErp.Shared.ArabicInput.TryNumber(StatementClosing, out var closing)))
        {
            StatusMessage = "راجع التاريخ، ورصيد كشف البنك لازم يكون رقم";
            return;
        }

        var result = await _reconciliation.CreateAsync(AccountCode, date, closing);
        StatusMessage = result.IsSuccess ? $"اتعملت تسوية والفرق {ArFormat.Number((result.Value.Difference), "N2")}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ImportLinesAsync()
    {
        if (Selected is null)
        {
            StatusMessage = "اختار تسوية الأول";
            return;
        }

        var parsed = new List<StatementLineInput>();
        foreach (var line in LinesText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(';', StringSplitOptions.TrimEntries);
            if (parts.Length < 4) continue;
            if (!DateOnly.TryParseExact(parts[0], AppDate.AcceptedFormats, out var date)) continue;
            if (!AllamErp.Shared.ArabicInput.TryNumber(parts[3], out var amount)) continue;
            parsed.Add(new StatementLineInput(date, parts[1], parts[2], amount));
        }

        if (parsed.Count == 0)
        {
            StatusMessage = "الصق الحركات بالشكل: التاريخ;المرجع;البيان;المبلغ";
            return;
        }

        var result = await _reconciliation.ImportLinesAsync(Selected.Id, parsed);
        StatusMessage = result.IsSuccess ? $"اتضافت {result.Value} حركة" : result.Error.Message;
        LinesText = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AutoMatchAsync()
    {
        if (Selected is null)
        {
            StatusMessage = "اختار تسوية من القائمة الأول.";
            return;
        }
        var result = await _reconciliation.AutoMatchAsync(Selected.Id);
        StatusMessage = result.IsSuccess ? $"اتطابق {result.Value} حركة" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PostDifferenceAsync()
    {
        if (Selected is null) return;
        var result = await _reconciliation.PostDifferenceAsync(Selected.Id, _clock.Today);
        StatusMessage = result.IsSuccess ? "اترحّل قيد فرق التسوية" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        if (Selected is null) return;
        var result = await _reconciliation.CloseAsync(Selected.Id);
        StatusMessage = result.IsSuccess ? "اتقفلت التسوية" : result.Error.Message;
        await LoadAsync();
    }
}
