using System.Collections.ObjectModel;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>دمج المكررين: الحركات والرصيد بيتنقلوا للأصل، والمكرر بيتقفل بسجل.</summary>
public sealed partial class PartyMergeViewModel : ObservableObject
{
    private readonly PartiesQueryService _parties;
    private readonly IAppDbContext _db;

    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private PartyPick? primaryParty;
    [ObservableProperty] private PartyPick? duplicateParty;
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";

    public PartyMergeViewModel(PartiesQueryService parties, IAppDbContext db)
    {
        _parties = parties;
        _db = db;
    }

    public ObservableCollection<PartyPick> Parties { get; } = new();

    public async Task LoadAsync()
    {
        Parties.Clear();
        if (Kind == "supplier")
        {
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted).OrderBy(s => s.Name)
                         .Take(400).Select(s => new { s.Id, s.Name, s.Code }).ToListAsync())
                Parties.Add(new PartyPick(supplier.Id, $"{supplier.Code} — {supplier.Name}"));
        }
        else
        {
            foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                         .Take(400).Select(c => new { c.Id, c.Name, c.Code }).ToListAsync())
                Parties.Add(new PartyPick(customer.Id, $"{customer.Code} — {customer.Name}"));
        }

        PrimaryParty = Parties.FirstOrDefault();
        DuplicateParty = Parties.Skip(1).FirstOrDefault();
    }

    [RelayCommand]
    private async Task SwitchKindAsync(string value)
    {
        Kind = value;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task MergeAsync()
    {
        if (PrimaryParty is null || DuplicateParty is null)
        {
            Message = "اختار الطرف الأصلي والمكرر";
            MessageTone = "#A84A32";
            return;
        }

        var result = await _parties.MergePartiesAsync(Kind, PrimaryParty.Id, DuplicateParty.Id, Reason);
        Message = result.IsSuccess
            ? $"اتدمج في «{PrimaryParty.Label}» — الحركات والرصيد انتقلوا والمكرر اتقفل"
            : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await LoadAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Parties");
}
