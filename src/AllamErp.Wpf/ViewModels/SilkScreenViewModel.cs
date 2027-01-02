using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class SilkJobItem
{
    public SilkJobItem(SilkJobRow row)
    {
        Id = row.Id;
        JobNumber = row.JobNumber;
        JobTitle = row.JobTitle;
        CustomerName = row.CustomerName;
        OrderNumber = row.OrderNumber ?? "—";
        QtyRequired = N(row.QtyRequired);
        QtyPrinted = N(row.QtyPrinted);
        DefectQty = N(row.DefectQty);
        ColorsScreens = row.ColorsCount.ToString(CultureInfo.InvariantCulture) + " / "
                        + row.ScreensCount.ToString(CultureInfo.InvariantCulture);
        InkType = row.InkType;
        PrintLocation = row.PrintLocation;
        Mesh = row.MeshCount;
        Status = row.StatusLabel;
        StatusTone = row.Status switch
        {
            SilkStatus.Completed => "#EAF2ED",
            SilkStatus.Cancelled => "#F2F2F2",
            SilkStatus.ScreensPrep => "#F7EDD6",
            _ => "#E8F1FB"
        };
        StatusInk = row.Status switch
        {
            SilkStatus.Completed => "#0B4A38",
            SilkStatus.Cancelled => "#5B5B5B",
            SilkStatus.ScreensPrep => "#8C6420",
            _ => "#14508C"
        };
        CostPerPiece = Money(row.CostPerPiece);
        SellingPrice = Money(row.SellingPricePerPiece);
        TotalDue = Money(row.Figures.TotalDue);
        Paid = Money(row.Figures.TotalPaid);
        Remaining = Money(row.Figures.RemainingBalance);
        PaymentStatus = row.Figures.PaymentStatus;
        Specs = ColorsScreens + " · " + InkType + " · " + PrintLocation + " · " + Mesh;
        // زيادة عن كمية الأمر: مسموحة في التشغيل السريع، بس لازم تبان مش تتسجل في السر.
        var over = row.QtyPrinted - row.QtyRequired;
        HasOverQty = over > 0;
        OverQtyText = over > 0 ? "+" + N(over) + " زيادة عن الكمية" : string.Empty;
        Progress = QtyPrinted + " / " + QtyRequired + (over > 0 ? " (+" + N(over) + ")" : string.Empty);
        DefectText = "هالك " + DefectQty;
        RemainingText = "متبقي " + Remaining;
        PaymentTone = row.Figures.IsFullyPaid
            ? "#0B4A38" : row.Figures.TotalPaid > 0m ? "#8C6420" : "#B42318";
    }

    private static string N(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    public int Id { get; }
    public string JobNumber { get; }
    public string JobTitle { get; }
    public string CustomerName { get; }
    public string OrderNumber { get; }
    public string QtyRequired { get; }
    public string QtyPrinted { get; }
    public string DefectQty { get; }
    public string ColorsScreens { get; }
    public string InkType { get; }
    public string PrintLocation { get; }
    public string Mesh { get; }
    public string Status { get; }
    public string StatusTone { get; }
    public string StatusInk { get; }
    public string CostPerPiece { get; }
    public string SellingPrice { get; }
    public string TotalDue { get; }
    public string Paid { get; }
    public string Remaining { get; }
    public string PaymentStatus { get; }
    public string PaymentTone { get; }
    public string Specs { get; } = string.Empty;
    public string Progress { get; }
    /// <summary>الكمية المطبوعة أكبر من كمية الأمر — بتتعرض على الكارت مش بتتخفي.</summary>
    public bool HasOverQty { get; }
    public string OverQtyText { get; } = string.Empty;
    public string DefectText { get; } = string.Empty;
    public string RemainingText { get; } = string.Empty;
}

public sealed record SilkTabItem(string Key, string Title, int Count);

/// <summary>سطر في سجل دفعات الأمر: التاريخ · الطريقة · المبلغ · الملاحظة.</summary>
public sealed record SilkPaymentItem(string Date, string Method, string Amount, string Notes);

/// <summary>
/// قسم السلك سكرين: ٥ مؤشرات · ٤ فلاتر · ٧ تبويبات بعدادات · جدول/بطاقات الأوامر.
/// كل الأرقام من `SilkScreenService` ومحرك `SilkScreenCosting` — مفيش حساب هنا.
/// </summary>
public sealed partial class SilkScreenViewModel : ObservableObject
{
    private readonly SilkScreenService _service;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusFilter = "كل الحالات";
    [ObservableProperty] private string paymentFilter = "كل حالات السداد";
    [ObservableProperty] private string inkFilter = "كل الأحبار";
    [ObservableProperty] private string activeTab = "all";
    [ObservableProperty] private string subtitle = string.Empty;
    /// سطر السقف: «عرض ٥٠ من ٤٨٢» — القايمة صفحة واحدة والمؤشرات على الكل.
    [ObservableProperty] private string listNote = string.Empty;
    [ObservableProperty] private bool hasRows;
    /// <summary>رسالة قصيرة تحت العنوان: نتيجة آخر إجراء (حذف/تسجيل).</summary>
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private bool isCardView;

    // نافذة الإجراء (تسجيل إنتاج · تحصيل · حذف ناعم)
    [ObservableProperty] private bool isDialogOpen;
    [ObservableProperty] private string dialogTitle = string.Empty;
    [ObservableProperty] private string dialogSubtitle = string.Empty;
    [ObservableProperty] private string dialogKind = string.Empty;
    [ObservableProperty] private int dialogProduced;
    [ObservableProperty] private int dialogDefects;

    /// أجر/مصنعية القطعة للمرحلة. صفر = مش مسجّل، والربحية بتعلّم الأمر إن العمالة ناقصة.
    [ObservableProperty] private decimal dialogPieceRate;
    /// <summary>ملاحظة العامل على الدورة (حبر غامق · قماش وحش · الماكينة بتعمل علامات) — بتتحفظ على سجل الإنتاج.</summary>
    [ObservableProperty] private string dialogNotes = string.Empty;

    /// <summary>عامل في مرحلة: اسمه وسعر القطعة بتاعه فيها.</summary>
    public sealed record SilkStageWorker(int Id, string Name, decimal Rate);

    [ObservableProperty] private IReadOnlyList<SilkStageWorker> dialogWorkers = Array.Empty<SilkStageWorker>();
    [ObservableProperty] private SilkStageWorker? dialogWorker;
    [ObservableProperty] private string dialogStage = "طباعة";

    /// مراحل أمر السلك — التسجيل بقى على المرحلة مش على الأمر كله.
    public IReadOnlyList<string> ProductionStageNames => SilkProductionOrderLinker.StageNames;
    [ObservableProperty] private string productionLaborHint = string.Empty;
    [ObservableProperty] private decimal dialogAmount;
    [ObservableProperty] private decimal dialogDiscount;
    [ObservableProperty] private decimal dialogDifference;
    [ObservableProperty] private string dialogApprover = string.Empty;
    [ObservableProperty] private string dialogReason = string.Empty;
    [ObservableProperty] private bool isCloseSettlement;
    [ObservableProperty] private string dialogMethod = "نقدي";
    [ObservableProperty] private string dialogDate = DateTime.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    [ObservableProperty] private string dialogError = string.Empty;
    [ObservableProperty] private bool hasDialogError;
    [ObservableProperty] private bool isProductionDialog;
    [ObservableProperty] private bool isSettleDialog;
    /// <summary>سجل الدفعات السابقة في نافذة التحصيل (زي القديم).</summary>
    public ObservableCollection<SilkPaymentItem> DialogPayments { get; } = new();
    [ObservableProperty] private bool hasDialogPayments;
    [ObservableProperty] private string dialogPaymentsError = string.Empty;
    [ObservableProperty] private bool hasDialogPaymentsError;
    [ObservableProperty] private bool isDeleteDialog;
    private int _activeJobId;

    [ObservableProperty] private string kpiActive = "0";
    [ObservableProperty] private string kpiScreens = "0";
    [ObservableProperty] private string kpiPrinted = "0";
    [ObservableProperty] private string kpiDefects = "0";
    [ObservableProperty] private string kpiRevenue = "0.00";

    public SilkScreenViewModel(SilkScreenService service) => _service = service;

    public ObservableCollection<SilkJobItem> Rows { get; } = new();
    public ObservableCollection<SilkTabItem> Tabs { get; } = new();

    public ObservableCollection<string> PaymentMethods { get; } = new()
    {
        "نقدي", "تحويل بنكي", "شيك", "محفظة إلكترونية"
    };

    public ObservableCollection<string> StatusOptions { get; } = new()
    {
        "كل الحالات", "تجهيز الشبلونات", "قيد الطباعة", "مرحلة التجفيف والفرن", "فحص الجودة", "مكتمل", "ملغي"
    };

    public ObservableCollection<string> PaymentOptions { get; } = new()
    {
        "كل حالات السداد", PrintingJobAccounting.Unpaid, PrintingJobAccounting.PartiallyPaid, PrintingJobAccounting.FullyPaid
    };

    public ObservableCollection<string> InkOptions { get; } = new()
    {
        "كل الأحبار", "بلاستيزول", "مائي", "فوليوم", "بيجمنت", "تفريغ", "فويل", "جلتر"
    };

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
            var status = StatusOptions.IndexOf(StatusFilter) > 0
                ? SilkStatus.All[StatusOptions.IndexOf(StatusFilter) - 1]
                : null;
            var payment = PaymentOptions.IndexOf(PaymentFilter) > 0 ? PaymentFilter : null;
            var ink = InkOptions.IndexOf(InkFilter) > 0 ? InkFilter : null;

            var result = await _service.ListAsync(new SilkFilter(SearchText, status, payment, ink, ActiveTab));

            Rows.Clear();
            foreach (var row in result.Rows) Rows.Add(new SilkJobItem(row));
            HasRows = Rows.Count > 0;

            // التبويبات بتعدّ من الاستعلام كله، والقايمة بتعرض صفحة واحدة — الفرق بيتكتب على الشاشة.
            BuildTabs(result);
            ListNote = result.Total > result.Rows.Count
                ? $"عرض {result.Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {QtyFormat.Value(result.Total)}"
                : string.Empty;
            Subtitle = result.TabCounts is { } counts && counts.TryGetValue("all", out var allCount)
                ? allCount.ToString("N0", CultureInfo.InvariantCulture) + " أمر طباعة"
                : QtyFormat.Value(result.Total) + " أمر طباعة";

            var k = result.Kpis;
            KpiActive = k.ActiveJobs.ToString("N0", CultureInfo.InvariantCulture);
            KpiScreens = k.ScreensPreparing.ToString("N0", CultureInfo.InvariantCulture);
            KpiPrinted = k.PrintedPieces.ToString("N0", CultureInfo.InvariantCulture);
            KpiDefects = k.Defects.ToString("N0", CultureInfo.InvariantCulture);
            KpiRevenue = ArFormat.Number(k.SettledRevenue, "N2");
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

    private void BuildTabs(SilkListResult all)
    {
        int Count(string key) => all.TabCounts is { } c && c.TryGetValue(key, out var value) ? value : all.Total;
        // العدادات بتيجي من نفس تعريفات التبويبات في القديم
        Tabs.Clear();
        Tabs.Add(new SilkTabItem("all", "الكل", Count("all")));
        Tabs.Add(new SilkTabItem("screens", "تجهيز الشبلونات", Count("screens")));
        Tabs.Add(new SilkTabItem("printing", "قيد الطباعة", Count("printing")));
        Tabs.Add(new SilkTabItem("dryer", "الفرن", Count("dryer")));
        Tabs.Add(new SilkTabItem("qc", "فحص الجودة",
            all.Rows.Count(r => r.Status == SilkStatus.Quality || r.Status == SilkStatus.Completed)));
        Tabs.Add(new SilkTabItem("unpaid", "غير مدفوع",
            all.Rows.Count(r => !r.Figures.IsFullyPaid)));
        Tabs.Add(new SilkTabItem("linked", "مرتبط بأوردر", all.Rows.Count(r => r.OrderNumber is not null)));
    }

    [RelayCommand]
    private async Task SelectTabAsync(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        ActiveTab = key;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void OpenJobForm() => ShellNavigation.Show("SilkJob");

    [RelayCommand]
    private void OpenPrintingBoard() => ShellNavigation.Show("Printing");

    [RelayCommand]
    private void OpenTicket() => ShellNavigation.Show("SilkTicket");

    [RelayCommand]
    private void OpenReceipt() => ShellNavigation.Show("SilkReceipt");

    [RelayCommand]
    private void OpenProduction(SilkJobItem? item)
    {
        if (item is null) return;
        _activeJobId = item.Id;
        DialogKind = "production";
        IsProductionDialog = true;
        IsSettleDialog = false;
        IsDeleteDialog = false;
        DialogTitle = "تسجيل إنتاج";
        DialogSubtitle = item.JobNumber + " · " + item.JobTitle;
        DialogProduced = 0;
        DialogDefects = 0;
        DialogPieceRate = 0m;
        DialogNotes = string.Empty;
        DialogStage = "طباعة";
        DialogWorker = null;
        AllamErp.Wpf.Services.UiTask.Fire(() => LoadDialogWorkersAsync(), "SilkScreenView");
        ProductionLaborHint = string.Empty;
        HasDialogError = false;
        IsDialogOpen = true;
    }

    /// <summary>سجل الدفعات السابقة للأمر — بيتحمّل مع فتح نافذة التحصيل.</summary>
    private async Task LoadDialogPaymentsAsync(int jobId)
    {
        DialogPayments.Clear();
        DialogPaymentsError = string.Empty;
        HasDialogPaymentsError = false;
        try
        {
            foreach (var payment in await _service.PaymentsAsync(jobId))
            {
                DialogPayments.Add(new SilkPaymentItem(
                    payment.PaymentDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                    payment.Method, ArFormat.Number(payment.Amount, "N2"), payment.Notes ?? string.Empty));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DialogPaymentsError = "مش قادر أجيب سجل الدفعات: " + ex.Message;
            HasDialogPaymentsError = true;
        }

        HasDialogPayments = DialogPayments.Count > 0;
    }

    /// <summary>فتح أمر محفوظ للتعديل — نفس شاشة الإنشاء ببياناته.</summary>
    [RelayCommand]
    private void EditJob(SilkJobItem? item)
    {
        if (item is null) return;
        AllamErp.Wpf.Navigation.ScreenRequest.Set("SilkJob", item.Id);
        ShellNavigation.Show("SilkJob");
    }

    [RelayCommand]
    private void OpenSettle(SilkJobItem? item)
    {
        if (item is null) return;
        _ = LoadDialogPaymentsAsync(item.Id);
        _activeJobId = item.Id;
        DialogKind = "settle";
        IsProductionDialog = false;
        IsSettleDialog = true;
        IsDeleteDialog = false;
        DialogTitle = "تحصيل من العميل";
        DialogSubtitle = item.JobNumber + " · متبقي " + item.Remaining;
        DialogAmount = 0m;
        DialogDiscount = 0m;
        DialogDifference = 0m;
        DialogApprover = string.Empty;
        DialogReason = string.Empty;
        IsCloseSettlement = false;
        DialogMethod = "نقدي";
        DialogDate = DateTime.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        HasDialogError = false;
        IsDialogOpen = true;
    }

    /// <summary>
    /// الحذف بيمر على ConfirmDialog الموحّد (نفس الشكل في البرنامج كله):
    /// اسم الأمر، وزر أحمر على الشمال، وEsc بيلغي.
    /// </summary>
    [RelayCommand]
    private async Task OpenDeleteAsync(SilkJobItem? item)
    {
        if (item is null) return;

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "حذف أمر الطباعة",
            $"متأكد من حذف {item.JobNumber} — {item.JobTitle}؟\n" +
            "الحذف ناعم: الأمر بيختفي من الجدول وبيتسجل في سجل التغييرات، ومش بيتمسح من قاعدة البيانات.",
            "احذف", danger: true);

        if (!confirmed) return;

        var deleted = await _service.DeleteAsync(item.Id);
        if (deleted.IsFailure)
        {
            Message = deleted.Error.Message;
            MessageTone = "danger";
            return;
        }

        Message = $"اتحذف {item.JobNumber}";
        MessageTone = "success";
        await LoadAsync();
    }

    // تغيير المرحلة بيغيّر العمال المؤهلين وأسعارهم — القايمة تتحدث والاختيار يتصفّر.
    partial void OnDialogStageChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => LoadDialogWorkersAsync(), "SilkScreenView");

    // اختيار العامل بيملا خانة الأجر بسعره في المرحلة دي — الرقم بيبان قبل الحفظ مش بعده.
    partial void OnDialogWorkerChanged(SilkStageWorker? value) =>
        DialogPieceRate = value?.Rate ?? 0m;

    /// <summary>
    /// عمال المرحلة الحالية بأسعارهم. الفشل مش بيمنع التسجيل — الخانة تفضل يدوية،
    /// بس بنقول للمستخدم إن القايمة ماتجابتش بدل ما تفضل فاضية من غير سبب.
    /// </summary>
    private async Task LoadDialogWorkersAsync()
    {
        try
        {
            var workers = await _service.StageWorkersAsync(DialogStage);
            DialogWorkers = workers.Select(w => new SilkStageWorker(w.EmployeeId, w.Name, w.PieceRate)).ToList();
        }
        catch (Exception)
        {
            DialogWorkers = Array.Empty<SilkStageWorker>();
            Message = "مش قادر أجيب عمال المرحلة — سجّل الأجر يدوي.";
            MessageTone = "warning";
        }
        DialogWorker = null;
    }

    // الأجر لو مش مسجّل: الشاشة تقول كده قبل الحفظ، مش بعد ما الهامش يطلع غلط.
    partial void OnDialogPieceRateChanged(decimal value) =>
        ProductionLaborHint = value > 0m
            ? string.Empty
            : "العمالة مش مسجّلة — التكلفة والهامش هيتحسبوا على الخامات والهالك بس.";

    [RelayCommand]
    private void CancelDialog() => IsDialogOpen = false;

    [RelayCommand]
    private async Task ConfirmDialogAsync()
    {
        HasDialogError = false;

        if (DialogKind == "production")
        {
            // التسجيل على المرحلة: الخارج من المرحلة هو اللي بيعدّ، والهالك بيتجمع على الأمر.
            var produced = await _service.LogStageProductionAsync(_activeJobId, DialogStage,
                DialogProduced + DialogDefects, DialogProduced, DialogDefects, DialogPieceRate,
                DialogWorker?.Id, notes: DialogNotes);
            if (produced.IsFailure)
            {
                DialogError = produced.Error.Message;
                HasDialogError = true;
                return;
            }
        }
        else if (DialogKind == "settle")
        {
            if (!DateOnly.TryParseExact(DialogDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
            {
                DialogError = "التاريخ لازم يكون بصيغة يوم/شهر/سنة";
                HasDialogError = true;
                return;
            }

            if (IsCloseSettlement)
            {
                // تسوية وإغلاق: تحصيل كامل + خصم بموافقة + فرق، والأمر بيتقفل بسجل.
                var closed = await _service.SettleAndCloseAsync(_activeJobId, DialogAmount, DialogDiscount,
                    DialogDifference, date, DialogMethod, DialogReason, DialogApprover, DialogReason);
                if (closed.IsFailure)
                {
                    DialogError = closed.Error.Message;
                    HasDialogError = true;
                    return;
                }
            }
            else
            {
                var settled = await _service.SettleAsync(_activeJobId, DialogAmount, date, DialogMethod, null);
                if (settled.IsFailure)
                {
                    DialogError = settled.Error.Message;
                    HasDialogError = true;
                    return;
                }
            }
        }
        IsDialogOpen = false;
        await LoadAsync();
    }

    [RelayCommand]
    private void ShowCards() => IsCardView = true;

    [RelayCommand]
    private void ShowTable() => IsCardView = false;

    private readonly AllamErp.Wpf.Services.Debouncer _searchDebounce = new();

    /// <summary>بند ٨٢: تأخير ٢٠٠ مللي + حد أدنى حرفين قبل ما البحث يشغّل استعلام.</summary>
    partial void OnSearchTextChanged(string value)
    {
        if (value.Length > 0 && value.Length < AllamErp.Wpf.Services.Debouncer.MinimumLength) return;
        _searchDebounce.Run(() => LoadAsync());
    }
    partial void OnStatusFilterChanged(string value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    partial void OnPaymentFilterChanged(string value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    partial void OnInkFilterChanged(string value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
}
