using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class ReconciliationItem
{
    public ReconciliationItem(ReconciliationRow row)
    {
        Id = row.Id;
        Account = row.AccountName;
        Date = row.StatementDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Statement = row.StatementClosing.ToString("N2", CultureInfo.InvariantCulture);
        Ledger = row.LedgerBalance.ToString("N2", CultureInfo.InvariantCulture);
        Difference = row.Difference.ToString("N2", CultureInfo.InvariantCulture);
        Status = row.Status == "closed" ? "مقفولة" : row.Status == "adjusted" ? "اتسوى فرقها" : "مسودة";
        Lines = $"{row.Cleared}/{row.Lines}";
    }

    public int Id { get; }
    public string Account { get; }
    public string Date { get; }
    public string Statement { get; }
    public string Ledger { get; }
    public string Difference { get; }
    public string Status { get; }
    public string Lines { get; }
}

public sealed class StatementLineItem
{
    public StatementLineItem(StatementLineRow row)
    {
        Date = row.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Reference = row.Reference ?? "—";
        Description = row.Description ?? "—";
        Amount = MoneyFormat.Amount(row.Amount);
        Cleared = row.IsCleared ? "مطابقة" : "غير مطابقة";
        Entry = row.MatchedEntry ?? "—";
        IsCleared = row.IsCleared;
        AmountValue = row.Amount;
    }

    /// <summary>بند ١٣٩: الفرز بين جانب البنك وجانب الدفاتر.</summary>
    public bool IsCleared { get; }
    public decimal AmountValue { get; }

    public string Date { get; }
    public string Reference { get; }
    public string Description { get; }
    public string Amount { get; }
    public string Cleared { get; }
    public string Entry { get; }
}

/// <summary>التسوية البنكية: حركات البنك، المطابقة المقترحة، وترحيل الفرق.</summary>
public sealed partial class BankReconciliationViewModel : ObservableObject
{
    private readonly BankReconciliationService _reconciliation;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string bankSideLabel = "بنك — 0";
    [ObservableProperty] private string bookSideLabel = "دفاتر — 0";
    [ObservableProperty] private string unmatchedLabel = string.Empty;
    [ObservableProperty] private string accountCode = "1120";
    [ObservableProperty] private string statementDate = string.Empty;
    [ObservableProperty] private string statementClosing = "0";
    [ObservableProperty] private string linesText = string.Empty;
    [ObservableProperty] private ReconciliationItem? selected;

    public BankReconciliationViewModel(BankReconciliationService reconciliation, IClock clock)
    {
        _reconciliation = reconciliation;
        _clock = clock;
        StatementDate = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<ReconciliationItem> Items { get; } = new();
    public ObservableCollection<StatementLineItem> Lines { get; } = new();
    /// <summary>بند ١٣٩: جانب البنك (لسه مش مطابقة) وجانب الدفاتر (مطابقة) جنب بعض.</summary>
    public ObservableCollection<StatementLineItem> BankSide { get; } = new();
    public ObservableCollection<StatementLineItem> BookSide { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var rows = await _reconciliation.ListAsync();
            Items.Clear();
            foreach (var row in rows) Items.Add(new ReconciliationItem(row));
            Selected = Items.FirstOrDefault();
            await LoadLinesAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadLinesAsync()
    {
        Lines.Clear();
        if (Selected is null) return;
        foreach (var row in await _reconciliation.LinesAsync(Selected.Id)) Lines.Add(new StatementLineItem(row));

        BankSide.Clear();
        BookSide.Clear();
        foreach (var line in Lines)
        {
            if (line.IsCleared) BookSide.Add(line);
            else BankSide.Add(line);
        }

        BankSideLabel = $"بنك — {BankSide.Count} حركة بإجمالي {BankSide.Sum(l => l.AmountValue):N2}";
        BookSideLabel = $"دفاتر — {BookSide.Count} حركة بإجمالي {BookSide.Sum(l => l.AmountValue):N2}";
        UnmatchedLabel = BankSide.Count == 0
            ? "كل الحركات مطابقة"
            : $"{BankSide.Count} حركة في البنك لسه مش في الدفاتر";
    }

    partial void OnSelectedChanged(ReconciliationItem? value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadLinesAsync);

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (!DateOnly.TryParseExact(StatementDate, AppDate.AcceptedFormats, out var date)
            || !decimal.TryParse(StatementClosing, NumberStyles.Number, CultureInfo.InvariantCulture, out var closing))
        {
            StatusMessage = "راجع التاريخ ورصيد كشف البنك";
            return;
        }

        var result = await _reconciliation.CreateAsync(AccountCode, date, closing);
        StatusMessage = result.IsSuccess ? $"اتعملت تسوية والفرق {result.Value.Difference:N2}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ImportLinesAsync()
    {
        if (Selected is null)
        {
            StatusMessage = "اختار تسوية الأول";
            return;
        }

        var parsed = new List<StatementLineInput>();
        foreach (var line in LinesText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(';', StringSplitOptions.TrimEntries);
            if (parts.Length < 4) continue;
            if (!DateOnly.TryParseExact(parts[0], AppDate.AcceptedFormats, out var date)) continue;
            if (!decimal.TryParse(parts[3], NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)) continue;
            parsed.Add(new StatementLineInput(date, parts[1], parts[2], amount));
        }

        if (parsed.Count == 0)
        {
            StatusMessage = "الصق الحركات بالشكل: التاريخ;المرجع;البيان;المبلغ";
            return;
        }

        var result = await _reconciliation.ImportLinesAsync(Selected.Id, parsed);
        StatusMessage = result.IsSuccess ? $"اتضافت {result.Value} حركة" : result.Error.Message;
        LinesText = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AutoMatchAsync()
    {
        if (Selected is null) return;
        var result = await _reconciliation.AutoMatchAsync(Selected.Id);
        StatusMessage = result.IsSuccess ? $"اتطابق {result.Value} حركة" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PostDifferenceAsync()
    {
        if (Selected is null) return;
        var result = await _reconciliation.PostDifferenceAsync(Selected.Id, _clock.Today);
        StatusMessage = result.IsSuccess ? "اترحّل قيد فرق التسوية" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        if (Selected is null) return;
        var result = await _reconciliation.CloseAsync(Selected.Id);
        StatusMessage = result.IsSuccess ? "اتقفلت التسوية" : result.Error.Message;
        await LoadAsync();
    }
}
