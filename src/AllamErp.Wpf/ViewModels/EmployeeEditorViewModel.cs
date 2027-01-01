using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

/// <summary>اختيار نوع الأجر في الشاشة.</summary>
public sealed record PayTypeOption(string Value, string Title) { public override string ToString() => Title; }

/// <summary>
/// شاشة موظف جديد/تعديل: كل حقول الموظف اللي بتفرق في الحضور والمسير، مع تحقق عربي واضح.
/// الشاشة دي هي المسار الوحيد لإضافة عامل — قبلها كان البرنامج بيعرض الموظفين بس.
/// </summary>
public sealed partial class EmployeeEditorViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly EmployeeAdminService _employees;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private EmployeeEditorRow? selectedEmployee;
    [ObservableProperty] private string code = string.Empty;
    [ObservableProperty] private string fullName = string.Empty;
    [ObservableProperty] private string department = string.Empty;
    [ObservableProperty] private string jobTitle = string.Empty;
    [ObservableProperty] private string payType = EmployeeAdminService.Monthly;
    [ObservableProperty] private string salaryText = string.Empty;
    [ObservableProperty] private string allowanceText = string.Empty;
    [ObservableProperty] private DateTime? hireDate = DateTime.Today;
    [ObservableProperty] private string badgeCode = string.Empty;
    [ObservableProperty] private string phone = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool isError;
    [ObservableProperty] private bool isEditing;
    [ObservableProperty] private string formTitle = "موظف جديد";
    [ObservableProperty] private string countLabel = string.Empty;

    public ObservableCollection<EmployeeEditorRow> Employees { get; } = new();
    public ObservableCollection<string> Departments { get; } = new();

    public IReadOnlyList<PayTypeOption> PayTypes { get; } = new[]
    {
        new PayTypeOption(EmployeeAdminService.Monthly, "شهري"),
        new PayTypeOption(EmployeeAdminService.Piece, "بالقطعة"),
        new PayTypeOption(EmployeeAdminService.Stage, "بالمرحلة")
    };

    public EmployeeEditorViewModel(EmployeeAdminService employees, IClock clock)
    {
        _employees = employees;
        _clock = clock;
    }

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            Departments.Clear();
            foreach (var name in await _employees.DepartmentsAsync()) Departments.Add(name);

            await ReloadListAsync();

            // لو الشاشة اتفتحت من صف في قائمة الموظفين، بنفتح نفس الموظف على طول.
            var requested = Navigation.ScreenRequest.Take("EmployeeEditor");
            var target = requested is null ? null : Employees.FirstOrDefault(e => e.Id == requested.Value);
            if (target is not null)
            {
                // اختيار الصف هو اللي بيحمّل الموظف (OnSelectedEmployeeChanged) — مش بنحمّله مرتين.
                SelectedEmployee = target;
            }
            else
            {
                New();
            }
        }
        finally
        {
            IsLoading = false;
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task ReloadListAsync()
    {
        Employees.Clear();
        foreach (var row in await _employees.ListAsync()) Employees.Add(row);
        CountLabel = $"{Employees.Count} موظف";
    }

    partial void OnSelectedEmployeeChanged(EmployeeEditorRow? value)
    {
        if (value is null) return;
        UiTask.Fire(() => LoadEmployeeAsync(value.Id), nameof(EmployeeEditorViewModel));
    }

    private async Task LoadEmployeeAsync(int employeeId)
    {
        var draft = await _employees.GetAsync(employeeId);
        if (draft is null) return;

        Code = draft.Code;
        FullName = draft.FullName;
        Department = draft.Department;
        JobTitle = draft.JobTitle ?? string.Empty;
        PayType = draft.PayType;
        SalaryText = draft.BaseSalaryOrRate.ToString("0.##", CultureInfo.InvariantCulture);
        AllowanceText = draft.FixedAllowance.ToString("0.##", CultureInfo.InvariantCulture);
        HireDate = draft.HireDate.ToDateTime(TimeOnly.MinValue);
        BadgeCode = draft.BadgeCode ?? string.Empty;
        Phone = draft.Phone ?? string.Empty;
        IsEditing = true;
        FormTitle = $"تعديل الموظف {draft.FullName}";
        ClearMessage();
    }

    /// <summary>تفريغ الفورم لموظف جديد.</summary>
    [RelayCommand]
    private void New()
    {
        SelectedEmployee = null;
        Code = string.Empty;
        FullName = string.Empty;
        Department = string.Empty;
        JobTitle = string.Empty;
        PayType = EmployeeAdminService.Monthly;
        SalaryText = string.Empty;
        AllowanceText = string.Empty;
        HireDate = DateTime.Today;
        BadgeCode = string.Empty;
        Phone = string.Empty;
        IsEditing = false;
        FormTitle = "موظف جديد";
        ClearMessage();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        ClearMessage();

        if (!TryParseAmount(SalaryText, out var salary))
        {
            ShowError("الراتب أو سعر القطعة لازم يكون رقم صحيح");
            return;
        }

        if (!TryParseAmount(string.IsNullOrWhiteSpace(AllowanceText) ? "0" : AllowanceText, out var allowance))
        {
            ShowError("البدل الثابت لازم يكون رقم صحيح");
            return;
        }

        var draft = new EmployeeDraft(Code, FullName, Department, JobTitle, PayType, salary, allowance,
            DateOnly.FromDateTime(HireDate ?? DateTime.Today), BadgeCode, Phone);

        var result = await _employees.SaveAsync(IsEditing ? SelectedEmployee?.Id : null, draft);
        if (result.IsFailure)
        {
            ShowError(result.Error.Message);
            return;
        }

        await ReloadListAsync();
        var saved = result.Value;
        SelectedEmployee = Employees.FirstOrDefault(e => e.Id == saved.Id);
        IsEditing = true;
        FormTitle = $"تعديل الموظف {saved.FullName}";
        StatusMessage = $"اتحفظ: {saved.FullName} ({saved.Code})";
        IsError = false;
    }

    /// <summary>إيقاف/إرجاع الموظف — بيحفظ تاريخه بدل حذفه.</summary>
    [RelayCommand]
    private async Task ToggleStatusAsync()
    {
        if (SelectedEmployee is null) return;

        var active = SelectedEmployee.Status != "active";
        var result = await _employees.SetStatusAsync(SelectedEmployee.Id, active);
        if (result.IsFailure)
        {
            ShowError(result.Error.Message);
            return;
        }

        await ReloadListAsync();
        StatusMessage = active ? "الموظف رجع على رأس العمل" : "الموظف اتوقف (تاريخه محفوظ)";
        IsError = false;
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        await ReloadListAsync();
        StatusMessage = "اتحدّثت القائمة";
        IsError = false;
    }

    private static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return true;

        return AllamErp.Shared.ArabicInput.TryNumber(text, out value)
               || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private void ShowError(string message)
    {
        StatusMessage = message;
        IsError = true;
    }

    private void ClearMessage()
    {
        StatusMessage = string.Empty;
        IsError = false;
    }
}
