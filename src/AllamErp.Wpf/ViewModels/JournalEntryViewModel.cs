using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>حساب في القايمة المنسدلة: كود + اسم.</summary>
public sealed record JournalAccountOption(int Id, string Label);

/// <summary>سطر في قيد اليومية — بيتحسب مع كل تعديل عشان شريط التوازن يتحرك فورًا.</summary>
public sealed partial class JournalEntryLine : ObservableObject
{
    public JournalEntryLine(IReadOnlyList<JournalAccountOption> accounts)
    {
        Accounts = accounts;
    }

    public IReadOnlyList<JournalAccountOption> Accounts { get; }

    [ObservableProperty] private JournalAccountOption? account;
    [ObservableProperty] private string debitText = string.Empty;
    [ObservableProperty] private string creditText = string.Empty;
    [ObservableProperty] private string note = string.Empty;

    public decimal Debit => Parse(DebitText);
    public decimal Credit => Parse(CreditText);

    public bool HasAccount => Account is not null;
    public bool HasValue => Debit > 0m || Credit > 0m;

    partial void OnDebitTextChanged(string value) => OnPropertyChanged(nameof(Debit));
    partial void OnCreditTextChanged(string value) => OnPropertyChanged(nameof(Credit));

    private static decimal Parse(string text) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0m;
}

/// <summary>
/// بند ١٤٤: قيد اليومية بشريط توازن حي — مدين = دائن يبقى أخضر، وأي فرق يبقى أحمر والحفظ مقفول.
/// الترحيل بيمشي على نفس خدمة الترحيل الموجودة، مفيش مسار محاسبي جديد من برّه الـservices.
/// </summary>
public sealed partial class JournalEntryViewModel : ObservableObject
{
    private readonly JournalPostingService _posting;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public JournalEntryViewModel(JournalPostingService posting, IAppDbContext db, IClock clock)
    {
        _posting = posting;
        _db = db;
        _clock = clock;
        DateText = clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<JournalEntryLine> Lines { get; } = new();
    public ObservableCollection<JournalAccountOption> Accounts { get; } = new();

    [ObservableProperty] private string dateText = string.Empty;
    [ObservableProperty] private string description = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool isSaving;
    [ObservableProperty] private decimal totalDebit;
    [ObservableProperty] private decimal totalCredit;
    [ObservableProperty] private bool isBalanced;
    [ObservableProperty] private string balanceLabel = "0.00";
    [ObservableProperty] private string balanceHint = "أضف سطرين على الأقل — واحد مدين وواحد دائن.";

    public string TotalDebitLabel => MoneyFormat.Amount(TotalDebit);
    public string TotalCreditLabel => MoneyFormat.Amount(TotalCredit);
    public bool CanSave => IsBalanced && !IsSaving;

    public async Task LoadAsync()
    {
        if (Accounts.Count == 0)
        {
            var accounts = await _db.Accounts.AsNoTracking()
                .Where(a => a.IsActive && !a.IsHeader)
                .OrderBy(a => a.Code).Take(400)
                .Select(a => new { a.Id, a.Code, a.Name })
                .ToListAsync();

            foreach (var account in accounts)
            {
                Accounts.Add(new JournalAccountOption(account.Id, $"{account.Code} — {account.Name}"));
            }
        }

        if (Lines.Count == 0)
        {
            Lines.Add(new JournalEntryLine(Accounts));
            Lines.Add(new JournalEntryLine(Accounts));
            foreach (var line in Lines) line.PropertyChanged += (_, _) => Recalculate();
        }

        Recalculate();
    }

    [RelayCommand]
    private void AddLine()
    {
        var line = new JournalEntryLine(Accounts);
        line.PropertyChanged += (_, _) => Recalculate();
        Lines.Add(line);
        Recalculate();
    }

    [RelayCommand]
    private void RemoveLine(JournalEntryLine? line)
    {
        if (line is null || Lines.Count <= 2) return;
        Lines.Remove(line);
        Recalculate();
    }

    private void Recalculate()
    {
        TotalDebit = Lines.Sum(l => l.Debit);
        TotalCredit = Lines.Sum(l => l.Credit);

        var filled = Lines.Count(l => l.HasAccount && l.HasValue);
        IsBalanced = filled >= 2 && TotalDebit == TotalCredit && TotalDebit > 0m;

        BalanceLabel = MoneyFormat.Amount(Math.Abs(TotalDebit - TotalCredit));
        BalanceHint = IsBalanced
            ? "القيد متوازن — تقدر تحفظ وترحّل."
            : TotalDebit == 0m && TotalCredit == 0m
                ? "أضف سطرين على الأقل — واحد مدين وواحد دائن."
                : TotalDebit > TotalCredit
                    ? $"ناقص في الدائن: {BalanceLabel}"
                    : $"ناقص في المدين: {BalanceLabel}";

        OnPropertyChanged(nameof(TotalDebitLabel));
        OnPropertyChanged(nameof(TotalCreditLabel));
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (!IsBalanced || IsSaving) return;

        if (!DateOnly.TryParseExact(DateText, "yyyy-MM-dd", out var date))
        {
            StatusMessage = "التاريخ بصيغة yyyy-MM-dd.";
            HasMessage = true;
            return;
        }

        var lines = Lines
            .Where(l => l.HasAccount && l.HasValue)
            .Select(l => new JournalLineRequest(l.Account!.Id, l.Debit, l.Credit, null,
                string.IsNullOrWhiteSpace(l.Note) ? null : l.Note))
            .ToList();

        IsSaving = true;
        try
        {
            var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "manual",
                string.IsNullOrWhiteSpace(Description) ? "قيد يومية" : Description));

            if (posted.IsFailure)
            {
                StatusMessage = posted.Error.Message;
                HasMessage = true;
                return;
            }

            StatusMessage = $"اترحّل قيد رقم {posted.Value.EntryNumber} بمبلغ {TotalDebitLabel} ج.م.";
            HasMessage = true;
            Description = string.Empty;
            Lines.Clear();
            Lines.Add(new JournalEntryLine(Accounts));
            Lines.Add(new JournalEntryLine(Accounts));
            foreach (var line in Lines) line.PropertyChanged += (_, _) => Recalculate();
            Recalculate();
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
