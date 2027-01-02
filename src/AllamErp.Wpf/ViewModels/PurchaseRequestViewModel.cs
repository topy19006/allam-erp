using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class RequestLineItem
{
    public RequestLineItem(int itemId, string sku, string name, decimal qty, string? notes)
    {
        ItemId = itemId;
        Sku = sku;
        Name = name;
        Qty = qty;
        Notes = notes;
    }

    public int ItemId { get; }
    public string Sku { get; }
    public string Name { get; }
    public decimal Qty { get; }
    public string? Notes { get; }
    public string QtyLabel => QtyFormat.Value(Qty);
}

public sealed record RequestListRow(int Id, string Number, string Requester, string Department, string Date,
    string Status, string Lines, string StatusKey, string PillBackground, string PillForeground);

/// <summary>خطوة في مسار الطلب الداخلي: اتعمل ← مراجعة ← موافقة ← أمر شراء.</summary>
public sealed record RequestStep(string Label, bool Done, bool Active);

public sealed record RequestOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// طلب شراء داخلي: الورشة أو المخزن بيطلب، المدير يوافق، وبعدها الطلب يتحوّل لأمر شراء
/// بآخر سعر شراء لكل صنف.
/// </summary>
public sealed partial class PurchaseRequestViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly InventoryService _inventory;
    private readonly PurchasesQueryService _purchases;
    private readonly IAppDbContext _db;

    public PurchaseRequestViewModel(InventoryService inventory, PurchasesQueryService purchases, IAppDbContext db)
    {
        _inventory = inventory;
        _purchases = purchases;
        _db = db;
    }

    public ObservableCollection<RequestOption> Items { get; } = new();
    public ObservableCollection<RequestOption> Suppliers { get; } = new();
    public ObservableCollection<RequestLineItem> Lines { get; } = new();
    public ObservableCollection<RequestListRow> Requests { get; } = new();

    /// <summary>رسالة «مفيش طلبات» بتظهر لما القايمة تبقى فاضية — بدل جدول بعناوين وفراغ.</summary>
    public bool IsRequestsEmpty => Requests.Count == 0;

    [ObservableProperty] private RequestOption? selectedItem;
    [ObservableProperty] private RequestOption? selectedSupplier;
    [ObservableProperty] private RequestListRow? selectedRequest;
    [ObservableProperty] private string requester = string.Empty;
    [ObservableProperty] private string department = "الورشة";
    [ObservableProperty] private string lineQty = "1";
    [ObservableProperty] private string lineNotes = string.Empty;
    [ObservableProperty] private string pendingLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    private bool _loading;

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
        _loading = true;
        try
        {
            Items.Clear();
            foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                         .OrderBy(i => i.Sku).Take(500).ToListAsync())
            {
                Items.Add(new RequestOption(item.Id, item.Sku + " — " + item.Name));
            }

            Suppliers.Clear();
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
                         .OrderBy(s => s.Name).Take(300).ToListAsync())
            {
                Suppliers.Add(new RequestOption(supplier.Id, supplier.Name));
            }

            SelectedItem ??= Items.FirstOrDefault();
            SelectedSupplier ??= Suppliers.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private readonly List<RequestListRow> _allRequests = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRequestFilter();

    /// <summary>بحث في الطلبات بالرقم أو مقدم الطلب أو القسم — من غير إعادة تحميل.</summary>
    private void ApplyRequestFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Requests.Clear();
        foreach (var row in _allRequests)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Requester.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Department.Contains(term, StringComparison.OrdinalIgnoreCase))
                Requests.Add(row);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allRequests.Clear();
        foreach (var row in await _purchases.RequestsAsync())
        {
            var (pillBackground, pillForeground) = row.Status switch
            {
                "approved" => ("#F7EDD6", "#B07A1E"),
                "converted" => ("#EAF2ED", "#0B4A38"),
                "rejected" => ("#F7E3DC", "#A84A32"),
                _ => ("#EFE6D5", "#5A5145")
            };

            _allRequests.Add(new RequestListRow(row.Id, row.Number, row.Requester, row.Department,
                row.RequestDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                StatusLabel(row.Status), row.Lines.ToString("N0", CultureInfo.InvariantCulture),
                row.Status, pillBackground, pillForeground));
        }
        ApplyRequestFilter();

        BuildSteps();
        OnPropertyChanged(nameof(IsRequestsEmpty));

        PendingLabel = Requests.Count(r => r.Status == "في انتظار الموافقة").ToString("N0", CultureInfo.InvariantCulture);

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    public ObservableCollection<RequestStep> Steps { get; } = new();

    partial void OnSelectedRequestChanged(RequestListRow? value) => BuildSteps();

    /// <summary>مسار الطلب بلونه: اتعمل ← مراجعة ← موافقة ← أمر شراء.</summary>
    private void BuildSteps()
    {
        Steps.Clear();
        var status = SelectedRequest?.StatusKey;
        if (status is null)
        {
            Steps.Add(new RequestStep("اتعمل", false, true));
            Steps.Add(new RequestStep("مراجعة", false, false));
            Steps.Add(new RequestStep("موافقة", false, false));
            Steps.Add(new RequestStep("أمر شراء", false, false));
            return;
        }

        var (doneCount, activeIndex) = status switch
        {
            "pending" => (1, 1),
            "approved" => (3, 3),
            "converted" => (4, -1),
            _ => (1, -1)
        };

        var labels = new[] { "اتعمل", "مراجعة", "موافقة", "أمر شراء" };
        for (var index = 0; index < labels.Length; index++)
        {
            Steps.Add(new RequestStep(labels[index], index < doneCount, index == activeIndex));
        }
    }

    [RelayCommand]
    private void AddLine()
    {
        HasMessage = false;
        if (SelectedItem is null)
        {
            Message = "اختار الصنف.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(LineQty, out var qty) || qty <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var label = SelectedItem.Label;
        var separator = label.IndexOf('—');
        var sku = separator > 0 ? label[..separator].Trim() : label;
        var name = separator > 0 ? label[(separator + 1)..].Trim() : label;
        Lines.Add(new RequestLineItem(SelectedItem.Id, sku, name, qty,
            string.IsNullOrWhiteSpace(LineNotes) ? null : LineNotes));
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        HasMessage = false;
        if (string.IsNullOrWhiteSpace(Requester))
        {
            Message = "اكتب اسم الطالب.";
            HasMessage = true;
            return;
        }

        if (Lines.Count == 0)
        {
            Message = "ضيف سطر واحد على الأقل.";
            HasMessage = true;
            return;
        }

        var created = await _inventory.CreatePurchaseRequestAsync(Requester, Department,
            DateOnly.FromDateTime(DateTime.Today),
            Lines.Select(l => (l.ItemId, l.Qty, l.Notes)).ToList());

        if (created.IsFailure)
        {
            Message = created.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتسجل الطلب {created.Value.RequestNumber} وهو في انتظار موافقة المدير.";
        HasMessage = true;
        Lines.Clear();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync()
    {
        HasMessage = false;
        if (SelectedRequest is null)
        {
            Message = "اختار الطلب من القائمة.";
            HasMessage = true;
            return;
        }

        var approved = await _inventory.ApprovePurchaseRequestAsync(SelectedRequest.Id);
        Message = approved.IsSuccess ? "اتعتمد الطلب." : approved.Error.Message;
        HasMessage = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ConvertAsync()
    {
        HasMessage = false;
        if (SelectedRequest is null || SelectedSupplier is null)
        {
            Message = "اختار الطلب والمورد.";
            HasMessage = true;
            return;
        }

        var converted = await _inventory.ConvertPurchaseRequestToOrderAsync(SelectedRequest.Id, SelectedSupplier.Id,
            DateOnly.FromDateTime(DateTime.Today).AddDays(7));

        Message = converted.IsSuccess
            ? $"اتحوّل الطلب لأمر شراء {converted.Value.PoNumber}."
            : converted.Error.Message;
        HasMessage = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");

    private static string StatusLabel(string status) => status switch
    {
        "pending" => "في انتظار الموافقة",
        "approved" => "معتمد",
        "rejected" => "مرفوض",
        "converted" => "تحوّل لأمر شراء",
        _ => status
    };
}
