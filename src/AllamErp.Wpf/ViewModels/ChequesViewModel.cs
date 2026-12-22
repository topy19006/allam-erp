using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed class ChequeItem
{
    public ChequeItem(ChequeRow row)
    {
        Id = row.Id;
        Number = row.ChequeNumber;
        Direction = row.DirectionTitle;
        Bank = row.BankName ?? "—";
        Due = row.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Amount = row.Amount.ToString("N2", CultureInfo.InvariantCulture);
        Status = row.StatusTitle;
        Party = row.PartyName ?? "—";
        Box = row.CashBoxName ?? "—";
        Days = row.IsOverdue ? $"متأخر {Math.Abs(row.DaysToDue)} يوم" :
            row.DaysToDue == 0 ? "مستحق النهاردة" : $"باقي {row.DaysToDue} يوم";
        DueKind = row.IsOverdue ? "overdue"
            : row.DaysToDue <= 0 ? "today"
            : row.DaysToDue <= 7 ? "soon"
            : "later";
        IsNear = DueKind is "overdue" or "today" or "soon";
    }

    /// <summary>بند ١٣٦: شارة على الشيك القريب — متأخر / النهاردة / خلال أسبوع.</summary>
    public string DueKind { get; }
    public bool IsNear { get; }

    public int Id { get; }
    public string Number { get; }
    public string Direction { get; }
    public string Bank { get; }
    public string Due { get; }
    public string Amount { get; }
    public string Status { get; }
    public string Party { get; }
    public string Box { get; }
    public string Days { get; }
}

/// <summary>سجل الشيكات: وارد وصادر، استحقاق وحالة، وتنبيه قبل الاستحقاق.</summary>
public sealed partial class ChequesViewModel : ObservableObject
{
    private readonly ChequeService _cheques;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string directionFilter = string.Empty;
    [ObservableProperty] private string statusFilter = string.Empty;
    [ObservableProperty] private string dueSoonLabel = "0";
    [ObservableProperty] private string newNumber = string.Empty;
    [ObservableProperty] private string newDirection = "in";
    [ObservableProperty] private string newBank = string.Empty;
    [ObservableProperty] private string newDue = string.Empty;
    [ObservableProperty] private string newAmount = string.Empty;
    [ObservableProperty] private int newCashBoxId;
    [ObservableProperty] private ChequeItem? selected;

    public ChequesViewModel(ChequeService cheques, IAppDbContext db, IClock clock)
    {
        _cheques = cheques;
        _db = db;
        _clock = clock;
        NewDue = _clock.Today.AddDays(30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<ChequeItem> Rows { get; } = new();
    public ObservableCollection<OptionItem> Boxes { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Boxes.Clear();
            foreach (var box in await _db.CashBoxes.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync())
            {
                Boxes.Add(new OptionItem(box.Id, box.Name));
            }

            if (NewCashBoxId == 0) NewCashBoxId = Boxes.FirstOrDefault()?.Id ?? 0;

            var rows = await _cheques.ListAsync(
                string.IsNullOrWhiteSpace(DirectionFilter) ? null : DirectionFilter,
                string.IsNullOrWhiteSpace(StatusFilter) ? null : StatusFilter,
                _clock.Today.AddMonths(-6), _clock.Today.AddMonths(6));

            Rows.Clear();
            foreach (var row in rows) Rows.Add(new ChequeItem(row));

            DueSoonLabel = (await _cheques.DueSoonAsync(7)).Count.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (!DateOnly.TryParseExact(NewDue, "yyyy-MM-dd", out var due))
        {
            StatusMessage = "تاريخ الاستحقاق بصيغة yyyy-MM-dd";
            return;
        }

        if (!decimal.TryParse(NewAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
        {
            StatusMessage = "أدخل قيمة صحيحة";
            return;
        }

        var result = await _cheques.RegisterAsync(NewNumber, NewDirection, NewBank, due, amount, null, null,
            NewCashBoxId == 0 ? null : NewCashBoxId, null);

        StatusMessage = result.IsSuccess ? $"اتسجل شيك {NewNumber}" : result.Error.Message;
        if (result.IsSuccess)
        {
            NewNumber = string.Empty;
            NewAmount = string.Empty;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task CollectAsync(ChequeItem? row)
    {
        if (row is null) return;
        var result = await _cheques.ChangeStatusAsync(row.Id, ChequeStatus.Collected, _clock.Today);
        StatusMessage = result.IsSuccess ? $"اتحصل شيك {row.Number}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ReturnAsync(ChequeItem? row)
    {
        if (row is null) return;
        var result = await _cheques.ChangeStatusAsync(row.Id, ChequeStatus.Returned, _clock.Today);
        StatusMessage = result.IsSuccess ? $"اتسجل ارتجاع شيك {row.Number}" : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
