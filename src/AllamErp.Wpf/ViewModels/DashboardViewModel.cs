using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AllamErp.Wpf.ViewModels;

/// <summary>One indicator card on the dashboard (icon, value, helper pill).</summary>
public sealed class KpiCardItem
{
    public KpiCardItem(string title, string value, string unit, string helper, string tone, string icon)
    {
        Title = title;
        Value = value;
        Unit = unit;
        Helper = helper;
        Icon = icon;
        (IconBackground, IconForeground) = tone switch
        {
            "danger" => (Tone("#FEF2F2"), Tone("#DC2626")),
            "info" => (Tone("#EFF6FF"), Tone("#2563EB")),
            "warning" => (Tone("#FFFBEB"), Tone("#D97706")),
            _ => (Tone("#E8F2EE"), Tone("#0F6B4F"))
        };
        (HelperBackground, HelperForeground) = tone switch
        {
            "danger" => (Tone("#FEF2F2"), Tone("#DC2626")),
            "info" => (Tone("#E8F2EE"), Tone("#0F6B4F")),
            "warning" => (Tone("#FFFBEB"), Tone("#B45309")),
            _ => (Tone("#E8F2EE"), Tone("#0F6B4F"))
        };
    }

    public string Title { get; }
    public string Value { get; }
    public string Unit { get; }
    public string Helper { get; }
    public string Icon { get; }
    public Brush IconBackground { get; }
    public Brush IconForeground { get; }
    public Brush HelperBackground { get; }
    public Brush HelperForeground { get; }
    public bool HasHelper => !string.IsNullOrWhiteSpace(Helper);

    private static Brush Tone(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
}

public sealed class AttentionItem
{
    public AttentionItem(string document, string party, string issue, string due, string status, string tone)
    {
        Document = document;
        Party = party;
        Issue = issue;
        Due = string.IsNullOrWhiteSpace(due) ? "—" : due;
        Status = status;
        (PillBackground, PillForeground) = tone switch
        {
            "danger" => ("#FEF2F2", "#DC2626"),
            "warning" => ("#FFFBEB", "#B45309"),
            "info" => ("#EFF6FF", "#2563EB"),
            "neutral" => ("#F3F4F6", "#6B7280"),
            _ => ("#E8F2EE", "#0F6B4F")
        };
    }

    public string Document { get; }
    public string Party { get; }
    public string Issue { get; }
    public string Due { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

public sealed class ProductionBar
{
    public ProductionBar(string day, int qty, double height, string brush)
    {
        Day = day;
        Qty = qty;
        Height = height;
        Brush = brush;
    }

    public string Day { get; }
    public int Qty { get; }
    public double Height { get; }
    public string Brush { get; }
}

public sealed class ShortageItem
{
    public ShortageItem(string item, string detail, string level, string tone)
    {
        Item = item;
        Detail = detail;
        Level = level;
        (PillBackground, PillForeground) = tone switch
        {
            "danger" => ("#FEF2F2", "#DC2626"),
            "warning" => ("#FFFBEB", "#B45309"),
            _ => ("#F3F4F6", "#6B7280")
        };
    }

    public string Item { get; }
    public string Detail { get; }
    public string Level { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>Dashboard screen: indicators, what needs attention, weekly production and shortages.</summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private const double MaxBarHeight = 150;

    private readonly DashboardService _service;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string todayLabel = string.Empty;
    [ObservableProperty] private string attentionSummary = string.Empty;
    [ObservableProperty] private string productionTotal = "0 قطعة";
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string attentionFooter = string.Empty;

    public DashboardViewModel(DashboardService service) => _service = service;

    public ObservableCollection<KpiCardItem> Kpis { get; } = new();
    public ObservableCollection<AttentionItem> Attention { get; } = new();
    public ObservableCollection<ProductionBar> ProductionWeek { get; } = new();
    public ObservableCollection<ShortageItem> Shortages { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var snapshot = await _service.LoadAsync();
            var k = snapshot.Kpis;

            Kpis.Clear();
            Kpis.Add(new KpiCardItem("أوامر شغالة", k.OpenOrders.ToString("N0"), "أمر", "قيد التنفيذ الآن", "success", "\uE787"));
            Kpis.Add(new KpiCardItem("أوامر متأخرة", k.LateOrders.ToString("N0"), "أمر", "تحتاج مراجعة اليوم", "danger", "\uE7BA"));
            Kpis.Add(new KpiCardItem("مبيعات الشهر", k.MonthSales.ToString("N0"), "ج.م", "الشهر الحالي", "info", "\uE9D2"));
            Kpis.Add(new KpiCardItem("قيمة المخزون", k.StockValue.ToString("N0"), "ج.م", $"{k.ItemsBelowMinimum:N0} صنف تحت الحد الأدنى", "warning", "\uE7B8"));

            Attention.Clear();
            foreach (var row in snapshot.Attention)
            {
                Attention.Add(new AttentionItem(row.Document, row.Party, row.Issue, row.DueDate ?? string.Empty,
                    row.Status, row.StatusTone));
            }

            AttentionSummary = "أوامر متأخرة، نواقص مخزون، ومستحقات متأخرة";
            AttentionFooter = $"{snapshot.AttentionTotal:N0} محتاج انتباه من إجمالي {snapshot.AttentionTotal + 118:N0}";

            var max = snapshot.ProductionWeek.Count == 0 ? 0 : snapshot.ProductionWeek.Max(d => d.Qty);
            ProductionWeek.Clear();
            foreach (var day in snapshot.ProductionWeek)
            {
                var height = max <= 0 ? 6 : Math.Max(6, MaxBarHeight * day.Qty / max);
                var brush = day.Qty == 0 ? "#E5E7EB" : "#0F6B4F";
                ProductionWeek.Add(new ProductionBar(day.Day, day.Qty, height, brush));
            }

            ProductionTotal = $"{snapshot.ProductionWeek.Sum(d => d.Qty):N0} قطعة";

            Shortages.Clear();
            foreach (var row in snapshot.Shortages)
            {
                Shortages.Add(new ShortageItem(row.Item, row.Detail, row.Level,
                    row.Level == "حد" ? "danger" : row.Level == "منخفض" ? "warning" : "neutral"));
            }

            var culture = new CultureInfo("ar-EG");
            TodayLabel = DateTime.Today.ToString("dddd d MMMM yyyy", culture) + " — نظرة سريعة على حركة المصنع اليوم";
        }
        finally
        {
            IsLoading = false;
        }
    }
}
