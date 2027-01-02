using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class EmployeeRowItem
{
    public EmployeeRowItem(EmployeeRow row)
    {
        Id = row.Id;
        Code = row.Code;
        Name = row.Name;
        Initials = Controls.ProdHr.AvatarTile.Initials(row.Name);
        JobTitle = row.JobTitle;
        Department = row.Department;
        HireDate = row.HireDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Salary = MoneyFormat.Plain(row.Salary);
        Status = row.Status switch
        {
            "active" => "نشط",
            "leave" => "إجازة",
            _ => "موقوف"
        };
        StatusKey = row.Status == "active" ? "active" : row.Status == "leave" ? "leave" : "stopped";
    }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public string Initials { get; }
    public string JobTitle { get; }
    public string Department { get; }
    public string HireDate { get; }
    public string Salary { get; }
    public string Status { get; }
    public string StatusKey { get; }
}

/// <summary>Employees list with payroll totals and paging.</summary>
public sealed partial class EmployeesViewModel : ObservableObject
{
    private const int PageSize = 12;

    private readonly EmployeesQueryService _employees;
    private readonly AttendanceService _attendance;

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل ناجح خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    // ---------------- علامة التحميل متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة ----------------

    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا: الشاشة اللي بتحمّل في أقل من كده
    /// مش بتشوف ومضة خالص — والبطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    private const int VisualDelayMs = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث».</summary>
    private void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }
    [ObservableProperty] private bool isEmpty;
    /// <summary>رسالة الشاشة: خطأ تحميل قائمة الموظفين.</summary>
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string departmentFilter = "كل الأقسام";
    [ObservableProperty] private string jobFilter = "كل الوظائف";
    [ObservableProperty] private string statusFilter = "كل الحالات";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;

    private int _page = 1;
    private int _total;

    public EmployeesViewModel(EmployeesQueryService employees, AttendanceService attendance)
    {
        _employees = employees;
        _attendance = attendance;
    }

    public ObservableCollection<EmployeeRowItem> Rows { get; } = new();
    public ObservableCollection<string> DepartmentOptions { get; } = new() { "كل الأقسام" };
    public ObservableCollection<string> JobOptions { get; } = new() { "كل الوظائف" };
    public ObservableCollection<string> StatusOptions { get; } = new() { "كل الحالات", "نشط", "إجازة", "موقوف" };

    /// <summary>عدد الغياب النهارده — شارة في هيدر قسم الموظفين.</summary>
    [ObservableProperty] private string absentTodayLabel = "0";

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var department = DepartmentFilter == "كل الأقسام" ? null : DepartmentFilter;
            var job = JobFilter == "كل الوظائف" ? null : JobFilter;
            var status = StatusFilter switch
            {
                "نشط" => "active",
                "إجازة" => "leave",
                "موقوف" => "stopped",
                _ => null
            };
            var page = await _employees.LoadAsync(
                new EmployeesFilter(SearchText, department, _page, PageSize, job, status));
            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new EmployeeRowItem(row));

            if (DepartmentOptions.Count == 1)
            {
                foreach (var name in await _employees.DepartmentsAsync())
                {
                    if (!DepartmentOptions.Contains(name)) DepartmentOptions.Add(name);
                }
            }

            if (JobOptions.Count == 1)
            {
                foreach (var jobTitle in await _employees.JobTitlesAsync())
                {
                    if (!JobOptions.Contains(jobTitle)) JobOptions.Add(jobTitle);
                }
            }

            // نفس رقم شاشة الحضور بالظبط — بنفس الدالة، مش بحساب تاني. «غايب» = حد سجّل غياب بس؛
            // اليوم اللي ملهوش سجل بيتقال جنبه «بلا سجل» بدل ما يتحسب غياب أو يبان صفر كأنه مقاس.
            var today = await _attendance.DayAsync();
            AbsentTodayLabel = today.NoRecord == 0
                ? today.Absent.ToString("N0", CultureInfo.InvariantCulture)
                : $"{today.Absent.ToString("N0", CultureInfo.InvariantCulture)} · بلا سجل {today.NoRecord.ToString("N0", CultureInfo.InvariantCulture)}";

            _total = page.TotalCount;
            var s = page.Summary;
            // الهيدر = مجموع عمود «الراتب» بالحرف. قبل كده كان بيعرض صافي المسير (بعد ضريبة
            // وتأمينات ومن غير الموظف اللي في إجازة) تحت لابل «إجمالي رواتب الشهر» — رقم مالوش تفسير.
            Subtitle = $"{QtyFormat.Value(s.Total)} موظف · " +
                       $"{s.Departments.ToString("N0", CultureInfo.InvariantCulture)} أقسام · إجمالي الرواتب " +
                       $"{s.MonthlySalaries.ToString("N0", CultureInfo.InvariantCulture)} ج.م";

            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"عرض {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)} موظفًا";
            IsEmpty = Rows.Count == 0;
            Message = null;
            HasMessage = false;
        }
        catch (Exception ex)
        {
            // الشاشة الرئيسية للقسم: خطأ تحميل بيظهر في بانر واضح بدل ما يضيع في الـlog.
            Message = $"تعذّر تحميل قائمة الموظفين: {ex.Message}";
            HasMessage = true;
            IsEmpty = Rows.Count == 0;
            MarkLoaded();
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

    /// <summary>فتح ملف الموظف في شاشة «موظف جديد / تعديل» من صف القائمة — قبل كده القائمة مكانتش بتوصل لأي موظف.</summary>
    [RelayCommand]
    private void OpenEmployee(EmployeeRowItem? row)
    {
        if (row is null) return;
        AllamErp.Wpf.Navigation.ScreenRequest.Set("EmployeeEditor", row.Id);
        AllamErp.Wpf.Navigation.ShellNavigation.Show("EmployeeEditor");
    }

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

    private readonly AllamErp.Wpf.Services.Debouncer _searchDebounce = new();

    /// <summary>بند ٨٢: تأخير ٢٠٠ مللي + حد أدنى حرفين قبل ما البحث يشغّل استعلام.</summary>
    partial void OnSearchTextChanged(string value)
    {
        if (value.Length > 0 && value.Length < AllamErp.Wpf.Services.Debouncer.MinimumLength) return;
        _searchDebounce.Run(() => ReloadAsync());
    }

    partial void OnDepartmentFilterChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), nameof(EmployeesViewModel));

    partial void OnJobFilterChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), nameof(EmployeesViewModel));

    partial void OnStatusFilterChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), nameof(EmployeesViewModel));

    /// <summary>شارة الغياب في الهيدر بتفتح شاشة الحضور على غياب النهارده.</summary>
    [RelayCommand]
    private void OpenAbsentToday()
    {
        Controls.ProdHr.ScreenIntent.RequestAttendanceAbsent();
        AllamErp.Wpf.Navigation.ShellNavigation.Show("Attendance");
    }

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }
}
