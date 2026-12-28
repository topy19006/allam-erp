using System.Globalization;
using System.Collections.ObjectModel;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// بند ١٥٠: تنبيه الصباح — مين غايب النهاردة، مين متأخر، مين نسي يبصم انصراف،
/// مين عليه عهدة متأخرة، وعقود قربت تنتهي.
/// </summary>
public sealed partial class HrDailyAlertsViewModel : ObservableObject
{
    private readonly HrAlertsService _alerts;
    private readonly IClock _clock;

    public HrDailyAlertsViewModel(HrAlertsService alerts, IClock clock)
    {
        _alerts = alerts;
        _clock = clock;
    }

    public ObservableCollection<string> Absent { get; } = new();
    public ObservableCollection<string> Late { get; } = new();
    public ObservableCollection<string> MissingCheckout { get; } = new();
    public ObservableCollection<string> Custody { get; } = new();
    public ObservableCollection<string> Contracts { get; } = new();

    [ObservableProperty] private string todayLabel = string.Empty;
    [ObservableProperty] private string absentCountLabel = "0";
    [ObservableProperty] private string lateCountLabel = "0";
    [ObservableProperty] private string custodyCountLabel = "0";

    [RelayCommand]
    public async Task LoadAsync()
    {
        var alert = await _alerts.DailyAsync();
        TodayLabel = alert.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        Fill(Absent, alert.Absent);
        Fill(Late, alert.Late);
        Fill(MissingCheckout, alert.MissingCheckout);
        Fill(Custody, alert.CustodyOverdue);
        Fill(Contracts, alert.ContractsExpiring);

        AbsentCountLabel = alert.Absent.Count.ToString();
        LateCountLabel = alert.Late.Count.ToString();
        CustodyCountLabel = alert.CustodyOverdue.Count.ToString();
    }

    private static void Fill(ObservableCollection<string> target, IReadOnlyList<string> values)
    {
        target.Clear();
        foreach (var value in values) target.Add(value);
    }
}
