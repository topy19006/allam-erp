using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class PartyRowItem
{
    public PartyRowItem(PartyRow row)
    {
        Code = row.Code;
        Name = row.Name;
        Phone = row.Phone;
        Address = row.Address;
        LastDocument = row.LastDocument;
        Balance = row.Balance.ToString("N2", CultureInfo.InvariantCulture);
        HasBalance = row.Balance != 0;
        Status = row.Balance > 0 ? "عليه مستحقات" : "منتظم";
        PillBackground = row.Balance > 0 ? "#F7E3DC" : "#EAF2ED";
        PillForeground = row.Balance > 0 ? "#A84A32" : "#0B4A38";
    }

    public string Code { get; }
    public string Name { get; }
    public string Phone { get; }
    public string Address { get; }
    public string LastDocument { get; }
    public string Balance { get; }
    public bool HasBalance { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>Customers and suppliers list with balances and paging.</summary>
public sealed partial class PartiesViewModel : ObservableObject
{
    private const int PageSize = 12;

    private readonly PartiesQueryService _parties;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private string title = "العملاء";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool onlyWithBalance;
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;
    [ObservableProperty] private string totalLabel = "0";
    [ObservableProperty] private string withBalanceLabel = "0";
    [ObservableProperty] private string balanceLabel = "0";

    private int _page = 1;
    private int _total;

    public PartiesViewModel(PartiesQueryService parties) => _parties = parties;

    public ObservableCollection<PartyRowItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var page = await _parties.LoadAsync(new PartiesFilter(Kind, SearchText, OnlyWithBalance, _page, PageSize));
            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new PartyRowItem(row));

            _total = page.TotalCount;
            Title = Kind == "supplier" ? "الموردون" : "العملاء";
            TotalLabel = page.Summary.Total.ToString("N0", CultureInfo.InvariantCulture);
            WithBalanceLabel = page.Summary.WithBalance.ToString("N0", CultureInfo.InvariantCulture);
            BalanceLabel = page.Summary.TotalBalance.ToString("N0", CultureInfo.InvariantCulture);
            Subtitle = $"{TotalLabel} {Title} · {WithBalanceLabel} عليهم مستحقات · إجمالي {BalanceLabel} ج.م";

            var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"عرض {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)}";
            IsEmpty = Rows.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SetKindAsync(string value)
    {
        Kind = value;
        _page = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
        if (_page >= pages) return;
        _page++;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (_page <= 1) return;
        _page--;
        await LoadAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = ReloadAsync();

    partial void OnOnlyWithBalanceChanged(bool value) => _ = ReloadAsync();

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }
}
