using AllamErp.Application.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed record FileEmployeeOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>مستند في ملف الموظف: بمسار ملف حقيقي عشان المعاينة المصغّرة وزر التحميل.</summary>
public sealed record DocumentRow(int Id, string Kind, string Title, string Date, string Reference,
    string? FilePath)
{
    public bool HasFile => !string.IsNullOrWhiteSpace(FilePath) && System.IO.File.Exists(FilePath);
    public bool IsImage
    {
        get
        {
            if (!HasFile) return false;
            var ext = System.IO.Path.GetExtension(FilePath!).ToLowerInvariant();
            return ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif";
        }
    }
}

public sealed record AttendanceHistoryRow(string Date, string Status, string CheckIn, string CheckOut, string Deduction);

public sealed record PayrollHistoryRow(string Month, string Base, string Piece, string Deductions, string Net);

public sealed record LoanHistoryRow(string Amount, string Installment, string Remaining, string Status);

public sealed record JobHistoryRow(int Id, string Kind, string Date, string Title, string Department, string Note);

/// <summary>
/// ملف الموظف: بياناته وعقده وصورة بطاقته وشهاداته، وتاريخه الوظيفي (تعيين، ترقية، إنهاء) بمرفقات.
/// </summary>
public sealed partial class EmployeeFileViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    /// <summary>نفس مصدر «التاريخ الوظيفي» اللي شاشة `HrTimeline` بتقرا منه — مصدر واحد للحقيقة.</summary>
    private readonly EmployeesQueryService _employees;
    private bool _loading;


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

    public EmployeeFileViewModel(IAppDbContext db, IClock clock, EmployeesQueryService employees)
    {
        _db = db;
        _clock = clock;
        _employees = employees;
    }

    public ObservableCollection<FileEmployeeOption> Employees { get; } = new();
    public ObservableCollection<DocumentRow> Documents { get; } = new();
    public ObservableCollection<JobHistoryRow> History { get; } = new();
    public ObservableCollection<AttendanceHistoryRow> Attendance { get; } = new();
    public ObservableCollection<PayrollHistoryRow> PayrollLines { get; } = new();
    public ObservableCollection<LoanHistoryRow> Loans { get; } = new();

    [ObservableProperty] private bool isDataTab = true;
    [ObservableProperty] private bool isAttendanceTab;
    [ObservableProperty] private bool isPayrollTab;
    [ObservableProperty] private bool isLoansTab;
    [ObservableProperty] private bool isDocsTab;
    [ObservableProperty] private string dropHint = "اسحب عقد أو صورة بطاقة أو شهادة وارميها هنا";
    public ObservableCollection<string> DocumentKinds { get; } = new()
    {
        "contract", "id_card", "certificate", "other"
    };
    public ObservableCollection<string> EventKinds { get; } = new()
    {
        "hired", "promoted", "transferred", "terminated"
    };

    [ObservableProperty] private FileEmployeeOption? selectedEmployee;
    [ObservableProperty] private string codeLabel = "—";
    [ObservableProperty] private string nameLabel = "—";
    [ObservableProperty] private string departmentLabel = "—";
    [ObservableProperty] private string jobTitleLabel = "—";
    [ObservableProperty] private string phoneLabel = "—";
    [ObservableProperty] private string nationalIdLabel = "—";
    [ObservableProperty] private string hireDateLabel = "—";
    [ObservableProperty] private string payLabel = "—";
    [ObservableProperty] private string statusLabel = "—";

    [ObservableProperty] private string documentKind = "contract";
    [ObservableProperty] private string documentTitle = string.Empty;
    [ObservableProperty] private string documentPath = string.Empty;
    [ObservableProperty] private string documentDate = string.Empty;

    [ObservableProperty] private string eventKind = "hired";
    [ObservableProperty] private string eventTitle = string.Empty;
    [ObservableProperty] private string eventDepartment = string.Empty;
    [ObservableProperty] private string eventNote = string.Empty;
    [ObservableProperty] private string eventDate = string.Empty;

    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            Employees.Clear();
            foreach (var employee in await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
                         .OrderBy(e => e.FullName).ToListAsync())
            {
                Employees.Add(new FileEmployeeOption(employee.Id, employee.FullName));
            }

            DocumentDate = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
            EventDate = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
            SelectedEmployee ??= Employees.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await LoadProfileAsync();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedEmployeeChanged(FileEmployeeOption? value)
    {
        if (!_loading && value is not null) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadProfileAsync);
    }

    private async Task LoadProfileAsync()
    {
        Documents.Clear();
        History.Clear();
        if (SelectedEmployee is null) return;

        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == SelectedEmployee.Id);
        if (employee is null) return;

        CodeLabel = employee.Code;
        NameLabel = employee.FullName;
        DepartmentLabel = string.IsNullOrWhiteSpace(employee.Department) ? "—" : employee.Department;
        JobTitleLabel = string.IsNullOrWhiteSpace(employee.JobTitle) ? "—" : employee.JobTitle;
        PhoneLabel = employee.Phone ?? "—";
        NationalIdLabel = employee.NationalId ?? "—";
        HireDateLabel = employee.HireDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        PayLabel = employee.PayType == "piece"
            ? "بالقطعة — " + ArFormat.Number(employee.BaseSalaryOrRate, "N2")
            : "شهري — " + ArFormat.Number(employee.BaseSalaryOrRate, "N2");
        StatusLabel = employee.Status == "active" ? "شغّال" : employee.Status == "terminated" ? "منتهي" : employee.Status;

        foreach (var document in await _db.EmployeeDocuments.AsNoTracking()
                     .Where(d => d.EmployeeId == employee.Id).OrderByDescending(d => d.Id).ToListAsync())
        {
            Documents.Add(new DocumentRow(document.Id, DocumentKindArabic(document.Kind), document.Title,
                document.IssuedOn?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—",
                document.FilePath ?? document.Note ?? "—", document.FilePath));
        }

        // حضور الشهر الأخير ورواتب آخر ٦ شهور والسلف — تبويبات ملف الموظف.
        Attendance.Clear();
        var since = _clock.Today.AddDays(-45);
        foreach (var record in await _db.Attendance.AsNoTracking()
                     .Where(a => a.EmployeeId == employee.Id && a.WorkDate >= since)
                     .OrderByDescending(a => a.WorkDate).Take(45).ToListAsync())
        {
            Attendance.Add(new AttendanceHistoryRow(
                record.WorkDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                record.Status switch
                {
                    "absent" => "غايب", "late" => "متأخر", "leave" => "إجازة", "off" => "راحة", _ => "حاضر"
                },
                record.CheckIn?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "—",
                record.CheckOut?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "—",
                record.DeductionAmount.ToString("N2", CultureInfo.InvariantCulture)));
        }

        PayrollLines.Clear();
        var runs = await _db.PayrollRuns.AsNoTracking().OrderByDescending(r => r.Month).Take(6)
            .Select(r => new { r.Month, Lines = r.Lines.Where(l => l.EmployeeId == employee.Id).ToList() })
            .ToListAsync();
        foreach (var run in runs.Where(r => r.Lines.Count > 0))
        {
            var line = run.Lines[0];
            var deductions = line.AbsenceDeduction + line.LoanDeduction + line.OtherDeductions;
            PayrollLines.Add(new PayrollHistoryRow(run.Month,
                line.BaseAmount.ToString("N2", CultureInfo.InvariantCulture),
                (line.PieceworkAmount + line.BonusAmount).ToString("N2", CultureInfo.InvariantCulture),
                deductions.ToString("N2", CultureInfo.InvariantCulture),
                line.NetPay.ToString("N2", CultureInfo.InvariantCulture)));
        }

        Loans.Clear();
        foreach (var loan in await _db.Loans.AsNoTracking()
                     .Where(l => l.EmployeeId == employee.Id).OrderByDescending(l => l.Id).ToListAsync())
        {
            Loans.Add(new LoanHistoryRow(loan.Amount.ToString("N2", CultureInfo.InvariantCulture),
                loan.InstallmentAmount.ToString("N2", CultureInfo.InvariantCulture),
                loan.Remaining.ToString("N2", CultureInfo.InvariantCulture), loan.Status));
        }

        // التاريخ الوظيفي من نفس دالة `HrTimeline` بالحرف: كانت الشاشة دي بتقرا جدول
        // `EmployeeJobHistory` لوحده، فموظف متعيّن من سنين ومعه تقييمات كان بيقول «٠ أحداث»
        // والشاشة التانية بتعرض نفس الأحداث. المصدر واحد، والفلتر واحد.
        History.Clear();
        var timeline = await _employees.TimelineAsync(employee.Id);
        var index = 0;
        foreach (var entry in timeline.OrderByDescending(e => e.Date))
        {
            History.Add(new JobHistoryRow(++index, TimelineKindArabic(entry.Kind),
                entry.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                entry.Title ?? "—", entry.Document ?? "—", entry.Detail ?? "—"));
        }
    }

    /// <summary>نوع الحدث بعربي — نفس مفردات `EmployeesQueryService.TimelineAsync`.</summary>
    private static string TimelineKindArabic(string kind) => kind switch
    {
        "hired" => "تعيين",
        "promoted" => "ترقية",
        "transferred" => "نقل قسم",
        "terminated" => "إنهاء خدمة",
        "salary" => "تعديل راتب",
        "adjustment" => "مكافأة/جزاء",
        "evaluation" => "تقييم",
        "loan" => "سلفة",
        "contract" => "عقد",
        "leave" => "إجازة",
        _ => kind
    };

    [RelayCommand]
    private async Task AddDocumentAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null || string.IsNullOrWhiteSpace(DocumentTitle))
        {
            Message = "اختر الموظف واكتب اسم المستند.";
            HasMessage = true;
            return;
        }

        // بند ٦٢: نفس حدود الحجم والنوع لكل مرفقات الموظفين.
        string? documentPath = null;
        if (!string.IsNullOrWhiteSpace(DocumentPath))
        {
            var prepared = AllamErp.Wpf.Services.ImageFiles.Prepare(DocumentPath.Trim());
            if (prepared.IsFailure)
            {
                Message = prepared.Error.Message;
                HasMessage = true;
                return;
            }

            documentPath = prepared.Value;
        }

        _db.EmployeeDocuments.Add(new EmployeeDocument
        {
            EmployeeId = SelectedEmployee.Id,
            Kind = string.IsNullOrWhiteSpace(DocumentKind) ? "other" : DocumentKind,
            Title = DocumentTitle.Trim(),
            FilePath = documentPath,
            IssuedOn = DateOnly.TryParseExact(DocumentDate.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var issued)
                ? issued
                : null,
            CreatedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync();

        Message = "اتضاف المستند لملف الموظف.";
        HasMessage = true;
        DocumentTitle = string.Empty;
        DocumentPath = string.Empty;
        await LoadProfileAsync();
    }

    [RelayCommand]
    private void SelectTab(string? key)
    {
        IsDataTab = key is null or "data";
        IsAttendanceTab = key == "attendance";
        IsPayrollTab = key == "payroll";
        IsLoansTab = key == "loans";
        IsDocsTab = key == "docs";
    }

    /// <summary>سحب وإفلات مستند على ملف الموظف: بيتسجل بمساره واسم ملفه.</summary>
    public async Task AddDroppedFileAsync(string path)
    {
        HasMessage = false;
        if (SelectedEmployee is null)
        {
            Message = "اختار الموظف الأول.";
            HasMessage = true;
            return;
        }

        if (!System.IO.File.Exists(path))
        {
            Message = "الملف مش موجود.";
            HasMessage = true;
            return;
        }

        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        var kind = extension switch
        {
            ".png" or ".jpg" or ".jpeg" => "id_card",
            ".pdf" => "contract",
            _ => "other"
        };

        _db.EmployeeDocuments.Add(new EmployeeDocument
        {
            EmployeeId = SelectedEmployee.Id,
            Kind = kind,
            Title = System.IO.Path.GetFileNameWithoutExtension(path),
            FilePath = path,
            IssuedOn = _clock.Today,
            CreatedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync();

        Message = $"اتضاف المستند {System.IO.Path.GetFileName(path)} لملف {NameLabel}.";
        HasMessage = true;
        IsDocsTab = true;
        IsDataTab = false;
        await LoadProfileAsync();
    }

    /// <summary>فتح المستند بالبرنامج الافتراضي.</summary>
    [RelayCommand]
    private void OpenDocument(DocumentRow? document)
    {
        HasMessage = false;
        if (document?.FilePath is null || !System.IO.File.Exists(document.FilePath))
        {
            Message = "المستند مش متسجل بملف على الجهاز.";
            HasMessage = true;
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(document.FilePath)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Message = $"تعذّر فتح المستند: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
            HasMessage = true;
        }
    }

    [RelayCommand]
    private async Task AddHistoryAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null)
        {
            Message = "اختر الموظف.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(EventDate.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
        {
            Message = "التاريخ لازم يكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        _db.EmployeeJobHistory.Add(new EmployeeJobHistory
        {
            EmployeeId = SelectedEmployee.Id,
            EventKind = string.IsNullOrWhiteSpace(EventKind) ? "hired" : EventKind,
            EventDate = date,
            Title = string.IsNullOrWhiteSpace(EventTitle) ? null : EventTitle.Trim(),
            Department = string.IsNullOrWhiteSpace(EventDepartment) ? null : EventDepartment.Trim(),
            Note = string.IsNullOrWhiteSpace(EventNote) ? null : EventNote.Trim(),
            CreatedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync();

        Message = "اتضاف الحدث للتاريخ الوظيفي.";
        HasMessage = true;
        EventTitle = string.Empty;
        EventNote = string.Empty;
        await LoadProfileAsync();
    }

    private static string DocumentKindArabic(string kind) => kind switch
    {
        "contract" => "عقد",
        "id_card" => "بطاقة",
        "certificate" => "شهادة",
        _ => "مستند"
    };

    private static string EventKindArabic(string kind) => kind switch
    {
        "hired" => "تعيين",
        "promoted" => "ترقية",
        "transferred" => "نقل",
        "terminated" => "إنهاء خدمة",
        _ => kind
    };
}
