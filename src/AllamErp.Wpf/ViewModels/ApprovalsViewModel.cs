using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed partial class ApprovalItem : ObservableObject
{
    public ApprovalItem(ApprovalRow row)
    {
        Id = row.Id;
        Title = row.ActionTitle;
        Entity = $"{row.EntityName} {row.EntityId}".Trim();
        RequestedBy = row.RequestedBy;
        When = row.RequestedAt.ToLocalTime().ToString(AppDate.DisplayFormatWithTime, CultureInfo.InvariantCulture);
        Status = row.Status == "pending" ? "معلّق" : row.Status == "approved" ? "معتمد" : "مرفوض";
        StatusKind = row.Status;
        Note = row.Note ?? "—";
        IsPending = row.Status == "pending";
    }

    public int Id { get; }
    public string Title { get; }
    public string Entity { get; }
    public string RequestedBy { get; }
    public string When { get; }
    public string Status { get; }
    public string Note { get; }
    public string StatusKind { get; }
    public bool IsPending { get; }

    /// <summary>بند ١٩٧: الرفض بيطلب سبب إلزامي.</summary>
    [ObservableProperty] private bool isRejecting;
    [ObservableProperty] private string rejectReason = string.Empty;
}

/// <summary>اعتماد العمليات الحساسة + استعادة النسخ الاحتياطية للمدير بس.</summary>
public sealed partial class ApprovalsViewModel : ObservableObject
{
    private readonly ApprovalService _approvals;
    private readonly RestoreService _restore;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل ناجح خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    // ---------------- علامة التحميل متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة ----------------

    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا: الشاشة اللي بتحمّل في أقل من كده
    /// مش بتشوف ومضة خالص — والبطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    private const int VisualDelayMs = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث».</summary>
    private void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string backupFile = string.Empty;
    [ObservableProperty] private string canRestoreLabel = "—";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool isEmptySearch;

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
            foreach (var row in await _approvals.ListAsync(null, SearchText)) Rows.Add(new ApprovalItem(row));

            IsEmptySearch = Rows.Count == 0 && !string.IsNullOrWhiteSpace(SearchText);
            CanRestoreLabel = await _restore.CanRestoreAsync() ? "مسموح (مدير)" : "للمدير فقط";
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    // البحث بيتبعت للقاعدة بعد وقفة قصيرة عشان مايتنفذش مع كل حرف.
    private CancellationTokenSource? _searchCts;

    partial void OnSearchTextChanged(string value) => DebouncedSearch();

    private void DebouncedSearch()
    {
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;
        _ = Task.Delay(200, token).ContinueWith(task =>
        {
            if (!task.IsCanceled) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.FromCurrentSynchronizationContext());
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
    private void StartReject(ApprovalItem? item)
    {
        if (item is null) return;
        item.IsRejecting = true;
        StatusMessage = "اكتب سبب الرفض — الطلب مش هيترفض من غير سبب.";
    }

    [RelayCommand]
    private void CancelReject(ApprovalItem? item)
    {
        if (item is null) return;
        item.IsRejecting = false;
        item.RejectReason = string.Empty;
    }

    [RelayCommand]
    private async Task RejectAsync(ApprovalItem? item)
    {
        if (item is null) return;
        if (string.IsNullOrWhiteSpace(item.RejectReason))
        {
            item.IsRejecting = true;
            StatusMessage = "سبب الرفض مطلوب — اكتبه الأول.";
            return;
        }

        var result = await _approvals.DecideAsync(item.Id, false, item.RejectReason.Trim());
        StatusMessage = result.IsSuccess ? $"اترفض طلب {item.Title} — السبب وصل لصاحبه" : result.Error.Message;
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

        // النسخة اتاخدت بكلمة سر نسخ مختلفة (جهاز تاني أو كلمة قديمة): بنسأل المستخدم يكتبها ونجرب تاني.
        if (result.IsFailure && result.Error.Code == "restore.key")
        {
            var prompt = new AllamErp.Wpf.Views.PasswordPromptWindow("كلمة سر النسخة",
                "النسخة دي مشفّرة بكلمة سر نسخ مختلفة. اكتب كلمة السر اللي كانت متسجلة وقت ما اتعملت النسخة.");
            prompt.Owner = System.Windows.Application.Current?.MainWindow;
            if (prompt.ShowDialog() == true)
                result = await _restore.RestoreAsync(BackupFile, folder, prompt.Value);
        }

        StatusMessage = result.IsSuccess
            ? $"اتعملت الاستعادة — نسخة الأمان: {result.Value}. اقفل البرنامج وافتحه تاني."
            : result.Error.Message;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
