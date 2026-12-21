using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record PrintingRowItem(string JobNumber, string Title, string Customer, string Status,
    string Qty, string Printed, string Waste, string Cost, string Price);

/// <summary>
/// نظرة عامة على قسم الطباعة: مؤشرات أوامر الطباعة وآخر الأوامر،
/// والتفاصيل الكاملة في قسم السلك سكرين (نفس أوامر الطباعة).
/// </summary>
public sealed partial class PrintingViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;

    public PrintingViewModel(SilkScreenService silk) => _silk = silk;

    public ObservableCollection<PrintingRowItem> Rows { get; } = new();

    [ObservableProperty] private string activeJobs = "0";
    [ObservableProperty] private string screensPreparing = "0";
    [ObservableProperty] private string printedPieces = "0";
    [ObservableProperty] private string defects = "0";
    [ObservableProperty] private string settledRevenue = "0.00";

    public async Task LoadAsync()
    {
        var page = await _silk.ListAsync(new SilkFilter(null, null, null, null, "all", 1, 60));
        var kpis = page.Kpis;

        ActiveJobs = kpis.ActiveJobs.ToString("N0", CultureInfo.InvariantCulture);
        ScreensPreparing = kpis.ScreensPreparing.ToString("N0", CultureInfo.InvariantCulture);
        PrintedPieces = kpis.PrintedPieces.ToString("N0", CultureInfo.InvariantCulture);
        Defects = kpis.Defects.ToString("N0", CultureInfo.InvariantCulture);
        SettledRevenue = kpis.SettledRevenue.ToString("N2", CultureInfo.InvariantCulture);

        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new PrintingRowItem(row.JobNumber, row.JobTitle, row.CustomerName, row.StatusLabel,
                row.QtyRequired.ToString("N0", CultureInfo.InvariantCulture),
                row.QtyPrinted.ToString("N0", CultureInfo.InvariantCulture),
                row.DefectQty.ToString("N0", CultureInfo.InvariantCulture),
                row.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture),
                row.SellingPricePerPiece.ToString("N2", CultureInfo.InvariantCulture)));
        }
    }

    [RelayCommand]
    private void OpenSilk() => ShellNavigation.Show("Silk");

    [RelayCommand]
    private void NewJob() => ShellNavigation.Show("SilkJob");

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
