using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر أمر في جدول قسم الخياطة — النصوص جاهزة للعرض والأرقام LTR.</summary>
public sealed class SewingOrderItem
{
    public SewingOrderItem(SewingOrderRow row)
    {
        Id = row.Id;
        CustomerId = row.CustomerId;
        Qty = row.Qty;
        Revenue = row.Revenue;
        Cost = row.Cost;
        Profit = row.Profit;
        Status = row.Status;
        OrderNumber = row.OrderNumber;
        CustomerName = row.CustomerName;
        ProductName = string.IsNullOrWhiteSpace(row.ProductName) ? "بدون اسم صنف" : row.ProductName!;
        QtyText = ArFormat.Number(row.Qty);
        ModeLabel = row.ModeLabel;
        DueText = row.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        StatusLabel = row.StatusLabel;
        Progress = row.Progress;
        RevenueText = ArFormat.Number(row.Revenue, "N2");
        CostText = ArFormat.Number(row.Cost, "N2");
        ProfitText = ArFormat.Number(row.Profit, "N2");
        MarginText = ArFormat.Percent(row.MarginPct, "0.#");
        IsOverdue = row.IsOverdue;
        ProfitBrush = row.Profit < 0m ? "#B42318" : "#0B4A38";
        StatusTone = row.Status switch
        {
            "done" or "completed" => "#E7F3EC",
            "delivered" => "#E8EEF9",
            "in_progress" or "inprogress" => "#FBF1DD",
            "cancelled" => "#FBE9E7",
            _ => "#F1EEE9"
        };
        StatusInk = row.Status switch
        {
            "done" or "completed" => "#0B4A38",
            "delivered" => "#1B4C8C",
            "in_progress" or "inprogress" => "#8C6420",
            "cancelled" => "#B42318",
            _ => "#5C5449"
        };
        SearchBlob = $"{row.OrderNumber} {row.CustomerName} {row.ProductName}".ToLowerInvariant();
        MonthKey = $"{row.OrderDate.Year:D4}-{row.OrderDate.Month:D2}";
    }

    public int Id { get; }
    public int CustomerId { get; }
    public int Qty { get; }
    public decimal Revenue { get; }
    public decimal Cost { get; }
    public decimal Profit { get; }
    public string Status { get; }
    public string OrderNumber { get; }
    public string CustomerName { get; }
    public string ProductName { get; }
    public string QtyText { get; }
    public string ModeLabel { get; }
    public string DueText { get; }
    public string StatusLabel { get; }
    public string StatusTone { get; }
    public string StatusInk { get; }
    public string Progress { get; }
    public string RevenueText { get; }
    public string CostText { get; }
    public string ProfitText { get; }
    public string ProfitBrush { get; }
    public string MarginText { get; }
    public bool IsOverdue { get; }
    public string SearchBlob { get; }
    public string MonthKey { get; }
}

/// <summary>بند في ورقة تكلفة الأمر على الشاشة.</summary>
public sealed record SewingCostLineItem(string Label, string Description, string AmountText, string AmountBrush);

/// <summary>
/// قسم الخياطة: أوامر القسم بتتعمل من الفورم بتاعه (<see cref="SewingOrderFormViewModel"/> —
/// نفس الفورم اللي شاشة الأوامر الموحّدة بتنادي عليه)، وبتتفتح هنا بتكلفتها وربحها بند بند.
/// </summary>
public sealed partial class SewingViewModel : ObservableObject
{
    private readonly SewingService _sewing;
    private readonly SettingsService _settings;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private List<SewingOrderItem> _all = new();

    public SewingViewModel(SewingService sewing, SewingOrderFormViewModel form, SettingsService settings,
        ICurrentUser currentUser, IClock clock)
    {
        _sewing = sewing;
        _settings = settings;
        _currentUser = currentUser;
        _clock = clock;
        Form = form;
        Form.Saved += OnOrderSaved;
        CanViewCost = currentUser.CanViewCost;
    }

    /// <summary>فورم أمر الخياطة — القسم بيسجّله كـ <see cref="Navigation.IDepartmentOrderForm"/>.</summary>
    public SewingOrderFormViewModel Form { get; }

    public bool CanViewCost { get; }

    public ObservableCollection<SewingOrderItem> Orders { get; } = new();
    public ObservableCollection<SewingCostLineItem> DetailLines { get; } = new();

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string subtitle = "أوامر الخياطة بتتعمل من هنا — القسم بيملك أمره من لحظة الإنشاء.";
    [ObservableProperty] private string kpiOpen = "0";
    [ObservableProperty] private string kpiPieces = "0";
    [ObservableProperty] private string kpiLate = "0";
    [ObservableProperty] private string kpiRevenue = "0.00";
    [ObservableProperty] private string kpiProfit = "0.00";
    [ObservableProperty] private string kpiProfitBrush = "#0B4A38";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusFilter = "all";
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string messageTone = "info";

    [ObservableProperty] private SewingOrderItem? selectedOrder;
    [ObservableProperty] private bool hasSelection;
    [ObservableProperty] private string detailNumber = "—";
    [ObservableProperty] private string detailCustomer = "—";
    [ObservableProperty] private string detailProduct = "—";
    [ObservableProperty] private string detailMode = "—";
    [ObservableProperty] private string detailQty = "0";
    [ObservableProperty] private string detailDue = "—";
    [ObservableProperty] private string detailStatus = "—";
    [ObservableProperty] private string detailRevenue = "0.00";
    [ObservableProperty] private string detailCost = "0.00";
    [ObservableProperty] private string detailProfit = "0.00";
    [ObservableProperty] private string detailMargin = "0%";
    [ObservableProperty] private string detailUnitCost = "0.00";
    [ObservableProperty] private string detailSuggested = "0.00";
    [ObservableProperty] private string detailFabricNote = string.Empty;
    [ObservableProperty] private string detailProfitBrush = "#0B4A38";
    [ObservableProperty] private bool detailIsLoss;

    public string CurrentMonthLabel =>
        _clock.Today.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("ar-EG"));

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var rows = await _sewing.ListAsync(null, null);
            _all = rows.Select(r => new SewingOrderItem(r)).ToList();
            ApplyFilter();
            UpdateKpis();

            if (SelectedOrder is not null)
            {
                var keep = _all.FirstOrDefault(o => o.Id == SelectedOrder.Id);
                if (keep is not null) SelectedOrder = keep;
                else
                {
                    SelectedOrder = null;
                    HasSelection = false;
                }
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void UpdateKpis()
    {
        var open = _all.Where(o => o.Status is not ("delivered" or "cancelled")).ToList();
        KpiOpen = ArFormat.Number(open.Count);
        KpiPieces = ArFormat.Number(open.Sum(o => o.Qty));
        KpiLate = ArFormat.Number(_all.Count(o => o.IsOverdue));

        var month = $"{_clock.Today.Year:D4}-{_clock.Today.Month:D2}";
        var monthRows = _all.Where(o => o.MonthKey == month).ToList();
        var revenue = monthRows.Sum(o => o.Revenue);
        var profit = monthRows.Sum(o => o.Profit);
        KpiRevenue = ArFormat.Number(revenue, "N2");
        KpiProfit = ArFormat.Number(profit, "N2");
        KpiProfitBrush = profit < 0m ? "#B42318" : "#0B4A38";
    }

    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim().ToLowerInvariant();
        var status = (StatusFilter ?? "all").Trim();

        var filtered = _all.Where(o =>
        {
            if (term.Length > 0 && !o.SearchBlob.Contains(term, StringComparison.Ordinal)) return false;
            return status switch
            {
                "new" => o.Status is "new" or "pending",
                "running" => o.Status is "in_progress" or "inprogress",
                "done" => o.Status is "done" or "completed",
                "delivered" => o.Status == "delivered",
                _ => true
            };
        }).ToList();

        Orders.Clear();
        foreach (var order in filtered) Orders.Add(order);
        IsEmpty = Orders.Count == 0;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    [RelayCommand]
    private void Filter(string? status)
    {
        StatusFilter = string.IsNullOrWhiteSpace(status) ? "all" : status!;
        ApplyFilter();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
        StatusFilter = "all";
        ApplyFilter();
    }

    partial void OnSelectedOrderChanged(SewingOrderItem? value)
    {
        HasSelection = value is not null;
        if (value is not null && !Form.IsOpen) _ = LoadDetailAsync(value.Id);
    }

    private async Task LoadDetailAsync(int orderId)
    {
        DetailLines.Clear();
        var detail = await _sewing.GetAsync(orderId);
        if (detail is null)
        {
            HasSelection = false;
            return;
        }

        DetailNumber = detail.OrderNumber;
        DetailCustomer = detail.CustomerName;
        DetailProduct = string.IsNullOrWhiteSpace(detail.ProductName) ? "بدون اسم صنف" : detail.ProductName!;
        DetailMode = detail.ModeLabel;
        DetailQty = ArFormat.Number(detail.Qty);
        DetailDue = detail.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        DetailStatus = SewingService.StatusLabel(detail.Status);
        DetailRevenue = ArFormat.Number(detail.Costing.Revenue, "N2");
        DetailCost = ArFormat.Number(detail.Costing.TotalCost, "N2");
        DetailProfit = ArFormat.Number(detail.Costing.Profit, "N2");
        DetailMargin = ArFormat.Percent(detail.Costing.MarginPct, "0.#");
        DetailUnitCost = ArFormat.Number(detail.Costing.UnitCost, "N2");
        DetailSuggested = ArFormat.Number(detail.Costing.SuggestedPricePerPiece, "N2");
        DetailProfitBrush = detail.Costing.Profit < 0m ? "#B42318" : "#0B4A38";
        DetailIsLoss = detail.Costing.Profit < 0m;
        DetailFabricNote = detail.Costing.FabricInCost
            ? "القماش داخل في التكلفة (لحسابي)."
            : "القماش مستبعد من التكلفة — بضاعة العميل.";

        foreach (var line in detail.Lines)
        {
            DetailLines.Add(new SewingCostLineItem(line.Label, line.Description,
                ArFormat.Number(line.Amount, "N2"), line.Amount == 0m ? "#8A8073" : "#1F1B16"));
        }
    }

    /// <summary>«+ أمر جديد» — الفورم بيفتح جوه القسم، مش في شاشة تانية.</summary>
    [RelayCommand]
    private async Task NewOrderAsync() => await Form.OpenNewAsync();

    [RelayCommand]
    private async Task EditOrderAsync()
    {
        if (SelectedOrder is null) return;
        await Form.OpenExistingAsync(SelectedOrder.Id);
    }

    private async void OnOrderSaved(object? sender, int orderId)
    {
        await LoadAsync();
        SelectedOrder = _all.FirstOrDefault(o => o.Id == orderId);
        Message = "اتحفظ الأمر في قسم الخياطة.";
        MessageTone = "success";
        HasMessage = true;
    }

    /// <summary>فتح ورقة التشغيل الكاملة للأمر المفتوح.</summary>
    [RelayCommand]
    private void OpenWorkSheet()
    {
        if (SelectedOrder is null) return;
        Navigation.ScreenRequest.Set("ProductionOrderSheet", SelectedOrder.Id);
        Navigation.ShellNavigation.Show("ProductionOrderSheet");
    }

    /// <summary>ورقة المصنعية A4 (أبيض وأسود، موفّرة للحبر) — للعميل في CMT.</summary>
    [RelayCommand]
    private async Task PrintFeeSheetAsync()
    {
        if (SelectedOrder is null) return;
        var detail = await _sewing.GetAsync(SelectedOrder.Id);
        if (detail is null) return;

        HasMessage = false;
        try
        {
            var rows = detail.Stages
                .Select(s => new Infrastructure.Reporting.SewingFeeSheetRow(
                    s.StageName,
                    s.Qty.ToString("N0", CultureInfo.InvariantCulture),
                    s.FeePerPiece.ToString("N2", CultureInfo.InvariantCulture),
                    (s.FeePerPiece * s.Qty).ToString("N2", CultureInfo.InvariantCulture)))
                .ToList();

            var model = new Infrastructure.Reporting.SewingFeeSheetModel(
                Infrastructure.Reporting.CompanyHeader.Default,
                detail.OrderNumber,
                detail.CustomerName,
                detail.ProductName,
                detail.OrderDate,
                detail.DueDate,
                detail.Qty,
                detail.ModeLabel,
                rows,
                detail.Costing.Revenue,
                detail.Costing.UnitRevenue,
                detail.PaymentTermsNote);

            var folder = Services.PrintService.PrintFolder;
            var path = System.IO.Path.Combine(folder, $"ورقة-مصنعية-{detail.OrderNumber}.pdf");
            Infrastructure.Reporting.SewingPrints.FeeSheet(model).GeneratePdf(path);
            Services.PrintService.Open(path);
            Message = $"اتحفظت ورقة المصنعية: {path}";
            MessageTone = "success";
            HasMessage = true;
        }
        catch (Exception ex)
        {
            Message = $"تعذّر تجهيز الورقة: {ex.Message}";
            MessageTone = "danger";
            HasMessage = true;
        }
    }
}
