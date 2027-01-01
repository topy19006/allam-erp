using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class MoneyRowItem
{
    public MoneyRowItem(string name, decimal amount, bool bold = false)
    {
        Name = name;
        Amount = MoneyFormat.Amount(amount);
        Bold = bold;
    }

    public string Name { get; }
    public string Amount { get; }
    public bool Bold { get; }
}

/// <summary>الميزانية والتدفق النقدي وتقرير الضريبة وتكلفة المراكز.</summary>
public sealed partial class StatementsViewModel : ObservableObject
{
    private readonly FinancialStatementsService _statements;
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
    [ObservableProperty] private string asOfText = string.Empty;
    [ObservableProperty] private string fromText = string.Empty;
    [ObservableProperty] private string toText = string.Empty;
    [ObservableProperty] private string balanceState = "—";
    /// <summary>لافتة التحقق: بتظهر بس لما الميزانية مش متوازنة أو فيها بند بإشارة غلط.</summary>
    [ObservableProperty] private string integrityBanner = string.Empty;
    [ObservableProperty] private bool hasIntegrityWarning;
    [ObservableProperty] private string outputVat = "0";
    [ObservableProperty] private string inputVat = "0";
    [ObservableProperty] private string netVat = "0";
    [ObservableProperty] private string invoiceCount = "0";
    [ObservableProperty] private string billCount = "0";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string filterNote = string.Empty;
    [ObservableProperty] private bool hasFilterNote;

    public StatementsViewModel(FinancialStatementsService statements, IClock clock)
    {
        _statements = statements;
        _clock = clock;
        var today = _clock.Today;
        AsOfText = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        FromText = new DateOnly(today.Year, today.Month, 1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToText = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<MoneyRowItem> Assets { get; } = new();
    public ObservableCollection<MoneyRowItem> Liabilities { get; } = new();
    public ObservableCollection<MoneyRowItem> Equity { get; } = new();
    public ObservableCollection<MoneyRowItem> CashFlow { get; } = new();
    public ObservableCollection<MoneyRowItem> CostCenters { get; } = new();

    // البيانات الخام زي ما جت من التقارير — العرض والبحث بيتحسبوا منها من غير ما نعيد الاستعلام.
    private BalanceSheetResult? _sheet;
    private readonly List<(string Title, decimal Operating, decimal Investing, decimal Financing, decimal Closing)> _cashFlow = new();
    private readonly List<(string Name, decimal Expenses, decimal Wages, decimal Total)> _costCenters = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var asOf = ParseDate(AsOfText, _clock.Today);
            var from = ParseDate(FromText, new DateOnly(asOf.Year, asOf.Month, 1));
            var to = ParseDate(ToText, asOf);
            if (to < from) (from, to) = (to, from);

            // الميزانية أول بلوك: بمجرد ما تجهز بنشيل السكيلتون، فالمستخدم بيشوف محتوى بدل
            // ما يستنى الأربع تقارير كلهم (التدفق النقدي والضريبة والمراكز بيكملوا بعدها).
            var sheet = await _statements.BalanceSheetAsync(asOf);
            _sheet = sheet;
            Render();

            BalanceState = sheet.IsBalanced
                ? sheet.Issues.Count > 0 ? $"متوازنة · {sheet.Issues.Count} بند محتاج مراجعة" : "متوازنة"
                : "غير متوازنة — راجع القيود";
            IntegrityBanner = sheet.IntegrityMessage;
            HasIntegrityWarning = !string.IsNullOrWhiteSpace(sheet.IntegrityMessage);

            // أول بلوك جاهز: الشاشة تعرضه فورًا بدل سكيلتون فاضي.
            IsLoading = false;
            MarkLoaded();

            _cashFlow.Clear();
            foreach (var row in await _statements.CashFlowAsync(asOf.Year))
                _cashFlow.Add((row.MonthTitle, row.Operating, row.Investing, row.Financing, row.Closing));

            var vat = await _statements.VatReportAsync(from, to);
            OutputVat = MoneyFormat.Amount(vat.OutputVat);
            InputVat = MoneyFormat.Amount(vat.InputVat);
            NetVat = MoneyFormat.Amount(vat.Payable);
            InvoiceCount = vat.InvoiceCount.ToString(CultureInfo.InvariantCulture);
            BillCount = vat.BillCount.ToString(CultureInfo.InvariantCulture);

            _costCenters.Clear();
            foreach (var row in await _statements.CostCenterReportAsync(from, to))
                _costCenters.Add((row.Name, row.Expenses, row.Wages, row.Total));

            Render();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ReloadAsync() => await LoadAsync();

    partial void OnSearchTextChanged(string value) => Render();

    /// <summary>
    /// البحث بيضيّق صفوف كل قائمة، والإجماليات بتتعاد على المعروض بس — والسطر فوق القوائم
    /// بيقول للمستخدم إن الأرقام بقت للمفلتر مش للميزانية الكاملة.
    /// </summary>
    private void Render()
    {
        var term = (SearchText ?? string.Empty).Trim();
        var filtering = term.Length > 0;
        bool Match(string text) => !filtering || text.Contains(term, StringComparison.OrdinalIgnoreCase);

        if (_sheet is { } sheet)
        {
            var assets = sheet.Assets.Rows.Where(r => Match($"{r.Code} {r.Name}")).ToList();
            Assets.Clear();
            foreach (var row in assets) Assets.Add(new MoneyRowItem($"{row.Code} {row.Name}", row.Amount));
            Assets.Add(new MoneyRowItem(filtering ? "إجمالي المعروض" : "إجمالي الأصول",
                filtering ? assets.Sum(r => r.Amount) : sheet.Assets.Total, true));

            var liabilities = sheet.Liabilities.Rows.Where(r => Match($"{r.Code} {r.Name}")).ToList();
            Liabilities.Clear();
            foreach (var row in liabilities) Liabilities.Add(new MoneyRowItem($"{row.Code} {row.Name}", row.Amount));
            Liabilities.Add(new MoneyRowItem(filtering ? "إجمالي المعروض" : "إجمالي الخصوم",
                filtering ? liabilities.Sum(r => r.Amount) : sheet.Liabilities.Total, true));

            var equity = sheet.Equity.Rows.Where(r => Match($"{r.Code} {r.Name}")).ToList();
            Equity.Clear();
            foreach (var row in equity) Equity.Add(new MoneyRowItem($"{row.Code} {row.Name}", row.Amount));
            // صافي الربح وحقوق الملكية أرقام الميزانية نفسها مش مجموع الصفوف — بيظهروا بس من غير بحث.
            if (!filtering)
            {
                Equity.Add(new MoneyRowItem("صافي ربح الفترة", sheet.NetProfit));
                Equity.Add(new MoneyRowItem("إجمالي حقوق الملكية", sheet.Equity.Total, true));
            }
            else
            {
                Equity.Add(new MoneyRowItem("إجمالي المعروض", equity.Sum(r => r.Amount), true));
            }
        }

        CashFlow.Clear();
        foreach (var month in _cashFlow.Where(m => Match(m.Title)))
        {
            CashFlow.Add(new MoneyRowItem($"{month.Title} · تشغيل", month.Operating));
            CashFlow.Add(new MoneyRowItem($"{month.Title} · استثمار", month.Investing));
            CashFlow.Add(new MoneyRowItem($"{month.Title} · تمويل", month.Financing));
            CashFlow.Add(new MoneyRowItem($"{month.Title} · رصيد آخر الشهر", month.Closing, true));
        }

        CostCenters.Clear();
        foreach (var center in _costCenters.Where(c => Match(c.Name)))
            CostCenters.Add(new MoneyRowItem($"{center.Name} (مصروفات {ArFormat.Number(center.Expenses, "N2")} · أجور {ArFormat.Number(center.Wages, "N2")})", center.Total));

        FilterNote = filtering
            ? "الأرقام المعروضة بعد البحث — الإجماليات بتتحسب على الصفوف المطابقة بس، مش على الميزانية الكاملة."
            : string.Empty;
        HasFilterNote = filtering;
    }

    private static DateOnly ParseDate(string text, DateOnly fallback) =>
        DateOnly.TryParseExact(text, AppDate.AcceptedFormats, out var parsed) ? parsed : fallback;
}
