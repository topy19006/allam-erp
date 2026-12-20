using System.Collections.ObjectModel;
using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public partial class ShellViewModel : ObservableObject
{
    private readonly NavigationService _navigation;
    private readonly ICurrentUser _currentUser;
    private readonly SettingsService _settings;

    [ObservableProperty] private object? currentView;
    [ObservableProperty] private string currentTitle = "لوحة القيادة";
    [ObservableProperty] private string userName = string.Empty;
    [ObservableProperty] private string roleName = string.Empty;
    [ObservableProperty] private string companyName = string.Empty;
    [ObservableProperty] private string licenseStatus = "غير مفعل";
    [ObservableProperty] private string searchText = string.Empty;

    public ObservableCollection<NavGroup> Groups { get; } = new();

    public event EventHandler? LogoutRequested;

    public ShellViewModel(NavigationService navigation, ICurrentUser currentUser, SettingsService settings)
    {
        _navigation = navigation;
        _currentUser = currentUser;
        _settings = settings;

        UserName = currentUser.UserName ?? string.Empty;
        RoleName = currentUser.RoleName ?? string.Empty;
        BuildNavigation();
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            CompanyName = await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyName) ?? "مطبعة علام";
        }
        catch
        {
            CompanyName = "مطبعة علام";
        }
    }

    private void BuildNavigation()
    {
        Groups.Add(new NavGroup("الرئيسية", new[]
        {
            new NavItem("Dashboard", "لوحة القيادة")
        }));
        Groups.Add(new NavGroup("المبيعات والعملاء", new[]
        {
            new NavItem("Parties", "العملاء والموردون"),
            new NavItem("Sales", "المبيعات")
        }));
        Groups.Add(new NavGroup("المخزون والمشتريات", new[]
        {
            new NavItem("Items", "الأصناف والمخزون"),
            new NavItem("Stock", "حركات المخزون والجرد"),
            new NavItem("Purchases", "المشتريات")
        }));
        Groups.Add(new NavGroup("الإنتاج والخياطة", new[]
        {
            new NavItem("Production", "أوامر الإنتاج والخياطة"),
            new NavItem("ProductionLog", "تسجيل الإنتاج ويومية العمال")
        }));
        Groups.Add(new NavGroup("الطباعة", new[]
        {
            new NavItem("Printing", "الطباعة بالسلك سكرين")
        }));
        Groups.Add(new NavGroup("الفريق", new[]
        {
            new NavItem("Employees", "الموظفون والحضور والسلف"),
            new NavItem("Payroll", "مسير الرواتب")
        }));
        Groups.Add(new NavGroup("المالية والنظام", new[]
        {
            new NavItem("Accounting", "الحسابات"),
            new NavItem("Reports", "التقارير"),
            new NavItem("Settings", "الإعدادات والمستخدمون")
        }));
    }

    [RelayCommand]
    private void Navigate(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var view = _navigation.Create(key);
        if (view is null) return;

        CurrentView = view;
        CurrentTitle = Groups.SelectMany(g => g.Items)
            .FirstOrDefault(i => i.Key == key)?.Title ?? string.Empty;
    }

    [RelayCommand]
    private void Logout() => LogoutRequested?.Invoke(this, EventArgs.Empty);
}

public sealed class NavGroup
{
    public NavGroup(string title, IEnumerable<NavItem> items)
    {
        Title = title;
        Items = new ObservableCollection<NavItem>(items);
    }

    public string Title { get; }
    public ObservableCollection<NavItem> Items { get; }
}

public sealed record NavItem(string Key, string Title);
