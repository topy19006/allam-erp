using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record PrintingRowItem(string JobNumber, string Title, string Customer, string Status,
    string Qty, string Printed, string Waste, string Cost, string Price)
{
    /// <summary>حالة الأمر كتسمية لون من التوكنز في الكروت.</summary>
    public string StatusTone => Status switch
    {
        "مكتمل" or "تم التسليم" or "مكتملة" => "success",
        "متأخر" or "ملغي" => "danger",
        "قيد التنفيذ" or "جاري الطباعة" => "warning",
        _ => "neutral"
    };

    /// <summary>نسبة المطبوع من المطلوب — شريط تقدم في الكارت.</summary>
    public double ProgressPct
    {
        get
        {
            // الأرقام المعروضة بتتكتب باللاتيني؛ التحليل لازم يكون باللاتيني كمان،
            // وإلا "12.5" بترجع ٠ تحت ثقافة عربية والنسبة تطلع غلط.
            var required = decimal.TryParse(Qty.Replace(",", string.Empty), System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var q) ? q : 0m;
            var printed = decimal.TryParse(Printed.Replace(",", string.Empty), System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 0m;
            return required <= 0m ? 0d : (double)Math.Round(Math.Min(100m, printed * 100m / required), 0);
        }
    }

    /// <summary>عدد الألوان كدوائر على الكارت.</summary>
    public string ColorsLabel { get; init; } = string.Empty;
}

/// <summary>
/// نظرة عامة على قسم الطباعة: مؤشرات أوامر الطباعة وآخر الأوامر،
/// والتفاصيل الكاملة في قسم السلك سكرين (نفس أوامر الطباعة).
/// </summary>
public sealed partial class PrintingViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;

    public PrintingViewModel(SilkScreenService silk) => _silk = silk;

    public ObservableCollection<PrintingRowItem> Rows { get; } = new();

    private readonly List<PrintingRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في أوامر الطباعة (رقم الأمر/العنوان/العميل) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Rows, _allRows, SearchText);

    [ObservableProperty] private string activeJobs = "0";
    [ObservableProperty] private string screensPreparing = "0";
    [ObservableProperty] private string printedPieces = "0";
    [ObservableProperty] private string defects = "0";
    [ObservableProperty] private string settledRevenue = "0.00";
    [ObservableProperty] private bool showCards = true;

    public async Task LoadAsync()
    {
        var page = await _silk.ListAsync(new SilkFilter(null, null, null, null, "all", 1, 60));
        var kpis = page.Kpis;

        ActiveJobs = kpis.ActiveJobs.ToString("N0", CultureInfo.InvariantCulture);
        ScreensPreparing = kpis.ScreensPreparing.ToString("N0", CultureInfo.InvariantCulture);
        PrintedPieces = kpis.PrintedPieces.ToString("N0", CultureInfo.InvariantCulture);
        Defects = kpis.Defects.ToString("N0", CultureInfo.InvariantCulture);
        SettledRevenue = MoneyFormat.Amount(kpis.SettledRevenue);

        _allRows.Clear();
        foreach (var row in page.Rows)
        {
            _allRows.Add(new PrintingRowItem(row.JobNumber, row.JobTitle, row.CustomerName, row.StatusLabel,
                row.QtyRequired.ToString("N0", CultureInfo.InvariantCulture),
                row.QtyPrinted.ToString("N0", CultureInfo.InvariantCulture),
                row.DefectQty.ToString("N0", CultureInfo.InvariantCulture),
                row.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture),
                row.SellingPricePerPiece.ToString("N2", CultureInfo.InvariantCulture))
            {
                ColorsLabel = $"{row.ColorsCount} لون · {row.ScreensCount} شبلونة"
            });
        }
        ApplyRowFilter();
    }

    [RelayCommand]
    private void OpenSilk() => ShellNavigation.Show("Silk");

    [RelayCommand]
    private void NewJob() => ShellNavigation.Show("SilkJob");

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>تبديل بين الكروت (كانفس بصري) والجدول.</summary>
    [RelayCommand]
    private void ShowAsCards() => ShowCards = true;

    [RelayCommand]
    private void ShowAsTable() => ShowCards = false;

    /// <summary>فتح أمر الطباعة في قسم السلك سكرين.</summary>
    [RelayCommand]
    private void OpenJob(PrintingRowItem? row)
    {
        if (row is null) return;
        ShellNavigation.Show("Silk");
    }
}
