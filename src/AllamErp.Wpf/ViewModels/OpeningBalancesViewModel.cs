using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record OpeningKindOption(string Key, string Label);

public sealed partial class OpeningBalanceRowModel : ObservableObject
{
    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string debit = "0";
    [ObservableProperty] private string credit = "0";

    public decimal DebitValue => Parse(Debit);
    public decimal CreditValue => Parse(Credit);

    private static decimal Parse(string? raw) =>
        decimal.TryParse((raw ?? string.Empty).Replace(",", string.Empty).Trim(), NumberStyles.Number,
            CultureInfo.InvariantCulture, out var value) ? value : 0m;
}

/// <summary>أرصدة افتتاحية في شاشة واحدة بقيد واحد متوازن، ومنع الترحيل لو مش متوازن (بند ٣٢).</summary>
public sealed partial class OpeningBalancesViewModel : ObservableObject
{
    private readonly PeriodCloseService _service;
    private readonly IClock _clock;

    public OpeningBalancesViewModel(PeriodCloseService service, IClock clock)
    {
        _service = service;
        _clock = clock;
        OpeningDate = DateTime.Today;
        Rows.Add(new OpeningBalanceRowModel { Kind = "customer" });
    }

    public IReadOnlyList<OpeningKindOption> Kinds { get; } = new[]
    {
        new OpeningKindOption("customer", "عميل (مدين)"),
        new OpeningKindOption("supplier", "مورد (دائن)"),
        new OpeningKindOption("stock", "مخزون"),
        new OpeningKindOption("cash", "خزينة"),
        new OpeningKindOption("bank", "بنك")
    };

    [ObservableProperty] private DateTime? openingDate;
    [ObservableProperty] private string debitTotal = "0.00";
    [ObservableProperty] private string creditTotal = "0.00";
    [ObservableProperty] private string balanceState = "لسه ما اتعملتش معاينة";
    [ObservableProperty] private bool isBalanced;
    [ObservableProperty] private bool hasPreview;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;

    public ObservableCollection<OpeningBalanceRowModel> Rows { get; } = new();

    [RelayCommand]
    private void AddRow() => Rows.Add(new OpeningBalanceRowModel());

    [RelayCommand]
    private void RemoveRow(OpeningBalanceRowModel? row)
    {
        if (row is not null && Rows.Count > 1) Rows.Remove(row);
    }

    private IReadOnlyList<OpeningBalanceLine> BuildLines() =>
        Rows.Select(r => new OpeningBalanceLine(r.Kind, string.IsNullOrWhiteSpace(r.Name) ? "—" : r.Name.Trim(),
            r.DebitValue, r.CreditValue, null)).ToList();

    [RelayCommand]
    private async Task PreviewAsync()
    {
        var preview = await _service.PreviewOpeningAsync(BuildLines());
        DebitTotal = MoneyFormat.Amount(preview.DebitTotal);
        CreditTotal = MoneyFormat.Amount(preview.CreditTotal);
        IsBalanced = preview.IsBalanced;
        HasPreview = true;
        BalanceState = preview.IsBalanced
            ? "القيد متوازن — جاهز للترحيل"
            : string.Join(" | ", preview.Errors.Count > 0 ? preview.Errors : new[] { "القيد غير متوازن" });
        SetStatus(string.Empty);
    }

    [RelayCommand]
    private async Task PostAsync()
    {
        var preview = await _service.PreviewOpeningAsync(BuildLines());
        if (!preview.IsBalanced)
        {
            HasPreview = true;
            IsBalanced = false;
            BalanceState = string.Join(" | ", preview.Errors.Count > 0 ? preview.Errors : new[] { "القيد غير متوازن" });
            SetStatus("مش هينفع الترحيل — صلّح الفروق الأول");
            return;
        }

        var result = await _service.PostOpeningAsync(DateOnly.FromDateTime(OpeningDate ?? DateTime.Today), BuildLines());
        if (result.IsFailure)
        {
            SetStatus(result.Error.Message);
            return;
        }

        SetStatus($"اترحّل قيد افتتاحي واحد برقم {result.Value.EntryNumber}");
        Rows.Clear();
        Rows.Add(new OpeningBalanceRowModel());
        HasPreview = false;
    }

    private void SetStatus(string message)
    {
        StatusMessage = message;
        HasStatus = !string.IsNullOrWhiteSpace(message);
    }
}
