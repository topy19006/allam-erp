using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AllamErp.Wpf.ViewModels;

/// <summary>One indicator card on the dashboard: icon, value, sparkline or helper pill.</summary>
public sealed class KpiCardItem
{
    public KpiCardItem(string title, string value, string unit, string helper, string tone, string icon,
        IReadOnlyList<double>? spark)
    {
        Title = title;
        Value = value;
        Unit = unit;
        Helper = helper;
        Icon = icon;
        Spark = spark;
        HasSpark = spark is { Count: > 1 };
        (IconBackground, IconForeground) = tone switch
        {
            "danger" => (Tone("#FBEFEC"), Tone("#B4433A")),
            "info" => (Tone("#EDF3F0"), Tone("#226755")),
            "warning" => (Tone("#FBF3E4"), Tone("#B07B2E")),
            _ => (Tone("#EDF3F0"), Tone("#0F604B"))
        };
        SparkBrush = tone switch
        {
            "danger" => Tone("#B4433A"),
            "warning" => Tone("#B07B2E"),
            "info" => Tone("#0E5A46"),
            _ => Tone("#0F604B")
        };
        (HelperBackground, HelperForeground) = tone switch
        {
            "danger" => (Tone("#FBEFEC"), Tone("#B4433A")),
            "warning" => (Tone("#FBF3E4"), Tone("#B07B2E")),
            "info" => (Tone("#EDF3F0"), Tone("#226755")),
            _ => (Tone("#EDF3F0"), Tone("#0F604B"))
        };
        IsHelperPill = tone is "danger" or "info" or "success";
    }

    public string Title { get; }
    public string Value { get; }
    public string Unit { get; }
    public string Helper { get; }
    public string Icon { get; }
    public IReadOnlyList<double>? Spark { get; }
    public bool HasSpark { get; }
    public bool IsHelperPill { get; }
    public Brush IconBackground { get; }
    public Brush IconForeground { get; }
    public Brush SparkBrush { get; }
    public Brush HelperBackground { get; }
    public Brush HelperForeground { get; }

    private static Brush Tone(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
}

public sealed class ActiveOrderItem
{
    public ActiveOrderItem(string document, string customer, string product, int qty, string stage, string due, string status, string tone)
    {
        Document = document;
        Customer = customer;
        Product = product;
        Qty = qty.ToString("N0");
        Stage = stage;
        Due = due;
        Status = status;
        (PillBackground, PillForeground) = tone switch
        {
            "danger" => ("#FBEFEC", "#B4433A"),
            "warning" => ("#FBF3E4", "#B07B2E"),
            _ => ("#EDF3F0", "#226755")
        };
    }

    public string Document { get; }
    public string Customer { get; }
    public string Product { get; }
    public string Qty { get; }
    public string Stage { get; }
    public string Due { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

public sealed class DecisionItem
{
    public DecisionItem(string title, string subtitle, string pill, string tone, string amount)
    {
        Title = title;
        Subtitle = subtitle;
        Pill = pill;
        Amount = amount;
        (PillBackground, PillForeground) = tone switch
        {
            "danger" => ("#F7E3DC", "#A84A32"),
            "warning" => ("#F7EDD6", "#8C6420"),
            _ => ("#EAF2ED", "#0B4A38")
        };
    }

    public string Title { get; }
    public string Subtitle { get; }
    public string Pill { get; }
    public string Amount { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>Dashboard screen: four indicators, weekly production curve and active orders.</summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly DashboardService _service;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string todayLabel = string.Empty;
    [ObservableProperty] private string productionTotal = string.Empty;
    [ObservableProperty] private string totalsCustomers = string.Empty;
    [ObservableProperty] private string totalsOrders = string.Empty;
    [ObservableProperty] private string totalsQty = string.Empty;
    [ObservableProperty] private string totalsValue = string.Empty;
    [ObservableProperty] private bool hasOrders;

    public DashboardViewModel(DashboardService service) => _service = service;

    public ObservableCollection<KpiCardItem> Kpis { get; } = new();
    public ObservableCollection<ActiveOrderItem> Orders { get; } = new();
    public ObservableCollection<DecisionItem> Decisions { get; } = new();
    [ObservableProperty] private string decisionsSummary = string.Empty;
    public ObservableCollection<double> ProductionSeries { get; } = new();
    public ObservableCollection<string> ProductionLabels { get; } = new();
    public ObservableCollection<string> ProductionTooltips { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var snapshot = await _service.LoadAsync();
            var k = snapshot.Kpis;

            Kpis.Clear();
            Kpis.Add(new KpiCardItem("أوامر شغالة", k.OpenOrders.ToString("N0"), "أمر",
                "\u200E+٣ عن الأسبوع الماضي", "success", "\uE787", k.OrdersSpark));
            Kpis.Add(new KpiCardItem("أوامر متأخرة", k.LateOrders.ToString("N0"), "أمر",
                "\u200E+١ تحتاج قرار اليوم", "danger", "\uE7BA", null));
            Kpis.Add(new KpiCardItem("مبيعات الشهر", k.MonthSales.ToString("N0"), "ج.م",
                "\u200E+12% عن نوفمبر", "info", "\uE9D2", k.SalesSpark));
            Kpis.Add(new KpiCardItem("قيمة المخزون", k.StockValue.ToString("N0"), "ج.م",
                $"{k.ItemsBelowMinimum:N0} صنف تحت الحد الأدنى", "warning", "\uE7B8", null));

            Orders.Clear();
            foreach (var row in snapshot.Orders)
            {
                Orders.Add(new ActiveOrderItem(row.Document, row.Customer, row.Product, row.Qty, row.Stage, row.Due,
                    row.Status, row.Tone));
            }

            HasOrders = Orders.Count > 0;

            Decisions.Clear();
            foreach (var late in Orders.Where(o => o.Status == "متأخر").Take(2))
            {
                Decisions.Add(new DecisionItem($"أمر تشغيل {late.Document}", $"{late.Customer} — تسليم {late.Due}",
                    "متأخر", "danger", late.Qty + " قطعة"));
            }

            foreach (var shortage in snapshot.Shortages.Take(2))
            {
                Decisions.Add(new DecisionItem(shortage.Item, shortage.Detail,
                    shortage.Level == "حد" ? "منعدم" : "منخفض", shortage.Level == "حد" ? "danger" : "warning",
                    shortage.Level == "حد" ? "0" : "—"));
            }

            DecisionsSummary = $"{Decisions.Count:N0} عناصر معلقة";

            var totals = snapshot.Totals;
            TotalsCustomers = $"{totals.Customers:N0} عملاء";
            TotalsOrders = $"{totals.Orders:N0} أوامر نشطة";
            TotalsQty = totals.Qty.ToString("N0");
            TotalsValue = $"قطعة قيد التنفيذ — قيمة ج.م {totals.Value:N0}";

            ProductionSeries.Clear();
            ProductionLabels.Clear();
            ProductionTooltips.Clear();
            foreach (var day in snapshot.ProductionWeek)
            {
                ProductionSeries.Add(day.Qty);
                ProductionLabels.Add(day.Day);
                ProductionTooltips.Add($"{day.Day} {day.DateLabel}\n{day.Qty:N0} قطعة");
            }

            ProductionTotal = $"إجمالي {snapshot.ProductionWeek.Sum(d => d.Qty):N0} قطعة";

            var culture = new CultureInfo("ar-EG");
            TodayLabel = DateTime.Today.ToString("dddd d MMMM yyyy", culture) + " — ملخص تشغيل المصنع";
        }
        finally
        {
            IsLoading = false;
        }
    }
}
