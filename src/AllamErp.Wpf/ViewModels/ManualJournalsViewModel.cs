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

public sealed record AccountOption(int Id, string Label) { public override string ToString() => Label; }

public sealed class ManualJournalRowItem
{
    public ManualJournalRowItem(ManualJournalRow row)
    {
        Id = row.Id;
        Number = row.IsPosted ? row.Number : "مسودة";
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Reason = row.Reason ?? "—";
        Debit = MoneyFormat.Amount(row.Debit);
        Credit = MoneyFormat.Amount(row.Credit);
        Status = row.IsPosted ? "مرحّل" : "مسودة";
        IsDraft = !row.IsPosted;
    }

    public int Id { get; }
    public string Number { get; }
    public string Date { get; }
    public string Reason { get; }
    public string Debit { get; }
    public string Credit { get; }
    public string Status { get; }
    public bool IsDraft { get; }
}

/// <summary>القيود اليدوية: سبب إلزامي، مسودة، واعتماد مدير قبل الترحيل (بند ٣٣).</summary>
public sealed partial class ManualJournalsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateDraftCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly ManualJournalService _service;
    private readonly AppDbContext _db;
    private readonly IClock _clock;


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

    public ManualJournalsViewModel(ManualJournalService service, AppDbContext db, IClock clock)
    {
        _service = service;
        _db = db;
        _clock = clock;
        EntryDate = DateTime.Today;
    }

    [ObservableProperty] private ObservableCollection<AccountOption> accounts = new();
    [ObservableProperty] private AccountOption? debitAccount;
    [ObservableProperty] private AccountOption? creditAccount;
    [ObservableProperty] private DateTime? entryDate;
    [ObservableProperty] private string amount = string.Empty;
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string description = string.Empty;
    [ObservableProperty] private ManualJournalRowItem? selectedRow;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;

    public ObservableCollection<ManualJournalRowItem> Rows { get; } = new();

    /// <summary>كل القيود المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<ManualJournalRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش قيود».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في القيود بالرقم أو السبب أو الحالة — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Reason.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var accounts = await _db.Accounts.AsNoTracking()
            .Where(a => !a.IsHeader && a.IsActive)
            .OrderBy(a => a.Code)
            .Select(a => new AccountOption(a.Id, a.Code + " — " + a.Name))
            .ToListAsync();

        Accounts.Clear();
        foreach (var account in accounts) Accounts.Add(account);
        DebitAccount ??= Accounts.FirstOrDefault();
        CreditAccount ??= Accounts.Skip(1).FirstOrDefault();

        var today = _clock.Today;
        var rows = await _service.ListAsync(today.AddMonths(-3), today, false);
        _allRows.Clear();
        foreach (var row in rows) _allRows.Add(new ManualJournalRowItem(row));
        ApplyFilter();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task CreateDraftAsync()
    {
        if (DebitAccount is null || CreditAccount is null)
        {
            SetStatus("اختار حساب المدين وحساب الدائن");
            return;
        }

        if (DebitAccount.Id == CreditAccount.Id)
        {
            SetStatus("حساب المدين وحساب الدائن لازم يكونوا مختلفين");
            return;
        }

        if (!ArabicInput.TryNumber(Amount, out var value) || value <= 0m)
        {
            SetStatus("اكتب مبلغ أكبر من صفر");
            return;
        }

        var date = DateOnly.FromDateTime(EntryDate ?? DateTime.Today);
        var lines = new[]
        {
            new JournalLineRequest(DebitAccount.Id, value, 0m, null, Description),
            new JournalLineRequest(CreditAccount.Id, 0m, value, null, Description)
        };

        var result = await _service.CreateDraftAsync(date, lines, Reason);
        if (result.IsFailure)
        {
            SetStatus(result.Error.Message);
            return;
        }

        SetStatus("اتحفظت مسودة — محتاجة اعتماد مدير قبل ما تأثر على الدفاتر");
        Amount = string.Empty;
        Reason = string.Empty;
        Description = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync()
    {
        if (SelectedRow is null)
        {
            SetStatus("اختار مسودة من الجدول");
            return;
        }

        var result = await _service.ApproveAsync(SelectedRow.Id);
        SetStatus(result.IsFailure ? result.Error.Message : "اتعتمد القيد واترحّل برقم رسمي");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (SelectedRow is null)
        {
            SetStatus("اختار مسودة من الجدول");
            return;
        }

        var result = await _service.DeleteDraftAsync(SelectedRow.Id, "حذف مسودة من شاشة القيود اليدوية");
        SetStatus(result.IsFailure ? result.Error.Message : "اتشالت المسودة");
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
