using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record CashBoxOption(int Id, string Name, string BalanceLabel) { public override string ToString() => Name; }

public sealed class CashCountRowItem
{
    public CashCountRowItem(CashCountRow row)
    {
        Id = row.Id;
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Box = row.CashBoxName;
        Book = MoneyFormat.Amount(row.BookBalance);
        Counted = MoneyFormat.Amount(row.CountedBalance);
        Difference = MoneyFormat.Amount(row.Difference);
        DifferenceRaw = row.Difference;
        Status = row.JournalEntryId is null ? "مطابق" : "بقيد تسوية";
    }

    public int Id { get; }
    public string Date { get; }
    public string Box { get; }
    public string Book { get; }
    public string Counted { get; }
    public string Difference { get; }
    public decimal DifferenceRaw { get; }
    public string Status { get; }
}

/// <summary>جرد وتسوية الكاش: المعدود مقابل الدفتري، وفرق الجرد بيتعمل بقيد مستقل (بند ٣٤).</summary>
public sealed partial class CashCountViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly CashCountService _service;
    private readonly AppDbContext _db;
    private readonly IClock _clock;

    public CashCountViewModel(CashCountService service, AppDbContext db, IClock clock)
    {
        _service = service;
        _db = db;
        _clock = clock;
    }

    [ObservableProperty] private ObservableCollection<CashBoxOption> boxes = new();
    [ObservableProperty] private CashBoxOption? selectedBox;
    [ObservableProperty] private string countedAmount = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string bookBalance = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;
    [ObservableProperty] private bool isBusy;

    public ObservableCollection<CashCountRowItem> Rows { get; } = new();

    /// <summary>كل عمليات الجرد المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<CashCountRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش عمليات جرد».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في عمليات الجرد بالخزينة أو التاريخ أو الحالة — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Box.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    partial void OnSelectedBoxChanged(CashBoxOption? value) => BookBalance = value?.BalanceLabel ?? AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;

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
        IsBusy = true;
        try
        {
            var boxes = await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Id).ToListAsync();
            Boxes.Clear();
            foreach (var box in boxes)
                Boxes.Add(new CashBoxOption(box.Id, box.Name, MoneyFormat.Amount(box.Balance)));
            SelectedBox ??= Boxes.FirstOrDefault();

            var today = _clock.Today;
            var rows = await _service.ListAsync(today.AddMonths(-3), today, null);
            _allRows.Clear();
            foreach (var row in rows) _allRows.Add(new CashCountRowItem(row));
            ApplyFilter();
        }
        finally
        {
            IsBusy = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedBox is null)
        {
            SetStatus("اختار الخزينة الأول");
            return;
        }

        var raw = CountedAmount.Replace(",", string.Empty).Trim();
        if ((string.IsNullOrWhiteSpace(raw) || !AllamErp.Shared.ArabicInput.TryNumber(raw, out var counted)))
        {
            SetStatus("اكتب المبلغ المعدود بالأرقام");
            return;
        }

        var result = await _service.CountAsync(SelectedBox.Id, _clock.Today, counted, Notes);
        if (result.IsFailure)
        {
            SetStatus(result.Error.Message);
            return;
        }

        SetStatus(result.Value.Difference == 0m
            ? "الجرد مطابق للدفتر — مفيش قيد تسوية"
            : $"فرق جرد {MoneyFormat.Amount(result.Value.Difference)} ج.م اتعمل بقيد مستقل");

        CountedAmount = string.Empty;
        Notes = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private void SetStatus(string message)
    {
        StatusMessage = message;
        HasStatus = !string.IsNullOrWhiteSpace(message);
    }
}
