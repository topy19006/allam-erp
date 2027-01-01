using System.Globalization;
using System.Collections.ObjectModel;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>دمج المكررين: الحركات والرصيد بيتنقلوا للأصل، والمكرر بيتقفل بسجل.</summary>
/// <summary>سطر في معاينة الدمج: اسم الحركة وعددها.</summary>
public sealed record PreviewLine(string Title, int Count);

public sealed partial class PartyMergeViewModel : ObservableObject
{
    private readonly PartiesQueryService _parties;
    private readonly IAppDbContext _db;

    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private PartyPick? primaryParty;
    [ObservableProperty] private PartyPick? duplicateParty;
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";
    [ObservableProperty] private bool hasPreview;
    [ObservableProperty] private string previewSummary = string.Empty;
    [ObservableProperty] private string previewBalance = string.Empty;
    /// <summary>بند ١٥٤: الدمج مش راجع، فالتأكيد بكتابة اسم الطرف المكرر.</summary>
    [ObservableProperty] private string confirmName = string.Empty;

    public ObservableCollection<PreviewLine> PreviewLines { get; } = new();

    public PartyMergeViewModel(PartiesQueryService parties, IAppDbContext db)
    {
        _parties = parties;
        _db = db;
    }

    public ObservableCollection<PartyPick> Parties { get; } = new();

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
        Parties.Clear();
        if (Kind == "supplier")
        {
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted).OrderBy(s => s.Name)
                         .Take(400).Select(s => new { s.Id, s.Name, s.Code }).ToListAsync())
                Parties.Add(new PartyPick(supplier.Id, $"{supplier.Code} — {supplier.Name}"));
        }
        else
        {
            foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                         .Take(400).Select(c => new { c.Id, c.Name, c.Code }).ToListAsync())
                Parties.Add(new PartyPick(customer.Id, $"{customer.Code} — {customer.Name}"));
        }

        PrimaryParty = Parties.FirstOrDefault();
        DuplicateParty = Parties.Skip(1).FirstOrDefault();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task SwitchKindAsync(string value)
    {
        Kind = value;
        await LoadAsync();
    }

    /// <summary>بند ١٥٣: معاينة «قبل/بعد» بعدد الفواتير والحركات اللي هتتنقل قبل التنفيذ.</summary>
    [RelayCommand]
    private async Task PreviewAsync()
    {
        if (PrimaryParty is null || DuplicateParty is null)
        {
            Message = "اختار الطرف الأصلي والمكرر";
            MessageTone = "#A84A32";
            return;
        }

        var primaryId = PrimaryParty.Id;
        var duplicateId = DuplicateParty.Id;
        PreviewLines.Clear();

        if (Kind == "supplier")
        {
            AddPreview("فواتير المورد", await _db.SupplierBills.CountAsync(b => b.SupplierId == duplicateId));
            AddPreview("مرتجعات المورد", await _db.SupplierReturns.CountAsync(r => r.SupplierId == duplicateId));
            AddPreview("أوامر شراء", await _db.PurchaseOrders.CountAsync(o => o.SupplierId == duplicateId));
            AddPreview("استلامات", await _db.GoodsReceipts.CountAsync(r => r.SupplierId == duplicateId));
            AddPreview("سندات قبض وصرف", await _db.Vouchers.CountAsync(x => x.PartyType == "supplier" && x.PartyId == duplicateId));
            AddPreview("أصناف المورد", await _db.SupplierItems.CountAsync(i => i.SupplierId == duplicateId));
            var balances = await _db.Suppliers.Where(s => s.Id == primaryId || s.Id == duplicateId)
                .Select(s => new { s.Id, s.Balance }).ToListAsync();
            SetBalancePreview(balances.FirstOrDefault(b => b.Id == primaryId)?.Balance ?? 0m,
                balances.FirstOrDefault(b => b.Id == duplicateId)?.Balance ?? 0m);
        }
        else
        {
            AddPreview("فواتير البيع", await _db.Invoices.CountAsync(i => i.CustomerId == duplicateId));
            AddPreview("عروض أسعار", await _db.Quotes.CountAsync(q => q.CustomerId == duplicateId));
            AddPreview("إشعارات دائنة", await _db.CreditNotes.CountAsync(c => c.CustomerId == duplicateId));
            AddPreview("أوامر طباعة", await _db.PrintingJobs.CountAsync(j => j.CustomerId == duplicateId));
            AddPreview("أوامر إنتاج", await _db.ProductionOrders.CountAsync(o => o.CustomerId == duplicateId));
            AddPreview("سندات قبض وصرف", await _db.Vouchers.CountAsync(x => x.PartyType == "customer" && x.PartyId == duplicateId));
            var balances = await _db.Customers.Where(c => c.Id == primaryId || c.Id == duplicateId)
                .Select(c => new { c.Id, c.Balance }).ToListAsync();
            SetBalancePreview(balances.FirstOrDefault(b => b.Id == primaryId)?.Balance ?? 0m,
                balances.FirstOrDefault(b => b.Id == duplicateId)?.Balance ?? 0m);
        }

        HasPreview = true;
        PreviewSummary = $"هيتنقل {PreviewLines.Sum(l => l.Count)} حركة من «{DuplicateParty.Label}» إلى «{PrimaryParty.Label}»";
        Message = "راجع المعاينة، وبعدها اكتب اسم الطرف المكرر للتأكيد.";
        MessageTone = "#0B4A38";
    }

    private void AddPreview(string title, int count) => PreviewLines.Add(new PreviewLine(title, count));

    private void SetBalancePreview(decimal primary, decimal duplicate) =>
        PreviewBalance = $"الرصيد: {ArFormat.Number((primary), "N2")} + {ArFormat.Number((duplicate), "N2")} = {ArFormat.Number((primary + duplicate), "N2")} ج.م";

    [RelayCommand]
    private async Task MergeAsync()
    {
        if (PrimaryParty is null || DuplicateParty is null)
        {
            Message = "اختار الطرف الأصلي والمكرر";
            MessageTone = "#A84A32";
            return;
        }

        var expected = DuplicateParty.Label.Split('—').Last().Trim();
        if (!string.Equals(ConfirmName?.Trim(), expected, StringComparison.OrdinalIgnoreCase))
        {
            Message = $"الدمج مش راجع — اكتب اسم الطرف المكرر «{expected}» في خانة التأكيد الأول";
            MessageTone = "#A84A32";
            return;
        }

        var result = await _parties.MergePartiesAsync(Kind, PrimaryParty.Id, DuplicateParty.Id, Reason);
        Message = result.IsSuccess
            ? $"اتدمج في «{PrimaryParty.Label}» — الحركات والرصيد انتقلوا والمكرر اتقفل"
            : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await LoadAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Parties");
}
