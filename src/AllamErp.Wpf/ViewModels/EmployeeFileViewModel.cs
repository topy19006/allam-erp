using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record FileEmployeeOption(int Id, string Label);

public sealed record DocumentRow(int Id, string Kind, string Title, string Date, string Reference);

public sealed record JobHistoryRow(int Id, string Kind, string Date, string Title, string Department, string Note);

/// <summary>
/// ملف الموظف: بياناته وعقده وصورة بطاقته وشهاداته، وتاريخه الوظيفي (تعيين، ترقية، إنهاء) بمرفقات.
/// </summary>
public sealed partial class EmployeeFileViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private bool _loading;

    public EmployeeFileViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<FileEmployeeOption> Employees { get; } = new();
    public ObservableCollection<DocumentRow> Documents { get; } = new();
    public ObservableCollection<JobHistoryRow> History { get; } = new();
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
        _loading = true;
        try
        {
            Employees.Clear();
            foreach (var employee in await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
                         .OrderBy(e => e.FullName).ToListAsync())
            {
                Employees.Add(new FileEmployeeOption(employee.Id, employee.FullName));
            }

            DocumentDate = _clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            EventDate = _clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            SelectedEmployee ??= Employees.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await LoadProfileAsync();
    }

    partial void OnSelectedEmployeeChanged(FileEmployeeOption? value)
    {
        if (!_loading && value is not null) _ = LoadProfileAsync();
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
        HireDateLabel = employee.HireDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        PayLabel = employee.PayType == "piece"
            ? "بالقطعة — " + employee.BaseSalaryOrRate.ToString("N2", CultureInfo.InvariantCulture)
            : "شهري — " + employee.BaseSalaryOrRate.ToString("N2", CultureInfo.InvariantCulture);
        StatusLabel = employee.Status == "active" ? "شغّال" : employee.Status == "terminated" ? "منتهي" : employee.Status;

        foreach (var document in await _db.EmployeeDocuments.AsNoTracking()
                     .Where(d => d.EmployeeId == employee.Id).OrderByDescending(d => d.Id).ToListAsync())
        {
            Documents.Add(new DocumentRow(document.Id, DocumentKindArabic(document.Kind), document.Title,
                document.IssuedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—",
                document.FilePath ?? document.Note ?? "—"));
        }

        foreach (var entry in await _db.EmployeeJobHistory.AsNoTracking()
                     .Where(h => h.EmployeeId == employee.Id).OrderByDescending(h => h.EventDate).ToListAsync())
        {
            History.Add(new JobHistoryRow(entry.Id, EventKindArabic(entry.EventKind),
                entry.EventDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                entry.Title ?? "—", entry.Department ?? "—", entry.Note ?? "—"));
        }
    }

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

        _db.EmployeeDocuments.Add(new EmployeeDocument
        {
            EmployeeId = SelectedEmployee.Id,
            Kind = string.IsNullOrWhiteSpace(DocumentKind) ? "other" : DocumentKind,
            Title = DocumentTitle.Trim(),
            FilePath = string.IsNullOrWhiteSpace(DocumentPath) ? null : DocumentPath.Trim(),
            IssuedOn = DateOnly.TryParseExact(DocumentDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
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
    private async Task AddHistoryAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null)
        {
            Message = "اختر الموظف.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(EventDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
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
