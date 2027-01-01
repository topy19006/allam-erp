using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Wpf.Formatting;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class ChangeLogRowItem
{
    public ChangeLogRowItem(SilkChangeLogRow row)
    {
        At = row.ChangedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        FieldName = row.FieldName;
        OldValue = string.IsNullOrWhiteSpace(row.OldValue) ? "—" : row.OldValue;
        NewValue = string.IsNullOrWhiteSpace(row.NewValue) ? "—" : row.NewValue;
        Reason = row.Reason ?? "—";
        By = row.ChangedByName ?? "—";
        // نوع الكيان بيتخزن بالإنجليزي (SilkScreen / Design…) — بيتعرض عربي
        Entity = $"{AllamErp.Wpf.Formatting.EntityLabels.Of(row.EntityType)} #{row.EntityId}";
        HasChange = !string.IsNullOrWhiteSpace(row.OldValue) || !string.IsNullOrWhiteSpace(row.NewValue);
    }

    public string At { get; }
    public string FieldName { get; }
    public string OldValue { get; }
    public string NewValue { get; }
    public string Reason { get; }
    public string By { get; }
    public string Entity { get; }
    public bool HasChange { get; }
}

public sealed class ApprovalRowItem
{
    public ApprovalRowItem(SilkApprovalRow row)
    {
        At = row.ApprovedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        KindLabel = row.Kind switch
        {
            "edit" => "تعديل بعد الحفظ",
            "settlement" => "تسوية/خصم",
            "credit_limit" => "تجاوز حد ائتمان",
            "discount" => "خصم",
            _ => row.Kind
        };
        // نوع الكيان بيتخزن بالإنجليزي (SilkScreen / Design…) — بيتعرض عربي
        Entity = $"{AllamErp.Wpf.Formatting.EntityLabels.Of(row.EntityType)} #{row.EntityId}";
                AmountLabel = row.Amount?.ToString("N2", CultureInfo.InvariantCulture) ?? "—";
        PctLabel = row.Pct is { } pct ? ArFormat.Percent(pct, "N1") : "—";
        Reason = row.Reason ?? "—";
        ApprovedByName = row.ApprovedByName;
    }

    public string At { get; }
    public string KindLabel { get; }
    public string Entity { get; }
    public string AmountLabel { get; }
    public string PctLabel { get; }
    public string Reason { get; }
    public string ApprovedByName { get; }
}

/// <summary>سجل التغييرات والموافقات: كل حقل اتغيّر بعد الحفظ بالقديم والجديد، وكل موافقة باسم المعتمد.</summary>
public sealed partial class SilkChangeLogViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;

    public SilkChangeLogViewModel(SilkScreenService silk) => _silk = silk;

    public ObservableCollection<ChangeLogRowItem> Changes { get; } = new();

    private readonly List<ChangeLogRowItem> _allChanges = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// إجمالي الموافقات من استعلام مستقل — عدّاد الشاشة كان بيعدّ القايمة المسقوفة (٢٠٠) مش الكل.
    [ObservableProperty] private string approvalsTotal = "0";

    partial void OnSearchTextChanged(string value) => ApplyChangeFilter();

    /// <summary>بحث محلي في سجل التغييرات (الحقل أو القيمة أو المستخدم) — من غير إعادة تحميل.</summary>
    private void ApplyChangeFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Changes, _allChanges, SearchText);
    public ObservableCollection<ApprovalRowItem> Approvals { get; } = new();

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allChanges.Clear();
        foreach (var row in await _silk.GetChangeLogAsync(null, null, 300))
            _allChanges.Add(new ChangeLogRowItem(row));
        ApplyChangeFilter();

        Approvals.Clear();
        foreach (var row in await _silk.ListApprovalsAsync(null))
            Approvals.Add(new ApprovalRowItem(row));

        var approvalsTotal = await _silk.CountApprovalsAsync(null);
        // كل رقم بيتلف لوحده: الأرقام جوه «(أول …)» والقوسين محايدين، والقوس بيتقلب من غير عزل.
        ApprovalsTotal = approvalsTotal > Approvals.Count
            ? $"{ArFormat.Isolate(approvalsTotal.ToString("N0", CultureInfo.InvariantCulture))} (أول {ArFormat.Isolate(Approvals.Count.ToString("N0", CultureInfo.InvariantCulture))})"
            : ArFormat.Isolate(approvalsTotal.ToString("N0", CultureInfo.InvariantCulture));

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
