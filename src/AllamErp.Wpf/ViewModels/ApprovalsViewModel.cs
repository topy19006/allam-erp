using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AllamErp.Wpf.ViewModels;

public sealed class ApprovalItem
{
    public ApprovalItem(ApprovalRow row)
    {
        Id = row.Id;
        Title = row.ActionTitle;
        Entity = $"{row.EntityName} {row.EntityId}".Trim();
        RequestedBy = row.RequestedBy;
        When = row.RequestedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        Status = row.Status == "pending" ? "معلّق" : row.Status == "approved" ? "معتمد" : "مرفوض";
        Note = row.Note ?? "—";
    }

    public int Id { get; }
    public string Title { get; }
    public string Entity { get; }
    public string RequestedBy { get; }
    public string When { get; }
    public string Status { get; }
    public string Note { get; }
}

/// <summary>اعتماد العمليات الحساسة + استعادة النسخ الاحتياطية للمدير بس.</summary>
public sealed partial class ApprovalsViewModel : ObservableObject
{
    private readonly ApprovalService _approvals;
    private readonly RestoreService _restore;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string backupFile = string.Empty;
    [ObservableProperty] private string canRestoreLabel = "—";

    public ApprovalsViewModel(ApprovalService approvals, RestoreService restore, IClock clock)
    {
        _approvals = approvals;
        _restore = restore;
        _clock = clock;
    }

    public ObservableCollection<ApprovalItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Rows.Clear();
            foreach (var row in await _approvals.ListAsync(null)) Rows.Add(new ApprovalItem(row));

            CanRestoreLabel = await _restore.CanRestoreAsync() ? "مسموح (مدير)" : "للمدير فقط";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ApproveAsync(ApprovalItem? item)
    {
        if (item is null) return;
        var result = await _approvals.DecideAsync(item.Id, true, "اعتماد من الشاشة");
        StatusMessage = result.IsSuccess ? $"اتعتمد طلب {item.Title}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RejectAsync(ApprovalItem? item)
    {
        if (item is null) return;
        var result = await _approvals.DecideAsync(item.Id, false, "رفض من الشاشة");
        StatusMessage = result.IsSuccess ? $"اترفض طلب {item.Title}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private void PickBackup()
    {
        var dialog = new OpenFileDialog { Filter = "نسخة احتياطية|*.bak;*.db", CheckFileExists = true };
        if (dialog.ShowDialog() == true) BackupFile = dialog.FileName;
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (string.IsNullOrWhiteSpace(BackupFile))
        {
            StatusMessage = "اختار ملف النسخة الأول";
            return;
        }

        var folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "safety");
        System.IO.Directory.CreateDirectory(folder);

        var result = await _restore.RestoreAsync(BackupFile, folder);
        StatusMessage = result.IsSuccess
            ? $"اتعملت الاستعادة — نسخة الأمان: {result.Value}. اقفل البرنامج وافتحه تاني."
            : result.Error.Message;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
