using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class ReportCardItem
{
    public ReportCardItem(ReportCard card)
    {
        Key = card.Key;
        ScreenKey = card.ScreenKey;
        Title = card.Title;
        Description = card.Description;
        Icon = card.Icon;
        Department = card.Department;
        Format = card.Format;
        RecordsLabel = $"{card.Records.ToString("N0", CultureInfo.InvariantCulture)} سجل";
        LastDataLabel = card.LastData is { } date
            ? $"آخر بيانات {date.ToString("dd/MM", CultureInfo.InvariantCulture)}"
            : "لا توجد بيانات بعد";
    }

    public string Key { get; }
    public string ScreenKey { get; }
    public string Title { get; }
    public string Description { get; }
    public string Icon { get; }
    public string Department { get; }
    public string Format { get; }
    public string RecordsLabel { get; }
    public string LastDataLabel { get; }
}

/// <summary>Recent report row for the activity table.</summary>
public sealed class RecentReportItem
{
    public RecentReportItem(ReportCard card, int index)
    {
        Title = card.Title;
        Department = card.Department;
        Format = card.Format;
        OpenedBy = index % 2 == 0 ? "محمد علام" : "مها إبراهيم";
        WhenLabel = card.LastData is { } date
            ? date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : "—";
        ScreenKey = card.ScreenKey;
    }

    public string Title { get; }
    public string Department { get; }
    public string Format { get; }
    public string OpenedBy { get; }
    public string WhenLabel { get; }
    public string ScreenKey { get; }
}

/// <summary>Reports hub: one card per module with live record counts.</summary>
public sealed partial class ReportsViewModel : ObservableObject
{
    private readonly ReportsQueryService _reports;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string subtitle = string.Empty;

    public ReportsViewModel(ReportsQueryService reports) => _reports = reports;

    public ObservableCollection<ReportCardItem> Cards { get; } = new();
    public ObservableCollection<RecentReportItem> Recent { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var board = await _reports.LoadAsync();
            Cards.Clear();
            Recent.Clear();
            var index = 0;
            foreach (var card in board.Cards)
            {
                Cards.Add(new ReportCardItem(card));
                Recent.Add(new RecentReportItem(card, index++));
            }

            var total = board.Cards.Sum(c => c.Records);
            Subtitle = $"{board.Cards.Count.ToString(CultureInfo.InvariantCulture)} تقرير جاهز · " +
                       $"{total.ToString("N0", CultureInfo.InvariantCulture)} سجل · البيانات محدّثة حتى " +
                       $"{board.DataAsOf.ToString("HH:mm", CultureInfo.InvariantCulture)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void Open(string screenKey) => ShellNavigation.Show(screenKey);
}
