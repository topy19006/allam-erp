using System.Collections.ObjectModel;
using System.Windows;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Shared;
using QuestPDF.Fluent;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record OrderSheetOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record OrderStageRow(string Stage, string Completed, string Remaining, string StatusLabel,
    string StatusBrush);

public sealed record OrderDeliveryRow(string Number, string Date, string Qty);

public sealed record OrderIssueRow(string Number, string Date, string Lines, string Cost);

public sealed record OrderCostRow(string Category, string Description, string Estimated, string Actual);

/// <summary>مرحلة في ستيبر رأس الأمر: خلصت / الحالية / لسه.</summary>
public sealed class OrderStepperItem
{
    public OrderStepperItem(string name, bool isDone, bool isCurrent)
    {
        Name = name;
        IsDone = isDone;
        IsCurrent = isCurrent;
    }

    public string Name { get; }
    public bool IsDone { get; }
    public bool IsCurrent { get; }
    public string StateKey => IsCurrent ? "current" : IsDone ? "done" : "pending";
}

/// <summary>
/// صفحة الأمر الكاملة: الكمية والمراحل والصرف والتسليمات والتكلفة الفعلية جنب المقدرة في شاشة واحدة،
/// بدل ما المستخدم يتنقل بين شاشات. الشاشة قراءة بس — التسجيل بيتم من شاشاته.
/// </summary>
public sealed partial class ProductionOrderSheetViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveWorkSheetPdfCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly IAppDbContext _db;
    private readonly ProductionService _production;
    private readonly ProfitabilityService _profitability;
    private readonly SettingsService _settings;
    private readonly IClock _clock;
    private bool _loading;

    /// <summary>اسم الشركة من الإعدادات — بيتقرأ مرة واحدة عند التحميل بدل حجز ثريد الواجهة.</summary>
    private string _companyName = "علام تكستايل";

    public ProductionOrderSheetViewModel(IAppDbContext db, ProductionService production,
        ProfitabilityService profitability, SettingsService settings, IClock clock)
    {
        _db = db;
        _production = production;
        _profitability = profitability;
        _settings = settings;
        _clock = clock;
    }

    public ObservableCollection<OrderSheetOption> Orders { get; } = new();
    public ObservableCollection<OrderStageRow> Stages { get; } = new();
    public ObservableCollection<OrderDeliveryRow> Deliveries { get; } = new();
    public ObservableCollection<OrderIssueRow> Issues { get; } = new();
    public ObservableCollection<OrderCostRow> Costs { get; } = new();
    public ObservableCollection<OrderStepperItem> Stepper { get; } = new();

    [ObservableProperty] private OrderSheetOption? selectedOrder;
    [ObservableProperty] private string orderNumber = "—";
    [ObservableProperty] private string customerName = "—";
    [ObservableProperty] private string productName = "—";
    [ObservableProperty] private string dueLabel = "—";
    [ObservableProperty] private string statusLabel = "—";
    [ObservableProperty] private string qtyLabel = "0";
    [ObservableProperty] private string deliveredLabel = "0";
    [ObservableProperty] private string remainingLabel = "0";
    [ObservableProperty] private string estimatedLabel = "0.00";
    [ObservableProperty] private string actualLabel = "0.00";
    [ObservableProperty] private string varianceLabel = "0.00";
    [ObservableProperty] private string variancePercentLabel = "0٪";
    [ObservableProperty] private string varianceBrush = "#1F1B16";
    /// <summary>التكلفة الحقيقية اتحركت بعد الإغلاق — بنقول كده بدل ما نعرض رقم قديم كأنه نهائي.</summary>
    [ObservableProperty] private bool hasCostDrift;
    [ObservableProperty] private string costDriftLabel = string.Empty;
    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string activeStageName = string.Empty;
    [ObservableProperty] private bool isPreviewOpen;
    [ObservableProperty] private double previewMargin = 12;
    [ObservableProperty] private object? previewContent;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            _companyName = await _settings.GetAsync(SettingKeys.CompanyName) ?? _companyName;

            Orders.Clear();
            foreach (var order in await _db.ProductionOrders.AsNoTracking()
                         .Where(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing)
                         .OrderByDescending(o => o.Id).Take(60).ToListAsync())
            {
                Orders.Add(new OrderSheetOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
            }

            // الوصول من «جدول المراحل»: ورقة التشغيل بتفتح على نفس الأمر.
            var requested = Navigation.ScreenRequest.Take("ProductionOrderSheet");
            SelectedOrder = (requested is int orderId ? Orders.FirstOrDefault(o => o.Id == orderId) : null)
                            ?? SelectedOrder ?? Orders.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSelectedOrderChanged(OrderSheetOption? value)
    {
        if (!_loading && value is not null) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            Stages.Clear();
            Stepper.Clear();
            Deliveries.Clear();
            Issues.Clear();
            Costs.Clear();

            if (SelectedOrder is null)
            {
                OrderNumber = "—";
                return;
            }

            var order = await _db.ProductionOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
            if (order is null) return;

            OrderNumber = order.OrderNumber;
            ProductName = string.IsNullOrWhiteSpace(order.ProductName) ? "بدون اسم صنف" : order.ProductName!;
            CustomerName = await _db.Customers.AsNoTracking().Where(c => c.Id == order.CustomerId)
                                 .Select(c => c.Name).FirstOrDefaultAsync() ?? "—";
            DueLabel = order.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            StatusLabel = StatusArabic(order.Status);
            QtyLabel = order.Qty.ToString("N0", CultureInfo.InvariantCulture);

            // المراحل
            var progress = await _db.OrderStageProgress.AsNoTracking()
                .Where(p => p.ProductionOrderId == order.Id).ToListAsync();
            var stages = await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
            foreach (var stage in stages)
            {
                var row = progress.FirstOrDefault(p => p.StageId == stage.Id);
                var completed = row?.QtyCompleted ?? 0;
                var remaining = OrderSheetMath.RemainingToDeliver(order.Qty, completed);
                var status = row?.Status ?? "pending";
                Stages.Add(new OrderStageRow(stage.Name,
                    completed.ToString("N0", CultureInfo.InvariantCulture),
                    remaining.ToString("N0", CultureInfo.InvariantCulture),
                    StatusArabic(status), StatusBrush(status)));
            }

            // ستيبر المراحل: قص ← طباعة ← خياطة ← تسليم
            var stepperItems = new List<OrderStepperItem>();
            var currentFound = false;
            foreach (var stage in stages)
            {
                var row = progress.FirstOrDefault(p => p.StageId == stage.Id);
                if (row is null) continue;
                var isDone = row.Status is "done" or "completed" or "delivered" || row.QtyCompleted >= order.Qty;
                var isCurrent = !isDone && !currentFound;
                if (isCurrent) currentFound = true;
                stepperItems.Add(new OrderStepperItem(stage.Name, isDone, isCurrent));
            }

            stepperItems.Add(new OrderStepperItem("تسليم", order.Status == "delivered", !currentFound));
            foreach (var item in stepperItems) Stepper.Add(item);
            ActiveStageName = stepperItems.FirstOrDefault(i => i.IsCurrent)?.Name ?? string.Empty;

            // التسليمات
            var deliveries = await _db.DeliveryNotes.AsNoTracking()
                .Where(d => d.ProductionOrderId == order.Id).OrderBy(d => d.DeliveryDate).ToListAsync();
            var delivered = 0;
            foreach (var delivery in deliveries)
            {
                delivered += delivery.Qty;
                Deliveries.Add(new OrderDeliveryRow(delivery.DeliveryNumber,
                    delivery.DeliveryDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    delivery.Qty.ToString("N0", CultureInfo.InvariantCulture)));
            }

            DeliveredLabel = delivered.ToString("N0", CultureInfo.InvariantCulture);
            RemainingLabel = OrderSheetMath.RemainingToDeliver(order.Qty, delivered)
                .ToString("N0", CultureInfo.InvariantCulture);

            // الصرف
            var issues = await _db.MaterialIssues.AsNoTracking()
                .Where(i => i.ProductionOrderId == order.Id).Include(i => i.Lines).ToListAsync();
            foreach (var issue in issues)
            {
                var cost = issue.Lines.Sum(l => l.TotalCost);
                Issues.Add(new OrderIssueRow(issue.IssueNumber,
                    issue.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    issue.Lines.Count.ToString("N0", CultureInfo.InvariantCulture) + " بند",
                    Money(cost)));
            }

            // التكلفة: المقدر والفعلي جنب بعض
            var costLines = await _db.OrderCostLines.AsNoTracking()
                .Where(l => l.ProductionOrderId == order.Id).ToListAsync();
            foreach (var line in costLines)
            {
                Costs.Add(new OrderCostRow(SewingCostCategories.Label(line.Category), line.Description ?? "—",
                    Money(line.Estimated), Money(line.Actual)));
            }

            var estimated = order.EstimatedCost;
            if (estimated == 0m) estimated = costLines.Sum(l => l.Estimated);
            var actual = OrderSheetMath.ActualCost(costLines.Select(l => l.Actual), order.ActualCost);

            EstimatedLabel = Money(estimated);
            ActualLabel = Money(actual);
            var variance = OrderSheetMath.Variance(actual, estimated);
            VarianceLabel = Money(variance);
            VariancePercentLabel = AllamErp.Wpf.Formatting.MoneyFormat.Percent(
                OrderSheetMath.VariancePercent(actual, estimated));
            VarianceBrush = variance > 0m ? "#B42318" : variance < 0m ? "#0B4A38" : "#1F1B16";

            // الأمر المقفول بيتقرا بتكلفته المثبتة. لو الحركات بتقول رقم تاني (هالك أو خامات
            // اتسجلت بعد الإغلاق) بنقول الفرق ونطلب إعادة الإغلاق — من غير ما نمنع العملية نفسها.
            var profit = await _profitability.OrderProfitAsync(order.Id);
            HasCostDrift = profit?.HasCostDrift == true;
            CostDriftLabel = HasCostDrift
                ? $"التكلفة الحقيقية اتغيرت بعد الإغلاق بـ {Money(profit!.CostDrift!.Value)} — " +
                  "افتح الأمر وأعد إغلاقه عشان الرقم المثبت يتحدّث."
                : string.Empty;
        }
        finally
        {
            IsLoading = false;
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    /// <summary>الدوس على مرحلة في الستيبر بيحددها في الجدول تحت.</summary>
    [RelayCommand]
    private void SelectStage(OrderStepperItem? item)
    {
        if (item is not null) ActiveStageName = item.Name;
    }

    /// <summary>نسخ الأمر: أمر جديد بنفس المواصفات والكميات بدل ما تتكتب من الأول.</summary>
    [RelayCommand]
    private async Task CopyOrderAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null) return;

        var source = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
        if (source is null) return;

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "نسخ أمر تشغيل",
            $"{source.OrderNumber} — {source.ProductName}: أمر جديد بنفس المواصفات والكمية {source.Qty}.",
            "انسخ الأمر");
        if (!confirmed) return;

        var today = _clock.Today;
        var request = new ProductionOrderRequest(source.CustomerId, source.Department, source.ProductionMode,
            today, today.AddDays(7), source.Qty, source.SalePrice, source.TargetMarginPct,
            source.PaymentTermsNote, source.EstimatedCost);

        var result = await _production.CreateOrderAsync(request);
        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر نسخ الأمر.";
            HasMessage = true;
            return;
        }

        Message = $"اتعمل أمر جديد {result.Value.OrderNumber} بنسخ {source.OrderNumber}.";
        HasMessage = true;
        await LoadAsync();
        var created = Orders.FirstOrDefault(o => o.Id == result.Value.Id);
        if (created is not null) SelectedOrder = created;
    }

    /// <summary>معاينة A4 قبل الطباعة — نفس الورقة اللي هتطلع، وبهامش تعدّله.</summary>
    [RelayCommand]
    private void TogglePreview()
    {
        IsPreviewOpen = !IsPreviewOpen;
        if (IsPreviewOpen) BuildPreview();
    }

    partial void OnPreviewMarginChanged(double value)
    {
        if (IsPreviewOpen) BuildPreview();
    }

    private void BuildPreview()
    {
        // اسم الشركة اتقرأ مع تحميل الشاشة — مفيش انتظار متزامن على ثريد الواجهة هنا.
        var company = _companyName;

        var model = new Controls.ProdHr.PaperSheet.Model
        {
            Company = company,
            Title = "ورقة تشغيل",
            Code = OrderNumber,
            Subtitle = "أمر تشغيل ومراحل وكميات",
            FooterNote = "الورقة دي بتتطبع من نظام علام تكستايل — أي تعديل بعد الطباعة يتسجل في سجل التغييرات.",
            PageLabel = "صفحة 1 من 1"
        };
        model.Meta.Add(("العميل", CustomerName));
        model.Meta.Add(("الصنف", ProductName));
        model.Meta.Add(("التسليم", DueLabel));
        model.Meta.Add(("الحالة", StatusLabel));
        model.Meta.Add(("الكمية", QtyLabel));
        model.Meta.Add(("المتبقي", RemainingLabel));

        model.Columns.AddRange(new[] { "المرحلة", "المكتمل", "المتبقي", "الحالة" });
        model.Weights.AddRange(new[] { 1.4, 1.0, 1.0, 1.0 });
        foreach (var stage in Stages)
        {
            model.Rows.Add(new[] { stage.Stage, stage.Completed, stage.Remaining, stage.StatusLabel });
        }

        PreviewContent = Controls.ProdHr.PaperSheet.Build(model, PreviewMargin);
    }

    /// <summary>حفظ ورقة التشغيل PDF بقالب A4 (هوامش ١٢مم، ترويسة الورشة ورقم الأمر، رقم صفحة).</summary>
    [RelayCommand]
    private async Task SaveWorkSheetPdfAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null)
        {
            Message = "اختار أمر إنتاج الأول عشان تحفظ كارت التشغيل.";
            HasMessage = true;
            return;
        }

        var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
        if (order is null) return;

        var model = new AllamErp.Infrastructure.Reporting.WorkSheetPrintModel(
            AllamErp.Infrastructure.Reporting.CompanyHeader.Default,
            OrderNumber, CustomerName, ProductName, DueLabel, StatusLabel,
            order.Qty,
            int.TryParse(DeliveredLabel, out var delivered) ? delivered : 0,
            int.TryParse(RemainingLabel, out var remaining) ? remaining : 0,
            Stages.Select(st => new AllamErp.Infrastructure.Reporting.WorkSheetStageRow(
                st.Stage, st.Completed, st.Remaining, st.StatusLabel)).ToList(),
            _clock.Today);

        var folder = Services.PrintService.PrintFolder;
        var path = System.IO.Path.Combine(folder, $"ورقة-تشغيل-{OrderNumber}.pdf");
        try
        {
            AllamErp.Infrastructure.Reporting.WorkSheetPrints.WorkSheet(model).GeneratePdf(path);
            Services.PrintService.Open(path);
            Message = $"اتحفظت ورقة التشغيل: {path}";
            HasMessage = true;
        }
        catch (Exception ex)
        {
            Message = $"تعذّر تجهيز الورقة: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
            HasMessage = true;
        }
    }

    /// <summary>طباعة المعاينة زي ما هي.</summary>
    [RelayCommand]
    private void PrintPreview()
    {
        if (PreviewContent is not FrameworkElement sheet) return;
        var dialog = new System.Windows.Controls.PrintDialog();
        if (dialog.ShowDialog() != true) return;
        try
        {
            dialog.PrintVisual(sheet, $"ورقة تشغيل {OrderNumber}");
        }
        catch (Exception ex)
        {
            Message = $"تعذّرت الطباعة: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
            HasMessage = true;
        }
    }

    /// <summary>
    /// المبالغ والفروق بتتلف في عزل LTR — من غيره الفرق السالب «-3.40» كان بيطلع
    /// «40.3-» أو «؛.40» في الكارت، والنسبة «-100٪» كانت بتتقلب.
    /// </summary>
    private static string Money(decimal value) => AllamErp.Wpf.Formatting.MoneyFormat.Amount(value);

    private static string StatusArabic(string status) => status switch
    {
        "new" => "جديد",
        "pending" => "لم تبدأ",
        "in_progress" or "inprogress" => "شغّالة",
        "done" or "completed" => "خلصت",
        "delivered" => "اتسلّم",
        "cancelled" => "ملغي",
        "on_hold" => "موقوفة",
        _ => status
    };

    private static string StatusBrush(string status) => status switch
    {
        "done" or "completed" or "delivered" => "#0B4A38",
        "in_progress" or "inprogress" => "#B98A2E",
        "cancelled" => "#B42318",
        _ => "#8A8073"
    };
}
