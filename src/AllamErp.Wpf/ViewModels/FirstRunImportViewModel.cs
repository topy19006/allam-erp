using System.Globalization;
using System.Collections.ObjectModel;
using System.IO;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>خطوة استيراد واحدة (بند ١٨٤).</summary>
public sealed partial class ImportStep : ObservableObject
{
    public ImportStep(string kind, string title, string hint)
    {
        Kind = kind;
        Title = title;
        Hint = hint;
    }

    public string Kind { get; }
    public string Title { get; }
    public string Hint { get; }

    [ObservableProperty] private string filePath = string.Empty;
    [ObservableProperty] private string status = "لسه ما اتعملش";
    [ObservableProperty] private string preview = string.Empty;
    [ObservableProperty] private int rows;
    [ObservableProperty] private bool hasFile;

    partial void OnFilePathChanged(string value) => HasFile = !string.IsNullOrWhiteSpace(value);

    public ObservableCollection<string> Errors { get; } = new();
}

/// <summary>
/// استيراد أول مرة (بند ١٨٤): عملاء ← موردين ← أصناف ← أرصدة افتتاحية، من قالب واحد لكل نوع،
/// مع معاينة وأخطاء صف بصف قبل الترحيل.
/// </summary>
public sealed partial class FirstRunImportViewModel : ObservableObject
{
    private readonly ExcelImportService _import;

    [ObservableProperty] private bool isBusy;

    public bool CanRun => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanRun));
    [ObservableProperty] private string statusMessage =
        "نزّل القالب، املا البيانات، وبعدين اختار الملف واعمل معاينة قبل الترحيل.";

    public ObservableCollection<ImportStep> Steps { get; } = new()
    {
        new ImportStep(ExcelImportService.KindCustomers, "العملاء", "الكود، الاسم، التليفون، العنوان، حد الائتمان"),
        new ImportStep(ExcelImportService.KindSuppliers, "الموردون", "الكود، الاسم، التليفون، مدة التوريد"),
        new ImportStep(ExcelImportService.KindItems, "الأصناف", "الكود، الاسم، الوحدة، سعر البيع، التكلفة"),
        new ImportStep(ExcelImportService.KindOpening, "الأرصدة الافتتاحية", "عميل/مورد/صنف + الرصيد الافتتاحي")
    };

    public FirstRunImportViewModel(ExcelImportService import) => _import = import;

    public Task LoadAsync() => Task.CompletedTask;

    [RelayCommand]
    private async Task DownloadTemplateAsync(ImportStep? step)
    {
        if (step is null) return;

        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "AllamERP", "import-templates");
        var result = await _import.WriteTemplateAsync(step.Kind, folder);
        StatusMessage = result.IsSuccess
            ? $"القالب جاهز: {result.Value}"
            : result.Error.Message;
    }

    [RelayCommand]
    private void ChooseFile(ImportStep? step)
    {
        if (step is null) return;

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Excel|*.xlsx;*.xlsm",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true) step.FilePath = dialog.FileName;
    }

    [RelayCommand]
    private async Task PreviewAsync(ImportStep? step)
    {
        if (step is null || !step.HasFile) return;

        var result = await _import.PreviewAsync(step.Kind, step.FilePath);
        if (result.IsFailure)
        {
            step.Status = "الملف مرفوض";
            step.Errors.Clear();
            step.Errors.Add(result.Error.Message);
            return;
        }

        ApplyPreview(step, result.Value);
    }

    private static void ApplyPreview(ImportStep step, ImportPreview preview)
    {
        step.Rows = preview.Rows;
        step.Errors.Clear();
        foreach (var issue in preview.Errors.Take(50))
            step.Errors.Add($"صف {issue.Row}: {issue.Message}");

        step.Preview = $"{(preview.Rows).ToString("N0", CultureInfo.InvariantCulture)} صف · {(preview.Errors.Count).ToString("N0", CultureInfo.InvariantCulture)} خطأ";
        step.Status = preview.Errors.Count == 0 ? "جاهز للترحيل" : "فيه أخطاء — صلّح الملف الأول";
    }

    [RelayCommand]
    private async Task CommitAsync(ImportStep? step)
    {
        if (step is null || !step.HasFile) return;

        IsBusy = true;
        try
        {
            var result = await _import.CommitAsync(step.Kind, step.FilePath);
            if (result.IsFailure)
            {
                step.Status = "الترحيل فشل";
                step.Errors.Clear();
                step.Errors.Add(result.Error.Message);
                return;
            }

            step.Status = $"اترحّل {(result.Value).ToString("N0", CultureInfo.InvariantCulture)} صف";
            StatusMessage = $"{step.Title}: {step.Status}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>بينفّذ الخطوات اللي ليها ملف بالترتيب: معاينة، ولو مفيش أخطاء يترحّل.</summary>
    [RelayCommand]
    private async Task RunAllAsync()
    {
        IsBusy = true;
        try
        {
            var done = 0;
            foreach (var step in Steps.Where(s => s.HasFile))
            {
                await PreviewAsync(step);
                if (step.Errors.Count > 0)
                {
                    StatusMessage = $"اتوقف عند «{step.Title}» — فيه {step.Errors.Count} خطأ، صلّح الملف وجرّب تاني";
                    return;
                }

                await CommitAsync(step);
                if (!step.Status.StartsWith("اترحّل", StringComparison.Ordinal))
                {
                    StatusMessage = $"اتوقف عند «{step.Title}»: {step.Status}";
                    return;
                }

                done++;
            }

            StatusMessage = done == 0
                ? "مفيش ملفات مختارة — اختار ملف لكل نوع عايز ترحّله"
                : $"خلص الاستيراد الأول: {done} نوع اترحّلوا";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
