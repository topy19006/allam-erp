using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class AuditItem
{
    public AuditItem(AuditRow row)
    {
        When = row.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        User = row.UserName;
        Action = row.Action;
        Entity = $"{row.EntityName} {row.EntityId}".Trim();
        Old = row.OldValue ?? "—";
        New = row.NewValue ?? "—";
        Reason = row.Reason ?? "—";
    }

    public string When { get; }
    public string User { get; }
    public string Action { get; }
    public string Entity { get; }
    public string Old { get; }
    public string New { get; }
    public string Reason { get; }
}

/// <summary>سجل التدقيق بشاشة: فلترة بالمستخدم والعملية والتاريخ مع القديم والجديد.</summary>
public sealed partial class AuditLogViewModel : ObservableObject
{
    private readonly AuditQueryService _audit;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string userFilter = string.Empty;
    [ObservableProperty] private string actionFilter = string.Empty;
    [ObservableProperty] private string fromText = string.Empty;
    [ObservableProperty] private string toText = string.Empty;
    [ObservableProperty] private string countLabel = "0";

    public AuditLogViewModel(AuditQueryService audit, IClock clock)
    {
        _audit = audit;
        _clock = clock;
        FromText = _clock.Today.AddDays(-30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ToText = _clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<AuditItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            DateOnly? from = DateOnly.TryParseExact(FromText, "yyyy-MM-dd", out var parsedFrom) ? parsedFrom : null;
            DateOnly? to = DateOnly.TryParseExact(ToText, "yyyy-MM-dd", out var parsedTo) ? parsedTo : null;

            var rows = await _audit.QueryAsync(
                string.IsNullOrWhiteSpace(UserFilter) ? null : UserFilter,
                string.IsNullOrWhiteSpace(ActionFilter) ? null : ActionFilter, from, to);

            Rows.Clear();
            foreach (var row in rows) Rows.Add(new AuditItem(row));
            CountLabel = rows.Count.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task SearchAsync() => await LoadAsync();
}
