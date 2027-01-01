using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف قسم في جدول أرباح الأقسام — الأرقام جاهزة للعرض.</summary>
public sealed class DepartmentProfitRowItem
{
    private const double BarBudget = 420;

    public DepartmentProfitRowItem(DepartmentProfitRow row, decimal maxAbsoluteAfter, bool isTotal,
        bool anyLabourMissing = false)
    {
        Title = row.Title;
        ModeLabel = row.ModeLabel;
        Revenue = MoneyFormat.Amount(row.Revenue);
        Materials = MoneyFormat.Amount(row.Materials);
        // عمالة مش مسجّلة خالص = مفيش رقم، مش صفر. والرقم اللي جاي من سجلات الإنتاج تقديري،
        // فبياخد علامة «غير مكتملة» بدل ما يعدّي كأنه أجور فعلية.
        var labourMissing = row.LabourSource == "missing";
        var labourEstimated = row.LabourSource == "production";
        Labour = labourMissing
            ? "غير مسجّلة"
            : MoneyFormat.Amount(row.Labour) + (labourEstimated ? " ⚠" : string.Empty);
        // أساس النسبة: إيراد القسم + التحويل الداخل. صفر = مفيش نسبة تتحسب أصلًا.
        var basis = row.Revenue + row.TransferIn;
        var marginHidden = labourMissing || basis <= 0m;
        LabourSource = row.LabourSource switch
        {
            "payroll" => "من المسير",
            "production" => "من سجلات الإنتاج",
            _ => "—"
        };
        LabourTooltip = row.LabourSource switch
        {
            "payroll" => "أجور وإضافي وتأمينات القسم من مسير الرواتب — فلوس خرجت فعلًا",
            "production" => "مفيش مسير للقسم في الفترة، فالرقم من أجور سجلات الإنتاج (تقدير بالقطعة)",
            _ => "مفيش عمالة مسجلة للقسم في الفترة"
        };
        Waste = MoneyFormat.Amount(row.Waste);
        DirectExpenses = MoneyFormat.Amount(row.DirectExpenses);
        // الربح محسوب على أجور صفر لما العمالة مش مسجّلة — ده مش ربح ناقص، ده ربح مش موجود.
        // أما سطر الإجمالي فبعض أقسامه مسجّلة، فالرقم قريب من الصح وبياخد تحذير بس.
        DirectProfit = labourMissing
            ? "—"
            : MoneyFormat.Amount(row.DirectProfit) + (isTotal && anyLabourMissing ? " ⚠" : string.Empty);
        // تكلفة القسم ناقصة = مفيش هامش يظهر. صفر رقم، و«—» هي الصح.
        DirectMargin = marginHidden || !row.CostComplete || (isTotal && anyLabourMissing)
            ? "—"
            : Percent(row.DirectMarginPct);
        NetTransfer = MoneyFormat.OrDash(row.TransferIn - row.TransferOut);
        SharedShare = MoneyFormat.Amount(row.SharedShare);
        AfterDistribution = labourMissing
            ? "—"
            : MoneyFormat.Amount(row.ProfitAfterDistribution) + (isTotal && anyLabourMissing ? " ⚠" : string.Empty);
        Margin = marginHidden || !row.CostComplete || (isTotal && anyLabourMissing)
            ? "—"
            : Percent(row.MarginPct);
        Status = isTotal ? "—" : row.IsLoss ? "خاسر" : "رابح";
        Tone = isTotal ? "neutral" : row.IsLoss ? "danger" : "success";
        IsTotal = isTotal;
        AfterValue = row.ProfitAfterDistribution;

        var share = maxAbsoluteAfter <= 0m
            ? 0d
            : (double)(Math.Abs(row.ProfitAfterDistribution) / maxAbsoluteAfter);
        BarWidth = Math.Round(Math.Max(4d, share * BarBudget), 1);
        BarTone = row.IsLoss ? "danger" : "success";
    }

    public string Title { get; }
    public string ModeLabel { get; }
    public string Revenue { get; }
    public string Materials { get; }
    public string Labour { get; }
    public string LabourSource { get; }
    public string LabourTooltip { get; }
    /// <summary>الهدر: بيتخصم من الربح المباشر، فلازم يبان في عمود عشان الأرقام تتطابق.</summary>
    public string Waste { get; }

    public string DirectExpenses { get; }
    public string DirectProfit { get; }
    public string DirectMargin { get; }
    public string NetTransfer { get; }
    public string SharedShare { get; }
    public string AfterDistribution { get; }
    public string Margin { get; }
    public string Status { get; }
    public string Tone { get; }
    public string BarTone { get; }
    public bool IsTotal { get; }
    public decimal AfterValue { get; }
    public double BarWidth { get; }

    private static string Percent(decimal value) => MoneyFormat.Percent(value);
}

/// <summary>بند في التكلفة المشتركة (إيجار / كهرباء / إدارة …).</summary>
public sealed record SharedCostItem(string Title, string Amount, string ShareOfPool);

/// <summary>نصيب قسم من المشترك مع النسبة اللي اتوزّع بيها.</summary>
public sealed record BasisShareItem(string Title, string BasisValue, string SharePct, string Amount);

/// <summary>تحويل داخلي معروض على الشاشة.</summary>
public sealed class TransferItem
{
    public TransferItem(DepartmentTransferRow row)
    {
        Id = row.Id;
        Date = row.TransferDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Route = $"{row.FromTitle} ← {row.ToTitle}";
        Amount = MoneyFormat.Amount(row.Amount);
        Reason = string.IsNullOrWhiteSpace(row.Reason) ? "—" : row.Reason;
    }

    public int Id { get; }
    public string Date { get; }
    public string Route { get; }
    public string Amount { get; }
    public string Reason { get; }
}

public sealed record DepartmentOption(string Key, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// شاشة «أرباح الأقسام»: كل قسم مركز ربح قائم بذاته — إيراد ومواد وعمالة ومصروفات مباشرة،
/// وربح مباشر، وبعد توزيع التكلفة المشتركة بقاعدة ظاهرة على الشاشة (نسبة من الإيراد أو ساعات التشغيل).
/// والتحويلات الداخلية بين الأقسام بتتصفّح هنا كمان عشان الأرباح متتضاعفش.
/// </summary>
public sealed partial class DepartmentProfitsViewModel : ObservableObject, IReloadableScreen
{
    private readonly DepartmentProfitService _service;
    private readonly DepartmentCostCenterBackfillService _backfill;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string periodLabel = "—";
    [ObservableProperty] private string totalRevenue = "0.00";
    [ObservableProperty] private string totalDirectProfit = "0.00";
    [ObservableProperty] private string totalAfterDistribution = "0.00";
    [ObservableProperty] private string lossCount = "0";
    [ObservableProperty] private string sharedCostTotal = "0.00";
    [ObservableProperty] private string basisTitle = "نسبة من الإيراد";
    [ObservableProperty] private bool isRevenueBasis = true;
    [ObservableProperty] private bool isHoursBasis;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string filterNote = string.Empty;
    [ObservableProperty] private bool hasFilterNote;
    [ObservableProperty] private string? note;
    [ObservableProperty] private bool hasNote;

    // تسوية الأقسام مع الدفاتر: رقمين جنب بعض عشان محمد يتحقق منهم بنفسه.
    [ObservableProperty] private string companyProfit = "0.00";
    [ObservableProperty] private string differenceLabel = "0.00";
    [ObservableProperty] private bool hasDifference;
    [ObservableProperty] private string? differenceNote;

    /// <summary>نتيجة أداة تصحيح مراكز التكلفة للقيود القديمة.</summary>
    [ObservableProperty] private string? backfillMessage;

    // تحويل داخلي جديد
    [ObservableProperty] private DepartmentOption? transferFrom;
    [ObservableProperty] private DepartmentOption? transferTo;
    [ObservableProperty] private string transferAmount = string.Empty;
    [ObservableProperty] private string transferReason = string.Empty;
    [ObservableProperty] private string? transferError;

    public DepartmentProfitsViewModel(DepartmentProfitService service, DepartmentCostCenterBackfillService backfill,
        IClock clock)
    {
        _service = service;
        _backfill = backfill;
        _clock = clock;

        var today = _clock.Today;
        var first = new DateOnly(today.Year, today.Month, 1);
        FromDate = first.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        PeriodLabel = today.ToString("MMMM yyyy", new CultureInfo("ar-EG"));

        foreach (var key in Departments.ProfitCenters)
            DepartmentOptions.Add(new DepartmentOption(key, Departments.TitleAr(key)));
        TransferFrom = DepartmentOptions.FirstOrDefault();
        TransferTo = DepartmentOptions.Skip(1).FirstOrDefault();
    }

    public ObservableCollection<DepartmentProfitRowItem> Rows { get; } = new();
    public ObservableCollection<SharedCostItem> SharedCosts { get; } = new();
    public ObservableCollection<BasisShareItem> BasisShares { get; } = new();
    public ObservableCollection<TransferItem> Transfers { get; } = new();
    public ObservableCollection<DepartmentOption> DepartmentOptions { get; } = new();

    public Task ReloadAsync() => LoadAsync();

    /// <summary>
    /// أداة يدوية: بتربط القيود القديمة (اللي اتسجلت من غير مركز تكلفة) بمراكز تكلفة أقسامها
    /// من المستند المرتبط. بتوري قبل/بعد وتشتغل بضغطة — مفيش أي تعديل تلقائي على بيانات تاريخية.
    /// </summary>
    [RelayCommand]
    private async Task BackfillCostCentersAsync()
    {
        try
        {
            var from = ParseDate(FromDate, _clock.Today.AddDays(-30));
            var to = ParseDate(ToDate, _clock.Today);
            var preview = await _backfill.PreviewAsync(from, to);

            if (!preview.HasWork)
            {
                BackfillMessage = preview.Summary;
                return;
            }

            var lines = string.Join("\n", preview.ByDepartment);
            var text = "أداة تعديل بيانات تاريخية\n\n"
                       + preview.Summary + "\n" + lines + "\n\n"
                       + "هيتم تعديل قيود قديمة وربطها بمراكز تكلفة الأقسام من المستند المرتبط بيها. "
                       + "مفيش رجوع تلقائي بعد التنفيذ — راجع الأرقام الأول.\n\nتنفيذ؟";

            var answer = System.Windows.MessageBox.Show(text, "تصحيح مراكز التكلفة للقيود القديمة",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
                System.Windows.MessageBoxResult.No);
            if (answer != System.Windows.MessageBoxResult.Yes) return;

            var result = await _backfill.ApplyAsync(from, to);
            BackfillMessage = $"اتعدل {result.UpdatedLines} سطر بإجمالي {ArFormat.Number((result.TotalAmount), "N2")} — " +
                              $"الفرق {ArFormat.Number((result.DifferenceBefore), "N2")} → {ArFormat.Number((result.DifferenceAfter), "N2")}";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            BackfillMessage = $"الأداة ما اشتغلتش: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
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

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            var from = ParseDate(FromDate, _clock.Today.AddDays(-30));
            var to = ParseDate(ToDate, _clock.Today);
            var report = await _service.BuildAsync(from, to);

            _report = report;
            _allRows.Clear();
            _allRows.AddRange(report.Rows);
            ApplyFilter();

            SharedCostTotal = MoneyFormat.Amount(report.SharedCostTotal);
            BasisTitle = report.BasisTitle;
            IsRevenueBasis = report.Basis == CostAllocationBasis.Revenue;
            IsHoursBasis = report.Basis == CostAllocationBasis.OperatingHours;
            Note = report.Note;
            HasNote = !string.IsNullOrWhiteSpace(report.Note);

            CompanyProfit = MoneyFormat.Amount(report.CompanyProfit);
            DifferenceLabel = MoneyFormat.Amount(report.Difference);
            HasDifference = report.HasDifference;
            DifferenceNote = report.HasDifference
                ? $"إجمالي الأقسام مش مطابق لربح الشركة من الدفاتر — الفرق {MoneyFormat.Amount(report.Difference)}"
                  + (string.IsNullOrWhiteSpace(report.DifferenceNote) ? string.Empty : $" · {report.DifferenceNote}")
                : null;

            SharedCosts.Clear();
            foreach (var line in report.SharedCosts)
            {
                var share = report.SharedCostTotal == 0m
                    ? "—"
                    : ArFormat.Percent(line.Amount / report.SharedCostTotal * 100m, "0.0");
                SharedCosts.Add(new SharedCostItem(line.Title, MoneyFormat.Amount(line.Amount), share));
            }

            BasisShares.Clear();
            var basisTotal = report.BasisShares.Sum(s => s.BasisValue);
            foreach (var share in report.BasisShares)
            {
                var value = report.Basis == CostAllocationBasis.OperatingHours
                    ? (share.BasisValue / 60m).ToString("0.0", CultureInfo.InvariantCulture) + " ساعة"
                    : MoneyFormat.Amount(share.BasisValue);
                BasisShares.Add(new BasisShareItem(share.Title, value,
                    basisTotal <= 0m ? "—" : MoneyFormat.Percent(share.SharePct),
                    MoneyFormat.Amount(share.ShareAmount)));
            }

            Transfers.Clear();
            foreach (var transfer in report.Transfers) Transfers.Add(new TransferItem(transfer));
        }
        catch (Exception ex)
        {
            // فشل التحميل بيظهر كبانر عربي برقم مرجعي — الشاشة بتفضل مفتوحة والتفاصيل في السجل.
            AllamErp.Wpf.Services.UiTask.Report(ex, "DepartmentProfits");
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
    private Task RefreshAsync() => LoadAsync();

    private readonly List<DepartmentProfitRow> _allRows = new();
    private DepartmentProfitReport? _report;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>
    /// البحث بيعرض الأقسام المطابقة بس، والإجماليات بتتعاد على المعروض — والفلوس المشتركة
    /// لسه بتتوزّع على كل الأقسام (نصيب القسم مايتغيرش بالبحث). السطر تحت الجدول بيوضّح ده.
    /// </summary>
    private void ApplyFilter()
    {
        if (_report is null) return;

        var term = (SearchText ?? string.Empty).Trim();
        var rows = term.Length == 0
            ? _allRows
            : _allRows.Where(r => r.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || r.Department.Contains(term, StringComparison.OrdinalIgnoreCase)
                || r.ModeLabel.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();

        var maxAbsolute = rows.Count == 0 ? 0m : rows.Max(r => Math.Abs(r.ProfitAfterDistribution));
        // قسم واحد بعمالة مش مسجّلة بيخلّي إجمالي الربح ناقص — بيتحسب من الصفوف المعروضة.
        var anyLabourMissing = rows.Any(r => r.LabourSource == "missing");
        var incomplete = anyLabourMissing ? " ⚠" : string.Empty;
        Rows.Clear();
        foreach (var row in rows) Rows.Add(new DepartmentProfitRowItem(row, maxAbsolute, isTotal: false));
        Rows.Add(new DepartmentProfitRowItem(term.Length == 0 ? _report.Total : SumRows(rows), maxAbsolute,
            isTotal: true, anyLabourMissing: anyLabourMissing));

        IsEmpty = rows.Count == 0;
        TotalRevenue = MoneyFormat.Amount(term.Length == 0 ? _report.Total.Revenue : rows.Sum(r => r.Revenue));
        TotalDirectProfit = MoneyFormat.Amount(term.Length == 0 ? _report.Total.DirectProfit : rows.Sum(r => r.DirectProfit)) + incomplete;
        TotalAfterDistribution = MoneyFormat.Amount(term.Length == 0 ? _report.Total.ProfitAfterDistribution : rows.Sum(r => r.ProfitAfterDistribution)) + incomplete;
        LossCount = (term.Length == 0 ? _report.LossCount : rows.Count(r => r.IsLoss)).ToString(CultureInfo.InvariantCulture);

        FilterNote = term.Length == 0
            ? string.Empty
            : $"الأرقام فوق لمطابق البحث ({rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من "
              + $"{_allRows.Count.ToString("N0", CultureInfo.InvariantCulture)} قسم) — التكلفة المشتركة لسه بتتوزّع على كل الأقسام.";
        HasFilterNote = FilterNote.Length > 0;
    }

    /// <summary>إجمالي الصفوف المعروضة — بيتحسب من الصفوف نفسها عشان يطابق اللي على الشاشة.</summary>
    private static DepartmentProfitRow SumRows(IReadOnlyList<DepartmentProfitRow> rows)
    {
        var revenue = rows.Sum(r => r.Revenue);
        var transferIn = rows.Sum(r => r.TransferIn);
        var directProfit = rows.Sum(r => r.DirectProfit);
        var after = rows.Sum(r => r.ProfitAfterDistribution);
        var totalRevenue = revenue + transferIn;
        return new DepartmentProfitRow("total", "الإجمالي", "—", revenue,
            rows.Sum(r => r.Materials), rows.Sum(r => r.Labour), rows.Sum(r => r.Waste),
            rows.Sum(r => r.DirectExpenses), transferIn, rows.Sum(r => r.TransferOut),
            directProfit,
            totalRevenue == 0m ? 0m : Math.Round(directProfit / totalRevenue * 100m, 2, MidpointRounding.AwayFromZero),
            rows.Sum(r => r.SharedShare), after,
            totalRevenue == 0m ? 0m : Math.Round(after / totalRevenue * 100m, 2, MidpointRounding.AwayFromZero),
            after < 0m, string.Empty);
    }

    [RelayCommand]
    private async Task UseRevenueBasisAsync()
    {
        await _service.SaveBasisAsync(CostAllocationBasis.Revenue);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task UseHoursBasisAsync()
    {
        await _service.SaveBasisAsync(CostAllocationBasis.OperatingHours);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddTransferAsync()
    {
        TransferError = null;
        if (TransferFrom is null || TransferTo is null)
        {
            TransferError = "اختر القسم اللي سلّم والقسم اللي استلم.";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(TransferAmount, out var amount))
        {
            TransferError = "قيمة التحويل لازم تكون رقم.";
            return;
        }

        var result = await _service.AddTransferAsync(TransferFrom.Key, TransferTo.Key, _clock.Today, amount,
            string.IsNullOrWhiteSpace(TransferReason) ? null : TransferReason);
        if (result.IsFailure)
        {
            TransferError = result.Error.Message;
            return;
        }

        TransferAmount = string.Empty;
        TransferReason = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteTransferAsync(TransferItem? item)
    {
        if (item is null) return;
        var result = await _service.DeleteTransferAsync(item.Id);
        if (result.IsFailure)
        {
            TransferError = result.Error.Message;
            return;
        }

        await LoadAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Reports");

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;
}
