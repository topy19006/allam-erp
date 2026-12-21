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
        Progress = QtyPrinted + " / " + QtyRequired;
        DefectText = "هالك " + DefectQty;
        RemainingText = "متبقي " + Remaining;
        PaymentTone = row.Figures.PaymentStatus.StartsWith(PrintingJobAccounting.FullyPaid, StringComparison.Ordinal)
            ? "#0B4A38" : row.Figures.PaymentStatus == PrintingJobAccounting.PartiallyPaid ? "#8C6420" : "#B42318";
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
    public string Progress { get; } = string.Empty;
    public string DefectText { get; } = string.Empty;
    public string RemainingText { get; } = string.Empty;
}

public sealed record SilkTabItem(string Key, string Title, int Count);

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
    [ObservableProperty] private bool hasRows;
    [ObservableProperty] private bool isCardView;

    [ObservableProperty] private string kpiActive = "0";
    [ObservableProperty] private string kpiScreens = "0";
    [ObservableProperty] private string kpiPrinted = "0";
    [ObservableProperty] private string kpiDefects = "0";
    [ObservableProperty] private string kpiRevenue = "0.00";

    public SilkScreenViewModel(SilkScreenService service) => _service = service;

    public ObservableCollection<SilkJobItem> Rows { get; } = new();
    public ObservableCollection<SilkTabItem> Tabs { get; } = new();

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

    public async Task LoadAsync()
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

            var all = await _service.ListAsync(new SilkFilter(null, null, null, null, "all"));
            BuildTabs(all);
            Subtitle = all.Total.ToString("N0", CultureInfo.InvariantCulture) + " أمر طباعة";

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
    }

    private void BuildTabs(SilkListResult all)
    {
        // العدادات بتيجي من نفس تعريفات التبويبات في القديم
        Tabs.Clear();
        Tabs.Add(new SilkTabItem("all", "الكل", all.Total));
        Tabs.Add(new SilkTabItem("screens", "تجهيز الشبلونات",
            all.Rows.Count(r => r.Status == SilkStatus.ScreensPrep)));
        Tabs.Add(new SilkTabItem("printing", "قيد الطباعة", all.Rows.Count(r => r.Status == SilkStatus.Printing)));
        Tabs.Add(new SilkTabItem("dryer", "الفرن", all.Rows.Count(r => r.Status == SilkStatus.Dryer)));
        Tabs.Add(new SilkTabItem("qc", "فحص الجودة",
            all.Rows.Count(r => r.Status == SilkStatus.Quality || r.Status == SilkStatus.Completed)));
        Tabs.Add(new SilkTabItem("unpaid", "غير مدفوع",
            all.Rows.Count(r => !r.Figures.PaymentStatus.StartsWith(PrintingJobAccounting.FullyPaid, StringComparison.Ordinal))));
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
    private void ShowCards() => IsCardView = true;

    [RelayCommand]
    private void ShowTable() => IsCardView = false;

    partial void OnSearchTextChanged(string value) => _ = LoadAsync();
    partial void OnStatusFilterChanged(string value) => _ = LoadAsync();
    partial void OnPaymentFilterChanged(string value) => _ = LoadAsync();
    partial void OnInkFilterChanged(string value) => _ = LoadAsync();
}
