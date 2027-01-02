using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace AllamErp.Wpf.ViewModels;

public sealed class IssueItem
{
    public IssueItem(IntegrityIssue issue)
    {
        Severity = issue.Severity;
        Title = issue.Title;
        Detail = issue.Detail;
        Reference = issue.Reference ?? "—";
        FixKey = issue.FixKey;
        CanFix = issue.HasFix;
    }

    public string Severity { get; }
    public string Title { get; }
    public string Detail { get; }
    public string Reference { get; }
    public string? FixKey { get; }
    public bool CanFix { get; }
}

public sealed class DiagnosticItemRow
{
    public DiagnosticItemRow(DiagnosticItem item)
    {
        Name = item.Name;
        Value = item.Value;
        Status = item.Status switch { "ok" => "سليم", "warn" => "تحذير", _ => "مشكلة" };
        Hint = item.Hint ?? string.Empty;
    }

    public string Name { get; }
    public string Value { get; }
    public string Status { get; }
    public string Hint { get; }
}

/// <summary>
/// الأدوات: فحص سلامة البيانات، استيراد Excel وترحيل الأرصدة، تصدير شامل، تشخيص القاعدة والساعة،
/// صيانة المرفقات، تحديث البرنامج، الملصقات، وسجل الأخطاء.
/// </summary>
public sealed partial class ToolsViewModel : ObservableObject
{
    private readonly DataIntegrityService _integrity;
    private readonly ExcelImportService _import;
    private readonly DataExportService _export;
    private readonly DiagnosticsService _diagnostics;
    private readonly AttachmentMaintenanceService _attachments;
    private readonly UpdateService _update;
    private readonly LabelService _labels;
    private readonly ErrorLogService _errors;
    private readonly ScheduledBackupService _backups;
    private readonly IClock _clock;
    private readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory _scopes;
    private readonly HardDeleteService _hardDelete;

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
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string selectedKind = ExcelImportService.KindItems;
    [ObservableProperty] private string importFile = string.Empty;
    [ObservableProperty] private string previewSummary = string.Empty;
    [ObservableProperty] private string archiveFolder = string.Empty;
    [ObservableProperty] private string archiveCutoff = string.Empty;
    [ObservableProperty] private string updateState = string.Empty;
    [ObservableProperty] private string labelCode = string.Empty;
    [ObservableProperty] private string labelTitle = "شبلونة";
    [ObservableProperty] private string labelKind = "screen";
    [ObservableProperty] private string labelCopies = "1";

    // بند ٦٦: حقول الحذف النهائي — نوع السجل، رقمه، الاسم المكتوب للتأكيد، والسبب.
    public string[] HardDeleteEntities { get; } = HardDeleteService.Entities;
    [ObservableProperty] private string hardDeleteEntity = "Invoice";
    [ObservableProperty] private string hardDeleteId = string.Empty;
    [ObservableProperty] private string hardDeleteLabel = string.Empty;
    [ObservableProperty] private string hardDeleteReason = string.Empty;
    [ObservableProperty] private string hardDeleteStatus = string.Empty;

    public ToolsViewModel(DataIntegrityService integrity, ExcelImportService import, DataExportService export,
        DiagnosticsService diagnostics, AttachmentMaintenanceService attachments, UpdateService update,
        LabelService labels, ErrorLogService errors, ScheduledBackupService backups, IClock clock,
        Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes, HardDeleteService hardDelete)
    {
        _integrity = integrity;
        _import = import;
        _export = export;
        _diagnostics = diagnostics;
        _attachments = attachments;
        _update = update;
        _labels = labels;
        _errors = errors;
        _backups = backups;
        _clock = clock;
        _scopes = scopes;
        _hardDelete = hardDelete;
        ArchiveCutoff = _clock.Today.AddYears(-1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<IssueItem> Issues { get; } = new();
    public ObservableCollection<DiagnosticItemRow> Database { get; } = new();

    private readonly List<IssueItem> _allIssues = new();
    private readonly List<ErrorRow> _allErrors = new();

    /// <summary>بحث محلي في سجل الأخطاء ونتيجة فحص السلامة — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    public ObservableCollection<DiagnosticItemRow> Clock { get; } = new();
    public ObservableCollection<AttachmentRow> Attachments { get; } = new();
    public ObservableCollection<ErrorRow> Errors { get; } = new();

    /// <summary>كل أداة بوصف سطر وزر تشغيل ونتيجة ظاهرة (بند ١٩٩).</summary>
    public ObservableCollection<ToolAction> Tools { get; } = new()
    {
        new ToolAction("integrity", "\uE9D9", "فحص سلامة البيانات", "بيدوّر على قيود مكسورة وأرصدة مش متطابقة ومراجع ناقصة."),
        new ToolAction("export", "\uEDE1", "تصدير شامل", "بيصدّر كل الجداول في ملف Excel واحد للمراجعة أو الأرشفة."),
        new ToolAction("backup", "\uE895", "نسخة مجدولة الآن", "بيشغّل النسخة الاحتياطية المستحقة فورًا بدل ما تستنى الميعاد."),
        new ToolAction("template", "\uE8A5", "تنزيل قالب استيراد", "قالب Excel فاضي بالنوع المختار جاهز للتعبئة والاستيراد."),
        new ToolAction("update", "\uE896", "فحص التحديثات", "بيتأكد لو فيه نسخة أحدث من البرنامج ويقول رقمها."),
        new ToolAction("errors", "\uE7BA", "تصدير سجل الأخطاء", "بيطلّع آخر الأخطاء في ملف تشوفه أو تبعته للدعم."),
        new ToolAction("support", "\uE9D9", "ملف دعم شامل", "ملف واحد فيه الأخطاء المتكررة وربطها بالشاشة والمستخدم."),
        new ToolAction("restoretest", "\uE777", "جرّب الاستعادة", "بيفتح آخر نسخة على قاعدة مؤقتة ويتأكد إنها سليمة وفيها بيانات."),
        new ToolAction("attachments", "\uE8B7", "فحص المرفقات", "ملفات على القرص مش مربوطة بمستند + مرفقات مسجلة ومش موجودة، مع حجر اليتيم."),
        new ToolAction("dbcheck", "\uE9D5", "فحص ملف القاعدة", "فحص كامل لسلامة ملف SQLite وتسجيل النتيجة."),
        new ToolAction("dbsize", "\uE9A9", "حجم القاعدة", "حجم الملف وأكبر الجداول وتنبيه لو عدّى الحد."),
        new ToolAction("bundle", "\uEDE1", "تصدير كامل JSON", "كل الجداول في ملفات JSON Lines مع manifest — قابل للاستيراد في نظام تاني.")
    };

    [RelayCommand]
    private async Task RunToolAsync(ToolAction? tool)
    {
        if (tool is null || tool.IsRunning) return;
        tool.IsRunning = true;
        tool.LastResult = "بيشتغل...";
        try
        {
            switch (tool.Key)
            {
                case "integrity": await CheckIntegrityAsync(); break;
                case "export": await ExportAllAsync(); break;
                case "backup": await RunScheduledBackupAsync(); break;
                case "template": await MakeTemplateAsync(); break;
                case "update": await CheckUpdateAsync(); tool.LastResult = UpdateState; break;
                case "errors": await ExportErrorsAsync(); break;
                case "support": await ExportSupportBundleAsync(); break;
                case "restoretest": await RunRestoreTestAsync(); break;
                case "attachments": await ScanAttachmentsAsync(); break;
                case "dbcheck": await CheckDatabaseFileAsync(); break;
                case "dbsize": await ShowDatabaseSizeAsync(); break;
                case "bundle": await ExportBundleAsync(); break;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }
        finally
        {
            tool.IsRunning = false;
            tool.LastRunAt = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (tool.Key != "update") tool.LastResult = string.IsNullOrWhiteSpace(StatusMessage) ? "خلص" : StatusMessage;
        }
    }

    [RelayCommand]
    private void ShowLastResult(ToolAction? tool)
    {
        if (tool is null) return;
        StatusMessage = $"{tool.Title} — آخر نتيجة ({tool.LastRunAt}): {tool.LastResult}";
    }

    public LabeledOption[] Kinds { get; } = new[]
    {
        ExcelImportService.KindItems, ExcelImportService.KindCustomers, ExcelImportService.KindSuppliers,
        ExcelImportService.KindOpening
    }.Select(key => new LabeledOption(key, Converters.StatusToArabicConverter.Translate(key))).ToArray();

    public LabeledOption[] LabelKinds { get; } = new[] { "shelf", "carton", "screen" }
        .Select(key => new LabeledOption(key, Converters.StatusToArabicConverter.Translate(key))).ToArray();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            await LoadDiagnosticsAsync();
            await LoadAttachmentsAsync();
            await LoadErrorsAsync();
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadDiagnosticsAsync()
    {
        Database.Clear();
        foreach (var item in await _diagnostics.DatabaseAsync()) Database.Add(new DiagnosticItemRow(item));

        Clock.Clear();
        foreach (var item in await _diagnostics.ClockAsync()) Clock.Add(new DiagnosticItemRow(item));
    }

    private async Task LoadAttachmentsAsync()
    {
        Attachments.Clear();
        foreach (var group in await _attachments.ReportAsync()) Attachments.Add(new AttachmentRow(group));
    }

    private async Task LoadErrorsAsync()
    {
        _allErrors.Clear();
        foreach (var log in await _errors.RecentAsync(100)) _allErrors.Add(new ErrorRow(log));
        ApplySearch();
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>بحث محلي في سجل الأخطاء والمشاكل — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;

        Errors.Clear();
        foreach (var row in _allErrors)
        {
            if (term.Length == 0
                || row.Message.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Screen.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.User.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.When.Contains(term, StringComparison.OrdinalIgnoreCase))
                Errors.Add(row);
        }

        Issues.Clear();
        foreach (var row in _allIssues)
        {
            if (term.Length == 0
                || row.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Detail.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Reference.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Severity.Contains(term, StringComparison.OrdinalIgnoreCase))
                Issues.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private async Task CheckIntegrityAsync()
    {
        _allIssues.Clear();
        var issues = await _integrity.CheckAsync();
        foreach (var issue in issues) _allIssues.Add(new IssueItem(issue));
        ApplySearch();
        StatusMessage = $"الفحص خلص: {issues.Count(i => i.Code != "ok")} مشكلة";
    }

    /// <summary>
    /// إصلاح مشكلة من الجدول: معاينة الأول (بنقول هنغيّر إيه بالظبط)، وبعد موافقة المستخدم بيتنفذ.
    /// </summary>
    [RelayCommand]
    private async Task FixIssueAsync(IssueItem? item)
    {
        if (item?.FixKey is null) return;
        try
        {
            var preview = await _integrity.PreviewFixAsync(item.FixKey);
            if (preview.IsFailure)
            {
                StatusMessage = preview.Error.Message;
                return;
            }

            var body = preview.Value.Affected == 0
                ? "مفيش سجلات محتاجة إصلاح."
                : string.Join("\n", preview.Value.Lines.Take(8));
            if (preview.Value.Affected > 8) body += $"\n… و{preview.Value.Affected - 8} كمان";
            var ok = await Views.ConfirmDialog.AskAsync(null, preview.Value.Title,
                $"هيتغيّر {preview.Value.Affected} سجل:\n{body}", "نفّذ الإصلاح");
            if (!ok) return;

            var applied = await _integrity.ApplyFixAsync(item.FixKey);
            StatusMessage = applied.IsSuccess ? applied.Value : applied.Error.Message;
            await CheckIntegrityAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }
    }

    [RelayCommand]
    private async Task MakeTemplateAsync()
    {
        var folder = PrintFolder("import");
        var result = await _import.WriteTemplateAsync(SelectedKind, folder);
        StatusMessage = result.IsSuccess ? $"القالب جاهز: {result.Value}" : result.Error.Message;
    }

    [RelayCommand]
    private void PickImportFile()
    {
        var dialog = new OpenFileDialog { Filter = "Excel|*.xlsx;*.xlsm", CheckFileExists = true };
        if (dialog.ShowDialog() == true) ImportFile = dialog.FileName;
    }

    [RelayCommand]
    private async Task PreviewImportAsync()
    {
        if (string.IsNullOrWhiteSpace(ImportFile))
        {
            StatusMessage = "اختار ملف Excel الأول";
            return;
        }

        var result = await _import.PreviewAsync(SelectedKind, ImportFile);
        if (result.IsFailure)
        {
            PreviewSummary = result.Error.Message;
            return;
        }

        PreviewSummary = result.Value.Errors.Count == 0
            ? $"{result.Value.Rows} صف سليم وجاهز للحفظ"
            : $"{result.Value.Rows} صف وفيه {result.Value.Errors.Count} خطأ: {result.Value.Errors[0].Message} (صف {result.Value.Errors[0].Row})";
    }

    [RelayCommand]
    private async Task CommitImportAsync()
    {
        if (string.IsNullOrWhiteSpace(ImportFile))
        {
            StatusMessage = "اختار ملف Excel الأول";
            return;
        }

        var result = await _import.CommitAsync(SelectedKind, ImportFile);
        StatusMessage = result.IsSuccess
            ? $"اتحفظ {result.Value} صف"
            : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ExportAllAsync()
    {
        var folder = PrintFolder("export");
        var result = await _export.ExportAllAsync(folder);
        StatusMessage = result.IsSuccess
            ? $"اتصدّر {result.Value.Sheets} جدول في {result.Value.ExcelPath}"
            : result.Error.Message;
    }

    [RelayCommand]
    private async Task ArchiveAttachmentsAsync()
    {
        if (!DateOnly.TryParseExact(ArchiveCutoff, AppDate.AcceptedFormats, out var cutoff))
        {
            StatusMessage = "تاريخ الأرشفة بصيغة يوم/شهر/سنة";
            return;
        }

        var folder = string.IsNullOrWhiteSpace(ArchiveFolder) ? PrintFolder("archive") : ArchiveFolder;
        var result = await _attachments.ArchiveOlderThanAsync(cutoff, folder);
        StatusMessage = result.IsSuccess ? $"اتأرشف {result.Value} ملف" : result.Error.Message;
        await LoadAttachmentsAsync();
    }

    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        var check = await _update.CheckAsync();
        UpdateState = check.Error ?? (check.UpdateAvailable
            ? $"فيه نسخة جديدة {check.LatestVersion} (الحالية {check.CurrentVersion})"
            : $"أنت على آخر نسخة ({check.CurrentVersion})");
    }

    [RelayCommand]
    private async Task DownloadUpdateAsync()
    {
        var check = await _update.CheckAsync();
        var folder = PrintFolder("update");
        var result = await _update.DownloadAsync(check, folder);
        UpdateState = result.IsSuccess ? $"التحديث نزل في {result.Value} (مع نسخة احتياطية)" : result.Error.Message;
    }

    [RelayCommand]
    private async Task GenerateLabelAsync()
    {
        if ((string.IsNullOrWhiteSpace(LabelCopies) || !AllamErp.Shared.ArabicInput.TryInt(LabelCopies, out var copies))) copies = 1;

        var result = await _labels.GenerateAsync(
            new LabelPrintModel(LabelTitle, LabelCode, null, null, copies), LabelKind, PrintFolder("labels"));
        StatusMessage = result.IsSuccess ? $"الملصق جاهز: {result.Value}" : result.Error.Message;
    }

    [RelayCommand]
    private async Task ExportErrorsAsync()
    {
        var result = await _errors.ExportAsync(PrintFolder("errors"));
        StatusMessage = result.IsSuccess ? $"سجل الأخطاء اتصدّر: {result.Value}" : result.Error.Message;
    }

    // ===== بند ٦٦: الحذف النهائي ====

    [RelayCommand]
    private async Task PreviewHardDeleteAsync()
    {
        if ((string.IsNullOrWhiteSpace(HardDeleteId) || !AllamErp.Shared.ArabicInput.TryInt(HardDeleteId, out var id)))
        {
            HardDeleteStatus = "اكتب رقم السجل (أرقام بس).";
            return;
        }

        var preview = await _hardDelete.PreviewAsync(HardDeleteEntity, id);
        HardDeleteStatus = preview.IsFailure
            ? preview.Error.Message
            : $"{preview.Value.Label}: {(preview.Value.Allowed ? "ينفع يتحذف نهائيًا" : preview.Value.Reason)}";
    }

    [RelayCommand]
    private async Task DeleteHardDeleteAsync()
    {
        if ((string.IsNullOrWhiteSpace(HardDeleteId) || !AllamErp.Shared.ArabicInput.TryInt(HardDeleteId, out var id)))
        {
            HardDeleteStatus = "اكتب رقم السجل (أرقام بس).";
            return;
        }

        var result = await _hardDelete.DeleteAsync(HardDeleteEntity, id, HardDeleteLabel, HardDeleteReason);
        HardDeleteStatus = result.IsSuccess ? result.Value : result.Error.Message;
        if (result.IsSuccess)
        {
            HardDeleteId = string.Empty;
            HardDeleteLabel = string.Empty;
            HardDeleteReason = string.Empty;
        }
    }

    // ===== القسم ٣: سلامة البيانات والنسخ الاحتياطي =====

    [RelayCommand]
    private async Task ExportSupportBundleAsync()
    {
        var result = await _errors.SupportBundleAsync(PrintFolder("support"));
        StatusMessage = result.IsSuccess ? $"ملف الدعم جاهز: {result.Value}" : result.Error.Message;
    }

    [RelayCommand]
    private async Task RunRestoreTestAsync()
    {
        using var scope = _scopes.CreateScope();
        var health = scope.ServiceProvider.GetRequiredService<DatabaseHealthService>();
        var result = await health.RunMonthlyTestIfDueAsync();
        StatusMessage = result.IsSuccess
            ? $"النسخة سليمة: {result.Value.TableCount} جدول و{(result.Value.RowCount).ToString("N0", CultureInfo.InvariantCulture)} صف في {result.Value.DurationMs} مللي"
            : result.Error.Message;
    }

    [RelayCommand]
    private async Task ScanAttachmentsAsync()
    {
        var scan = await _attachments.ScanAsync();
        StatusMessage = $"ملفات مش مربوطة: {scan.OrphanFiles.Count} ({(scan.OrphanBytes / 1024).ToString("N0", CultureInfo.InvariantCulture)} ك.ب) · " +
                        $"مرفقات مفقودة: {scan.MissingFiles.Count}";
        if (scan.OrphanFiles.Count > 0)
        {
            var quarantine = System.IO.Path.Combine(PrintFolder("attachments"), "quarantine");
            var moved = await _attachments.QuarantineOrphansAsync(quarantine);
            if (moved.IsSuccess) StatusMessage += $" — اتحجر {moved.Value} ملف في {quarantine}";
        }
    }

    [RelayCommand]
    private async Task CheckDatabaseFileAsync()
    {
        using var scope = _scopes.CreateScope();
        var health = scope.ServiceProvider.GetRequiredService<DatabaseHealthService>();
        var result = await health.CheckFileAsync(full: true);
        StatusMessage = result.Ok
            ? $"ملف القاعدة سليم ({result.DurationMs} مللي)"
            : "مشكلة في ملف القاعدة: " + result.Message;
    }

    [RelayCommand]
    private async Task ShowDatabaseSizeAsync()
    {
        using var scope = _scopes.CreateScope();
        var health = scope.ServiceProvider.GetRequiredService<DatabaseHealthService>();
        var size = await health.SizeAsync();
        var biggest = size.Tables.FirstOrDefault();
        StatusMessage = $"حجم القاعدة {(size.FileMegabytes).ToString("N1", CultureInfo.InvariantCulture)} ميجا · {(size.RowCount).ToString("N0", CultureInfo.InvariantCulture)} صف" +
                        (biggest is null ? string.Empty : $" · أكبر جدول {biggest.Table} ({(biggest.Rows).ToString("N0", CultureInfo.InvariantCulture)} صف)") +
                        (size.OverLimit ? $" · عدّى الحد {size.LimitMegabytes} ميجا" : string.Empty);
    }

    [RelayCommand]
    private async Task ExportBundleAsync()
    {
        var result = await _export.ExportBundleAsync(PrintFolder("bundle"));
        StatusMessage = result.IsSuccess ? $"التصدير الكامل جاهز: {result.Value}" : result.Error.Message;
    }

    [RelayCommand]
    private async Task RunScheduledBackupAsync()
    {
        var result = await _backups.RunDueAsync();
        StatusMessage = result.IsSuccess
            ? (result.Value is null ? "مفيش نسخة مستحقة دلوقتي" : $"اتعملت نسخة: {result.Value}")
            : result.Error.Message;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static string PrintFolder(string name)
    {
        var folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", name);
        System.IO.Directory.CreateDirectory(folder);
        return folder;
    }
}

/// <summary>بند ١٩٩: صف أداة — وصف سطر + زر تشغيل بحالة + آخر نتيجة.</summary>
public sealed partial class ToolAction : ObservableObject
{
    public ToolAction(string key, string icon, string title, string description)
    {
        Key = key;
        Icon = icon;
        Title = title;
        Description = description;
    }

    public string Key { get; }
    public string Icon { get; }
    public string Title { get; }
    public string Description { get; }

    [ObservableProperty] private bool isRunning;
    [ObservableProperty] private string lastResult = "لسه متشغلتش";
    [ObservableProperty] private string lastRunAt = "—";
}

public sealed class AttachmentRow
{
    public AttachmentRow(AttachmentGroup group)
    {
        Area = group.Area;
        Files = group.Files.ToString(CultureInfo.InvariantCulture);
        Size = $"{group.Bytes / 1024d / 1024d:0.0} م.ب";
        Missing = group.Missing.ToString(CultureInfo.InvariantCulture);
    }

    public string Area { get; }
    public string Files { get; }
    public string Size { get; }
    public string Missing { get; }
}

public sealed class ErrorRow
{
    public ErrorRow(AllamErp.Domain.Entities.AppErrorLog log)
    {
        When = log.At.ToString(AppDate.DisplayFormatWithTime, CultureInfo.InvariantCulture);
        Screen = log.Screen ?? "—";
        Message = log.Message;
        User = log.UserName ?? "—";
    }

    public string When { get; }
    public string Screen { get; }
    public string Message { get; }
    public string User { get; }
}
