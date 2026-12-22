using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class AuditRowItem
{
    public AuditRowItem(OperationRow row)
    {
        Who = row.Who;
        What = row.What;
        Entity = row.Entity;
        When = row.When;
    }

    public string Who { get; }
    public string What { get; }
    public string Entity { get; }
    public string When { get; }
}

/// <summary>السجل الكامل: مين عدّل إيه وإمتى، مع بحث.</summary>
public sealed partial class AuditLogViewModel : ObservableObject
{
    private readonly HomeInsightsService _service;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string subtitle = string.Empty;

    public AuditLogViewModel(AppDbContext db, IClock clock, ICurrentUser user)
    {
        _service = new HomeInsightsService(db, clock, user);
    }

    public ObservableCollection<AuditRowItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var rows = await _service.LoadAuditAsync(SearchText);
            Rows.Clear();
            foreach (var row in rows) Rows.Add(new AuditRowItem(row));
            Subtitle = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} عملية · الأحدث الأول";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSearchTextChanged(string value) => _ = LoadAsync();

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
