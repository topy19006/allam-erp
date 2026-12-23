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

public sealed record CashBoxOption(int Id, string Name, string BalanceLabel);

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
public sealed partial class CashCountViewModel : ObservableObject
{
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
    [ObservableProperty] private string bookBalance = "0.00";
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;
    [ObservableProperty] private bool isBusy;

    public ObservableCollection<CashCountRowItem> Rows { get; } = new();

    partial void OnSelectedBoxChanged(CashBoxOption? value) => BookBalance = value?.BalanceLabel ?? "0.00";

    public async Task LoadAsync()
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
            Rows.Clear();
            foreach (var row in rows) Rows.Add(new CashCountRowItem(row));
        }
        finally
        {
            IsBusy = false;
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
        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var counted))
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
