using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

using AllamErp.Wpf.Formatting;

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
        DueDate = row.DueDate;
        IsPending = row.Status == "pending";
        AmountValue = row.Amount;
        PartyId = row.PartyId;
        Amount = MoneyFormat.Amount(row.Amount);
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
    public decimal AmountValue { get; }
    public int? PartyId { get; }
    public string Status { get; }
    public string Party { get; }
    public string Box { get; }
    public string Days { get; }
    public DateOnly DueDate { get; }
    public bool IsPending { get; }
}

/// <summary>بند ١٣٦: يوم في تقويم الاستحقاق — العدد اللي مستحق فيه.</summary>
public sealed class ChequeDayItem
{
    public ChequeDayItem(DateOnly date, int count, bool isToday)
    {
        Count = count;
        HasItems = count > 0;
        DayLabel = date.ToString("dd/MM", CultureInfo.InvariantCulture);
        WeekdayLabel = date.DayOfWeek switch
        {
            DayOfWeek.Saturday => "سبت",
            DayOfWeek.Sunday => "حد",
            DayOfWeek.Monday => "اثنين",
            DayOfWeek.Tuesday => "ثلاثاء",
            DayOfWeek.Wednesday => "أربع",
            DayOfWeek.Thursday => "خميس",
            _ => "جمعة"
        };
        IsToday = isToday;
    }

    public string DayLabel { get; }
    public string WeekdayLabel { get; }
    public int Count { get; }
    public bool HasItems { get; }
    public bool IsToday { get; }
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
    /// <summary>بند ١٣٦: تقويم صغير للاستحقاقات (١٤ يوم جاي).</summary>
    public ObservableCollection<ChequeDayItem> DueCalendar { get; } = new();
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

            // بند ١٣٦: تقويم استحقاقات الأسبوعين الجايين
            DueCalendar.Clear();
            var start = _clock.Today;
            for (var offset = 0; offset < 14; offset++)
            {
                var day = start.AddDays(offset);
                var count = Rows.Count(r => r.IsPending && r.DueDate == day);
                DueCalendar.Add(new ChequeDayItem(day, count, offset == 0));
            }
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

    /// <summary>بند ١٤٦: شيك وارد محصّل ← سند قبض معبأ في شاشة السندات.</summary>
    [RelayCommand]
    private void ReceiptVoucher(ChequeItem? row)
    {
        if (row is null) return;
        if (row.Direction != "وارد")
        {
            StatusMessage = "سند القبض بيتعمل من الشيكات الواردة بس.";
            return;
        }

        if (row.PartyId is not { } partyId)
        {
            StatusMessage = "الشيك مش مربوط بعميل، اربطه الأول.";
            return;
        }

        AllamErp.Wpf.Navigation.ReceiptDraftHandoff.Put(new AllamErp.Wpf.Navigation.ReceiptDraft(
            partyId, row.Party, row.AmountValue, _clock.Today.ToString("yyyy-MM-dd"),
            $"تحصيل شيك رقم {row.Number}" + (string.IsNullOrWhiteSpace(row.Bank) || row.Bank == "—" ? string.Empty : $" — {row.Bank}")));
        AllamErp.Wpf.Navigation.ShellNavigation.Show("Vouchers");
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
