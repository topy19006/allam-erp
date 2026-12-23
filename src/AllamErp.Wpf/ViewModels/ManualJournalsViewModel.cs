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

public sealed record AccountOption(int Id, string Label);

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
public sealed partial class ManualJournalsViewModel : ObservableObject
{
    private readonly ManualJournalService _service;
    private readonly AppDbContext _db;
    private readonly IClock _clock;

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

    public async Task LoadAsync()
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
        Rows.Clear();
        foreach (var row in rows) Rows.Add(new ManualJournalRowItem(row));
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

        if (!decimal.TryParse(Amount.Replace(",", string.Empty).Trim(), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var value) || value <= 0m)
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
