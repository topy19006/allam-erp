using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class EmployeeRowItem
{
    public EmployeeRowItem(EmployeeRow row)
    {
        Code = row.Code;
        Name = row.Name;
        Initials = row.Name.Trim().Length > 0 ? row.Name.Trim()[..1] : "؟";
        JobTitle = row.JobTitle;
        Department = row.Department;
        HireDate = row.HireDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Salary = row.Salary.ToString("N0", CultureInfo.InvariantCulture);
        Status = row.Status switch
        {
            "active" => "نشط",
            "leave" => "إجازة",
            _ => "موقوف"
        };
        PillBackground = row.Status == "active" ? "#EAF2ED" : "#F7EDD6";
        PillForeground = row.Status == "active" ? "#0B4A38" : "#8C6420";
    }

    public string Code { get; }
    public string Name { get; }
    public string Initials { get; }
    public string JobTitle { get; }
    public string Department { get; }
    public string HireDate { get; }
    public string Salary { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>Employees list with payroll totals and paging.</summary>
public sealed partial class EmployeesViewModel : ObservableObject
{
    private const int PageSize = 12;

    private readonly EmployeesQueryService _employees;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string departmentFilter = "كل الأقسام";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;

    private int _page = 1;
    private int _total;

    public EmployeesViewModel(EmployeesQueryService employees) => _employees = employees;

    public ObservableCollection<EmployeeRowItem> Rows { get; } = new();
    public ObservableCollection<string> DepartmentOptions { get; } = new() { "كل الأقسام" };

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var department = DepartmentFilter == "كل الأقسام" ? null : DepartmentFilter;
            var page = await _employees.LoadAsync(new EmployeesFilter(SearchText, department, _page, PageSize));
            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new EmployeeRowItem(row));

            if (DepartmentOptions.Count == 1)
            {
                foreach (var name in await _employees.DepartmentsAsync())
                {
                    if (!DepartmentOptions.Contains(name)) DepartmentOptions.Add(name);
                }
            }

            _total = page.TotalCount;
            var s = page.Summary;
            Subtitle = $"{s.Total.ToString("N0", CultureInfo.InvariantCulture)} موظف · " +
                       $"{s.Departments.ToString("N0", CultureInfo.InvariantCulture)} أقسام · إجمالي رواتب الشهر " +
                       $"{s.MonthlySalaries.ToString("N0", CultureInfo.InvariantCulture)} ج.م";

            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"عرض {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)} موظفًا";
            IsEmpty = Rows.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>شاشات الموظفين والرواتب اللي مش في القائمة الجانبية — كلها بتتوصل من هنا.</summary>
    public IReadOnlyList<AllamErp.Wpf.Navigation.SectionShortcut> Shortcuts { get; } = new[]
    {
        new AllamErp.Wpf.Navigation.SectionShortcut("WorkerDues", "مستحقات العمال"),
        new AllamErp.Wpf.Navigation.SectionShortcut("Attendance", "الحضور والانصراف"),
        new AllamErp.Wpf.Navigation.SectionShortcut("Payroll", "مسير الرواتب"),
        new AllamErp.Wpf.Navigation.SectionShortcut("PieceRates", "أسعار القطع"),
        new AllamErp.Wpf.Navigation.SectionShortcut("LabourCost", "تكلفة العمالة"),
        new AllamErp.Wpf.Navigation.SectionShortcut("Loans", "السلف"),
        new AllamErp.Wpf.Navigation.SectionShortcut("Leaves", "الأجازات"),
        new AllamErp.Wpf.Navigation.SectionShortcut("Adjustments", "المكافآت والجزاءات"),
        new AllamErp.Wpf.Navigation.SectionShortcut("EmployeeFile", "ملف الموظف"),
        new AllamErp.Wpf.Navigation.SectionShortcut("Settlement", "تصفية الحساب")
    };

    [RelayCommand]
    private void OpenShortcut(AllamErp.Wpf.Navigation.SectionShortcut? shortcut)
    {
        if (shortcut is not null) AllamErp.Wpf.Navigation.ShellNavigation.Show(shortcut.Key);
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

    partial void OnDepartmentFilterChanged(string value) => _ = ReloadAsync();

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }
}
