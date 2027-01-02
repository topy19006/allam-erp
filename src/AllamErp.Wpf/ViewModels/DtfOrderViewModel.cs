using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر تصميم في أمر DTF — الأبعاد والكمية وموافقة العميل.</summary>
public sealed partial class DtfDesignRowVm : ObservableObject
{
    public DtfDesignRowVm(string name = "", string width = "", string height = "", string qty = "1",
        bool allowRotation = true, bool approved = false)
    {
        this.name = name;
        widthCm = width;
        heightCm = height;
        this.qty = qty;
        allowRotationValue = allowRotation;
        customerApproved = approved;
    }

    [ObservableProperty] private string name;
    [ObservableProperty] private string widthCm;
    [ObservableProperty] private string heightCm;
    [ObservableProperty] private string qty;
    [ObservableProperty] private bool allowRotationValue;
    [ObservableProperty] private bool customerApproved;
    [ObservableProperty] private string imagePath = string.Empty;

    // عرض فقط: الحفظ بيرفض النص اللي مش رقم في BuildRequest قبل ما يتبني الطلب.
    public decimal WidthValue => DtfInput.TryParse(widthCm, out var width) ? width : 0m;
    public decimal HeightValue => DtfInput.TryParse(heightCm, out var height) ? height : 0m;
    public int QtyValue => DtfInput.TryParse(qty, out var quantity) ? (int)quantity : 0;

    public DtfDesignRequest ToRequest() => new(Name, WidthValue, HeightValue, QtyValue, AllowRotationValue,
        CustomerApproved, string.IsNullOrWhiteSpace(ImagePath) ? null : ImagePath);

}

public sealed record DtfCostLineRow(string Label, string Basis, string AmountText);

public sealed record DtfOption(int Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// أمر DTF: العميل والتصميمات والكمية والسعر، ونوع التشغيل (افتراضي القسم: طباعة للغير)،
/// وملكية المكنة ونسبة الهالك — والتكلفة بتتحسب من محرك الـDomain وتتعرض بند بند قبل الحفظ.
/// </summary>
public sealed partial class DtfOrderViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly DtfService _dtf;
    private readonly SalesService _sales;
    private int? _orderId;
    private int? _filmConsumableId;

    public DtfOrderViewModel(DtfService dtf, SalesService sales)
    {
        _dtf = dtf;
        _sales = sales;
        ModeOptions = new ObservableCollection<DtfOption>(OperationModes.All
            .Select(m => new DtfOption((int)m, OperationModes.TitleAr(m))));
        QualityOptions = new ObservableCollection<DtfOption>(DtfQualityMode.All
            .Select((q, index) => new DtfOption(index, DtfQualityMode.Label(q))));
        selectedMode = ModeOptions.First(o => o.Id == (int)OperationMode.PrintForOthers);
        selectedQuality = QualityOptions.First(o => o.Id == 1);
    }

    public ObservableCollection<DtfOption> Customers { get; } = new();
    public ObservableCollection<DtfOption> ModeOptions { get; }
    public ObservableCollection<DtfOption> QualityOptions { get; }
    public ObservableCollection<DtfDesignRowVm> Designs { get; } = new();
    public ObservableCollection<DtfCostLineRow> CostLines { get; } = new();

    [ObservableProperty] private DtfOption? selectedCustomer;
    [ObservableProperty] private DtfOption? selectedMode;
    [ObservableProperty] private DtfOption? selectedQuality;
    [ObservableProperty] private string jobName = string.Empty;
    [ObservableProperty] private string qtyRequired = "0";
    [ObservableProperty] private string sellingPriceTotal = "0";
    [ObservableProperty] private string wastePercent = "0";
    [ObservableProperty] private string whiteCoverage = "80";
    [ObservableProperty] private bool whiteInkMode = true;
    [ObservableProperty] private bool includePressing = true;
    [ObservableProperty] private bool machineOwned = true;
    [ObservableProperty] private bool blanksAreOurs;
    [ObservableProperty] private string blankUnitCost = "0";
    [ObservableProperty] private string dueDate = string.Empty;
    [ObservableProperty] private string notes = string.Empty;

    [ObservableProperty] private string title = "أمر DTF جديد";
    [ObservableProperty] private string subtitle = "أمر داخل قسم DTF — نوع التشغيل الافتراضي طباعة للغير";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private bool isExisting;
    [ObservableProperty] private bool hasCost;
    [ObservableProperty] private bool canApprove;

    [ObservableProperty] private string filmLength = "0.00";
    [ObservableProperty] private string sheetsCount = "0";
    [ObservableProperty] private string efficiency = "0.0";
    [ObservableProperty] private string materialsTotal = "0.00";
    [ObservableProperty] private string labourTotal = "0.00";
    [ObservableProperty] private string expensesTotal = "0.00";
    [ObservableProperty] private string wasteTotal = "0.00";
    [ObservableProperty] private string totalCost = "0.00";
    [ObservableProperty] private string costPerPiece = "0.00";
    [ObservableProperty] private string profit = "0.00";
    [ObservableProperty] private string marginPct = "0.00";
    [ObservableProperty] private string marginTone = "neutral";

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
        try
        {
            foreach (var customer in await _dtf.ListCustomersAsync())
                Customers.Add(new DtfOption(customer.Id, customer.Label));

            var requested = ScreenRequest.Peek("DtfOrder");
            if (requested is { } orderId)
            {
                ScreenRequest.Take("DtfOrder");
                await LoadExistingAsync(orderId);
                return;
            }

            // أرقام الحاسبة: بتمشي مع المستخدم لما يدوس «اعمل أمر» من حاسبة الربحية.
            if (DtfCalculatorHandoff.Peek() is { } handoff)
            {
                DtfCalculatorHandoff.Take();
                JobName = handoff.JobName;
                QtyRequired = handoff.QtyRequired.ToString(CultureInfo.InvariantCulture);
                SellingPriceTotal = handoff.SellingPriceTotal.ToString("0.##", CultureInfo.InvariantCulture);
                WastePercent = handoff.WastePercent.ToString("0.##", CultureInfo.InvariantCulture);
                WhiteCoverage = (handoff.WhiteCoveragePct ?? 0m).ToString("0.##", CultureInfo.InvariantCulture);
                WhiteInkMode = handoff.WhiteInkMode;
                MachineOwned = handoff.MachineOwned;
                BlanksAreOurs = handoff.BlanksAreOurs;
                _filmConsumableId = handoff.FilmConsumableId;
                BlankUnitCost = handoff.BlankUnitCost.ToString("0.##", CultureInfo.InvariantCulture);
                SelectedMode = ModeOptions.FirstOrDefault(o => o.Id == (int)handoff.Mode);
                SelectedQuality = QualityOptions.FirstOrDefault(o =>
                    o.Id == Array.IndexOf(DtfQualityMode.All, handoff.QualityMode));

                Designs.Clear();
                foreach (var design in handoff.Designs)
                {
                    Designs.Add(new DtfDesignRowVm(design.Name,
                        design.WidthCm.ToString("0.##", CultureInfo.InvariantCulture),
                        design.HeightCm.ToString("0.##", CultureInfo.InvariantCulture),
                        design.Qty.ToString(CultureInfo.InvariantCulture), design.AllowRotation,
                        design.CustomerApproved));
                }

                Notes = handoff.Notes ?? string.Empty;
                Message = "الأرقام جاية من حاسبة الربحية — اختار العميل واحفظ.";
                MessageTone = "neutral";
                return;
            }

            if (Designs.Count == 0) Designs.Add(new DtfDesignRowVm("التصميم الأول"));
            Message = "دخل الأبعاد والكمية واضغط «احسب التكلفة» — كل بند هيبان لوحده قبل الحفظ.";
            MessageTone = "neutral";
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }


    /// <summary>عامل في المرحلة الجاية: اسمه وسعر القطعة بتاعه فيها.</summary>
    public sealed record DtfStageWorker(int Id, string Name, decimal Rate);

    [ObservableProperty] private IReadOnlyList<DtfStageWorker> stageWorkers = Array.Empty<DtfStageWorker>();
    [ObservableProperty] private DtfStageWorker? stageWorker;

    /// <summary>
    /// عمال المرحلة الجاية بأسعارهم. الفشل مش بيمنع نقل المرحلة — بس بنقول للمستخدم
    /// إن القايمة ماتجابتش بدل ما يفتكر إن مفيش عمال.
    /// </summary>
    private async Task LoadStageWorkersAsync(int orderId)
    {
        try
        {
            var workers = await _dtf.StageWorkersAsync(orderId);
            StageWorkers = workers.Select(w => new DtfStageWorker(w.EmployeeId, w.Name, w.PieceRate)).ToList();
        }
        catch (Exception)
        {
            StageWorkers = Array.Empty<DtfStageWorker>();
            Message = "مش قادر أجيب عمال المرحلة — نقل المرحلة هيتسجل من غير أجر.";
            MessageTone = "warning";
        }

        StageWorker = null;
    }

    private async Task LoadExistingAsync(int orderId)
    {
        var detail = await _dtf.GetAsync(orderId);
        if (detail is null)
        {
            Message = "الأمر غير موجود.";
            MessageTone = "danger";
            return;
        }

        _orderId = orderId;
        IsExisting = true;
        await LoadStageWorkersAsync(orderId);
        Title = $"أمر {detail.Order.OrderNumber}";
        Subtitle = $"{detail.Order.JobName} · {DtfStage.Label(detail.Order.Stage)} · " +
                   OperationModes.TitleAr(detail.Order.Mode);

        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == detail.Order.CustomerId);
        JobName = detail.Order.JobName;
        QtyRequired = detail.Order.QtyRequired.ToString(CultureInfo.InvariantCulture);
        SellingPriceTotal = detail.Order.SellingPriceTotal.ToString("0.##", CultureInfo.InvariantCulture);
        WastePercent = detail.Order.WastePercent.ToString("0.##", CultureInfo.InvariantCulture);
        WhiteCoverage = detail.Order.WhiteCoveragePct.ToString("0.##", CultureInfo.InvariantCulture);
        WhiteInkMode = detail.Order.WhiteInkMode;
        MachineOwned = detail.Order.MachineOwned;
        _filmConsumableId = detail.Order.FilmConsumableId;
        SelectedMode = ModeOptions.FirstOrDefault(o => o.Id == (int)detail.Order.Mode);
        SelectedQuality = QualityOptions.FirstOrDefault(o => o.Id == Array.IndexOf(DtfQualityMode.All, detail.Order.QualityMode));
        Notes = detail.Order.Notes ?? string.Empty;
        DueDate = detail.Order.DueDate?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? string.Empty;

        Designs.Clear();
        foreach (var design in detail.Order.Designs)
        {
            Designs.Add(new DtfDesignRowVm(design.Name,
                design.WidthCm.ToString("0.##", CultureInfo.InvariantCulture),
                design.HeightCm.ToString("0.##", CultureInfo.InvariantCulture),
                design.Qty.ToString(CultureInfo.InvariantCulture), design.AllowRotation, design.CustomerApproved)
            {
                ImagePath = design.ImagePath ?? string.Empty
            });
        }

        CostLines.Clear();
        foreach (var line in detail.CostLines)
            CostLines.Add(new DtfCostLineRow(line.Description, line.Basis, MoneyFormat.Amount(line.Amount)));

        FilmLength = detail.Order.FilmLengthM.ToString("0.##", CultureInfo.InvariantCulture);
        SheetsCount = detail.Order.SheetsCount.ToString(CultureInfo.InvariantCulture);
        Efficiency = detail.Order.PackingEfficiencyPct.ToString("0.#", CultureInfo.InvariantCulture);
        TotalCost = MoneyFormat.Amount(detail.Order.EstimatedCostTotal);
        CostPerPiece = MoneyFormat.Amount(detail.Order.CostPerPiece);
        Profit = MoneyFormat.Amount(detail.Order.SellingPriceTotal - detail.Order.EstimatedCostTotal);
        // الهامش محفوظ على الأمر وقت التكلفة. لو سعر البيع كان صفر ساعتها، الرقم المحفوظ ٠
        // ومعناه «مفيش أساس»، مش «ربح صفر». الأساس (SellingPriceTotal) موجود على الأمر.
        MarginPct = detail.Order.SellingPriceTotal > 0m
            ? ArFormat.Percent(detail.Order.MarginPct, "0.##")
            : MoneyFormat.Placeholder;
        MarginTone = detail.Order.MarginPct < 0m ? "danger"
            : detail.Order.MarginPct < 20m ? "warning" : "success";
        HasCost = detail.CostLines.Count > 0;
        CanApprove = detail.Order.DesignApprovedAt is null && detail.Order.Status != DtfStatus.Cancelled;

        Message = "دي نسخة محفوظة — التكلفة اللي تحت هي اللي اتعتمدت وقت الإنشاء.";
        MessageTone = "neutral";
    }

    [RelayCommand]
    private void AddDesign() => Designs.Add(new DtfDesignRowVm($"تصميم {Designs.Count + 1}"));

    [RelayCommand]
    private void RemoveDesign(DtfDesignRowVm? row)
    {
        if (row is null) return;
        Designs.Remove(row);
    }

    /// تاريخ الأمر (شغل العميل) — مش تاريخ التسجيل. الافتراضي النهارده.
    [ObservableProperty] private DateTime? orderDate = DateTime.Today;

    /// <summary>رسالة موحّدة: بتسمّي الحقل والقيمة اللي اتكتبت — مش «قيمة غير صحيحة».</summary>
    private void FailNumber(string field, string? text)
    {
        Message = $"{field} «{text}» مش رقم — صحّحه قبل الحفظ.";
        MessageTone = "danger";
    }

    private DtfOrderRequest? BuildRequest(bool approve)
    {
        // النص اللي مش رقم كان بيتحوّل صفر وينزل في المستند من غير ما حد يعرف.
        if (!DtfInput.TryParse(WastePercent, out var waste)) { FailNumber("نسبة الهالك", WastePercent); return null; }
        if (!DtfInput.TryParse(QtyRequired, out var qty)) { FailNumber("الكمية المطلوبة", QtyRequired); return null; }
        if (!DtfInput.TryParse(SellingPriceTotal, out var sellingPrice)) { FailNumber("سعر البيع الإجمالي", SellingPriceTotal); return null; }
        if (!DtfInput.TryParse(BlankUnitCost, out var blankUnitCost)) { FailNumber("تكلفة البلانكة للقطعة", BlankUnitCost); return null; }
        foreach (var design in Designs)
        {
            if (!DtfInput.TryParse(design.WidthCm, out _)) { FailNumber($"عرض تصميم «{design.Name}»", design.WidthCm); return null; }
            if (!DtfInput.TryParse(design.HeightCm, out _)) { FailNumber($"ارتفاع تصميم «{design.Name}»", design.HeightCm); return null; }
            if (!DtfInput.TryParse(design.Qty, out _)) { FailNumber($"كمية تصميم «{design.Name}»", design.Qty); return null; }
        }

        decimal? whiteCoverage = null;
        if (!string.IsNullOrWhiteSpace(WhiteCoverage))
        {
            if (!DtfInput.TryParse(WhiteCoverage, out var parsedCoverage)) { FailNumber("نسبة تغطية الأبيض", WhiteCoverage); return null; }
            whiteCoverage = parsedCoverage;
        }

        return new(
        SelectedCustomer?.Id ?? 0,
        JobName,
        null,
        SelectedMode is null ? OperationMode.PrintForOthers : (OperationMode)SelectedMode.Id,
        MachineOwned,
        waste,
        null,
        null,
        QualityOptions.FirstOrDefault(o => o.Id == (SelectedQuality?.Id ?? 1))?.Id == 0
            ? DtfQualityMode.Draft
            : QualityOptions.FirstOrDefault(o => o.Id == (SelectedQuality?.Id ?? 1))?.Id == 1
                ? DtfQualityMode.Normal
                : DtfQualityMode.High,
        WhiteInkMode,
        whiteCoverage,
        IncludePressing,
        (int)qty,
        sellingPrice,
        DtfInput.TryParseDate(DueDate, out var parsedDue) ? parsedDue : (DateOnly?)null,
        string.IsNullOrWhiteSpace(Notes) ? null : Notes,
        Designs.Select(d => d.ToRequest()).ToList(),
        approve,
        BlanksAreOurs,
        blankUnitCost,
        _filmConsumableId,
        OrderDate is { } orderDate ? DateOnly.FromDateTime(orderDate) : null);
    }

    [RelayCommand]
    private async Task CalculateAsync()
    {
        if (!ValidateDueDate()) return;

        try
        {
            var request = BuildRequest(false);
            if (request is null) return;
            var preview = await _dtf.PreviewAsync(request);
            ApplyPreview(preview);
            var defectNote = DefectNote(preview.Cost);
            Message = defectNote is null
                ? "التكلفة محسوبة — راجع البنود وبعدين احفظ."
                : "التكلفة محسوبة — راجع البنود وبعدين احفظ. " + defectNote;
            MessageTone = defectNote is null ? "success" : "warning";
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    /// <summary>
    /// نسبة العيوب لما تكون أكبر من صفر بتظهر برقمها على الشاشة: الهالك اللي بيتحسب هو اللي في خانة الأمر،
    /// ونسبة القسم (لو المستخدم كتبها في الإعدادات) بتزوّد الخامات بمبلغ معروف — مفيش نسبة مستخبية في الأرقام.
    /// </summary>
    private static string? DefectNote(DtfCostResult cost) =>
        cost.DefectRatePct <= 0m
            ? null
            : $"نسبة العيوب من إعدادات القسم {cost.DefectRatePct:0.##}٪ زوّدت الخامات " +
              $"{MoneyFormat.Amount(cost.DefectExtraCost)} ج.م فوق الهالك اللي في الخانة.";

    private void ApplyPreview(DtfCostPreview preview)
    {        CostLines.Clear();
        foreach (var line in preview.Cost.Lines)
            CostLines.Add(new DtfCostLineRow(line.Label, line.Basis, MoneyFormat.Amount(line.Amount)));

        FilmLength = preview.Nesting.TotalFilmLengthM.ToString("0.##", CultureInfo.InvariantCulture);
        SheetsCount = preview.Nesting.Sheets.Count.ToString(CultureInfo.InvariantCulture);
        Efficiency = preview.Nesting.OverallEfficiencyPct.ToString("0.#", CultureInfo.InvariantCulture);
        MaterialsTotal = MoneyFormat.Amount(preview.Cost.MaterialsCost);
        LabourTotal = MoneyFormat.Amount(preview.Cost.LabourCost);
        ExpensesTotal = MoneyFormat.Amount(preview.Cost.ExpensesCost);
        WasteTotal = MoneyFormat.Amount(preview.Cost.WasteCost);
        TotalCost = MoneyFormat.Amount(preview.Cost.TotalCost);
        CostPerPiece = MoneyFormat.Amount(preview.Cost.CostPerTransfer);
        Profit = MoneyFormat.Amount(preview.Cost.Profit);
        // إيراد صفر = مفيش أساس للهامش. «٠٪» بتتقري «بعت بلا ربح»، والحقيقة إن مفيش سعر بيع.
        MarginPct = preview.Cost.Revenue > 0m
            ? ArFormat.Percent(preview.Cost.MarginPct, "0.##")
            : MoneyFormat.Placeholder;
        MarginTone = preview.Cost.IsLoss ? "danger" : preview.Cost.IsLowMargin ? "warning" : "success";
        HasCost = true;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!ValidateDueDate()) return;

        try
        {
            if (_orderId is { } existingId)
            {
                var updateRequest = BuildRequest(false);
                if (updateRequest is null) return;
                await _dtf.UpdateAsync(existingId, updateRequest);
                Message = "تم تحديث الأمر — التكلفة والهامش اتعادوا حسابهم.";
                MessageTone = "success";
                await LoadExistingAsync(existingId);
                return;
            }

            var createRequest = BuildRequest(false);
            if (createRequest is null) return;
            var id = await _dtf.CreateAsync(createRequest);
            _orderId = id;
            Message = "تم حفظ أمر DTF — التصميم مستني اعتماد قبل ما يتحرك للمرحلة اللي بعدها.";
            MessageTone = "success";
            await LoadExistingAsync(id);
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private async Task SaveAndApproveAsync()
    {
        if (!ValidateDueDate()) return;

        try
        {
            if (_orderId is { } existingId)
            {
                var approveRequest = BuildRequest(true);
                if (approveRequest is null) return;
                await _dtf.UpdateAsync(existingId, approveRequest);
                var detail = await _dtf.GetAsync(existingId);
                if (detail?.Order.DesignApprovedAt is null)
                    await _dtf.ApproveDesignAsync(existingId);

                Message = "تم تحديث الأمر واعتماد التصميم — جاهز لطباعة الفيلم.";
                MessageTone = "success";
                await LoadExistingAsync(existingId);
                return;
            }

            var approveCreateRequest = BuildRequest(true);
            if (approveCreateRequest is null) return;
            var id = await _dtf.CreateAsync(approveCreateRequest);
            _orderId = id;
            Message = "تم حفظ الأمر واعتماد التصميم — جاهز لطباعة الفيلم.";
            MessageTone = "success";
            await LoadExistingAsync(id);
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private async Task ApproveAsync()
    {
        if (_orderId is not { } id) return;

        try
        {
            await _dtf.ApproveDesignAsync(id);
            Message = "تم اعتماد التصميم — الأمر جاهز لطباعة الفيلم.";
            MessageTone = "success";
            await LoadExistingAsync(id);
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private async Task AdvanceAsync()
    {
        if (_orderId is not { } id) return;
        try
        {
            var next = await _dtf.AdvanceStageAsync(id, employeeId: StageWorker?.Id,
                pieceRate: StageWorker?.Rate ?? 0m);
            Message = StageWorker is null
                ? $"اتنقل لمرحلة {DtfStage.Label(next)} — من غير عامل، فالأجر ماتسجلش."
                : $"اتنقل لمرحلة {DtfStage.Label(next)} — وأجر {StageWorker.Name} اتسجل.";
            MessageTone = StageWorker is null ? "warning" : "success";
            await LoadExistingAsync(id);
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }


    /// <summary>
    /// فاتورة من أمر DTF. الوصلة موجودة في الخدمة (SalesService.CreateInvoiceFromDtfAsync) وبتسجّل
    /// قيد اليومية (مدينين · إيراد · ضريبة مخرجات)، بس مكانش فيه زرار بيوصلها من الشاشة —
    /// فالأمر كان بيتسلّم وميتفوترش، وإيراده مايدخلش الحسابات. الزرار ده هو الوصلة.
    /// </summary>
    [RelayCommand]
    private async Task IssueInvoiceAsync()
    {
        if (_orderId is not { } id)
        {
            Message = "احفظ الأمر الأول، وبعدها اعمل الفاتورة.";
            MessageTone = "warning";
            return;
        }

        try
        {
            var issued = await _sales.CreateInvoiceFromDtfAsync(id);
            if (issued.IsFailure)
            {
                Message = issued.Error.Message;
                MessageTone = "warning";
                return;
            }

            Message = $"اتعملت فاتورة {issued.Value.InvoiceNumber} — والقيد اتسجل في اليومية.";
            MessageTone = "success";
            await LoadExistingAsync(id);
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    /// <summary>
    /// تسليم الأمر للعميل. الحالة «تم التسليم» كانت موجودة في الخدمة (MarkDeliveredAsync) بس
    /// مفيش زرار بيوصلها من الشاشة، فالأمر كان بيفضل «مكتمل» للأبد ومحدش يقدر يقفل الدورة.
    /// </summary>
    [RelayCommand]
    private async Task DeliverAsync()
    {
        if (_orderId is not { } id)
        {
            Message = "احفظ الأمر الأول، وبعدها سلّمه.";
            MessageTone = "warning";
            return;
        }

        try
        {
            var delivered = await _dtf.MarkDeliveredAsync(id);
            if (delivered.IsFailure)
            {
                Message = delivered.Error.Message;
                MessageTone = "warning";
                return;
            }

            Message = "اتسجل تسليم الأمر للعميل.";
            MessageTone = "success";
            await LoadExistingAsync(id);
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private void OpenBoard() => ShellNavigation.Show("Dtf");

    /// <summary>تاريخ التسليم لو مكتوب لازم يتقرأ — ما ينفعش يتشال في صمت.</summary>
    private bool ValidateDueDate()
    {
        if (string.IsNullOrWhiteSpace(DueDate)) return true;
        if (DtfInput.TryParseDate(DueDate, out _)) return true;

        Message = $"تاريخ التسليم ({DueDate}) مش مفهوم — اكتبه 2026-12-31 أو 31/12/2026.";
        MessageTone = "danger";
        return false;
    }
}
