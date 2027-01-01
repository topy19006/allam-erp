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
public sealed record JournalAccountOption(int Id, string Label) { public override string ToString() => Label; }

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
        ArabicInput.TryNumber(text, out var value) ? value : 0m;

    /// <summary>
    /// سبب رفض السطر، أو null لو سليم. قبل كده كان أي نص مش رقم بيتحوّل صفر، والسطر بيتشال
    /// من القيد بصمت — يعني قيد يترحّل ناقص سطر والمستخدم مش واخد باله.
    /// </summary>
    public string? Validate()
    {
        var hasDebit = !string.IsNullOrWhiteSpace(DebitText);
        var hasCredit = !string.IsNullOrWhiteSpace(CreditText);

        if (hasDebit && !ArabicInput.TryNumber(DebitText, out _)) return "المبلغ في المدين مش رقم";
        if (hasCredit && !ArabicInput.TryNumber(CreditText, out _)) return "المبلغ في الدائن مش رقم";
        if (hasDebit && Debit < 0m) return "المدين مايكونش بالسالب";
        if (hasCredit && Credit < 0m) return "الدائن مايكونش بالسالب";
        if (hasDebit && hasCredit && Debit > 0m && Credit > 0m) return "السطر فيه مدين ودائن مع بعض — واحد بس";
        if (HasValue && !HasAccount) return "اختار الحساب";
        return null;
    }
}

/// <summary>
/// بند ١٤٤: قيد اليومية بشريط توازن حي — مدين = دائن يبقى أخضر، وأي فرق يبقى أحمر والحفظ مقفول.
/// الترحيل بيمشي على نفس خدمة الترحيل الموجودة، مفيش مسار محاسبي جديد من برّه الـservices.
/// </summary>
public sealed partial class JournalEntryViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    private readonly JournalPostingService _posting;
    private readonly IAppDbContext _db;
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

    public JournalEntryViewModel(JournalPostingService posting, IAppDbContext db, IClock clock)
    {
        _posting = posting;
        _db = db;
        _clock = clock;
        DateText = clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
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

    /// <summary>بصمة الشاشة وقت التحميل — الرجوع لنفس القيم معناها «مفيش تعديلات».</summary>
    private string _loadedSignature = string.Empty;

    /// <summary>Esc بيسأل قبل ما يخرج لو فيه تعديلات. الشاشة بتسجل بصمتها بعد التحميل،
    /// والحفظ الناجح بيرجّع الفورم لحالته الأصلية فالبصمة بتطابق من جديد.</summary>
    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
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
        _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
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

        if (!ArabicInput.TryDate(DateText, out var date))
        {
            StatusMessage = "التاريخ بصيغة يوم/شهر/سنة.";
            HasMessage = true;
            return;
        }

        // أي سطر فيه نص مش رقم أو مبلغ سالب بيوقف الحفظ برسالة بتقول رقم السطر،
        // بدل ما يتحوّل صفر ويتشال من القيد بصمت.
        for (var i = 0; i < Lines.Count; i++)
        {
            var problem = Lines[i].Validate();
            if (problem is null) continue;
            StatusMessage = $"السطر {i + 1}: {problem}";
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
