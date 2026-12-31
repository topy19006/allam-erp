using System.Globalization;
using System.Reflection;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using QuestPDF.Fluent;

namespace AllamErp.Infrastructure.Services;

public sealed record UpdateCheck(bool UpdateAvailable, string CurrentVersion, string? LatestVersion,
    string? DownloadUrl, string? Notes, string? Error);

/// <summary>
/// تحديث البرنامج من داخل البرنامج (١٣.٨): فحص نسخة جديدة من رابط تحديث، تنزيلها، ونسخة احتياطية قبل التثبيت.
/// </summary>
public sealed class UpdateService
{
    private readonly SettingsService _settings;
    private readonly BackupService _backups;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public UpdateService(SettingsService settings, BackupService backups, IAuditWriter audit, IClock clock)
    {
        _settings = settings;
        _backups = backups;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>
    /// الإصدار من مكان واحد: AssemblyInformationalVersion (اللي بييجي من Version في الـcsproj)
    /// بدل ما كل شاشة تقرأ Assembly.GetName().Version وتطلع رقم مختلف. بيقبل وجود لاحقة
    /// «+commit» اللي بيضيفها الـSDK وبياخد الرقم اللي قبلها.
    /// </summary>
    public static string CurrentVersion
    {
        get
        {
            // أسمبلية البرنامج نفسه — مش الأداة اللي شغّلته (أداة اللقطات/الاختبارات)،
            // وإلا الشاشة كانت بتقرأ إصدار الأداة (1.0.0) بدل إصدار البرنامج.
            var assembly = typeof(UpdateService).Assembly;
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
            {
                var plus = informational.IndexOf('+');
                return plus > 0 ? informational[..plus] : informational;
            }

            return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        }
    }

    public async Task<UpdateCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        var feed = await _settings.GetAsync(AdminSettingKeys.UpdateFeedUrl, cancellationToken);
        if (string.IsNullOrWhiteSpace(feed))
        {
            return new UpdateCheck(false, CurrentVersion, null, null, null,
                "مفيش رابط تحديث متظبط في الإعدادات");
        }

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var json = await client.GetStringAsync(feed, cancellationToken);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            var latest = root.TryGetProperty("version", out var version) ? version.GetString() : null;
            var url = root.TryGetProperty("url", out var download) ? download.GetString() : null;
            var notes = root.TryGetProperty("notes", out var notesElement) ? notesElement.GetString() : null;

            var available = latest is not null
                            && Version.TryParse(latest, out var latestVersion)
                            && Version.TryParse(CurrentVersion, out var current)
                            && latestVersion > current;

            return new UpdateCheck(available, CurrentVersion, latest, url, notes, null);
        }
        catch (Exception ex)
        {
            return new UpdateCheck(false, CurrentVersion, null, null, null, $"تعذر قراءة رابط التحديث: {ex.Message}");
        }
    }

    /// <summary>تنزيل التحديث بعد نسخة احتياطية إجبارية قبل التثبيت.</summary>
    public async Task<Result<string>> DownloadAsync(UpdateCheck check, string folder,
        CancellationToken cancellationToken = default)
    {
        if (!check.UpdateAvailable || string.IsNullOrWhiteSpace(check.DownloadUrl))
            return Result.Failure<string>(new Error("update.none", "مفيش تحديث متاح للتنزيل"));
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Result.Failure<string>(new Error("update.folder", "مجلد التنزيل غير موجود"));

        var backup = await _backups.BackupAsync(folder, "pre-update", cancellationToken);
        if (backup.IsFailure)
            return Result.Failure<string>(new Error("update.backup",
                "مينفعش نحدّث من غير نسخة احتياطية سليمة: " + backup.Error.Message));

        var fileName = Path.GetFileName(new Uri(check.DownloadUrl).LocalPath);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = $"AllamERP-{check.LatestVersion}.exe";
        var path = Path.Combine(folder, fileName);

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            await using var stream = await client.GetStreamAsync(check.DownloadUrl, cancellationToken);
            await using var file = File.Create(path);
            await stream.CopyToAsync(file, cancellationToken);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("update.download", $"التنزيل فشل: {ex.Message}"));
        }

        await _audit.WriteAsync("update.download", nameof(UpdateService), check.LatestVersion,
            newValueJson: path, reason: $"نسخة احتياطية قبل التحديث: {backup.Value}", cancellationToken: cancellationToken);
        return Result.Success(path);
    }

    public static string BackupNote(Result<string> backup) =>
        backup.IsSuccess ? $"نسخة احتياطية: {backup.Value}" : "تعذر إنشاء النسخة الاحتياطية";
}

/// <summary>ملصقات الرف والكرتونة والشبلونة بالكود والباركود واسم الورشة (١٣.٩).</summary>
public sealed class LabelService
{
    private readonly SettingsService _settings;
    private readonly IClock _clock;

    public LabelService(SettingsService settings, IClock clock)
    {
        _settings = settings;
        _clock = clock;
    }

    public static string KindTitle(string kind) => kind switch
    {
        "carton" => "كرتونة",
        "screen" => "شبلونة",
        _ => "رف"
    };

    public async Task<Result<string>> GenerateAsync(LabelPrintModel request, string kind, string folder,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Code))
            return Result.Failure<string>(new Error("label.code", "الكود مطلوب"));
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Result.Failure<string>(new Error("label.folder", "المجلد غير موجود"));

        var workshop = string.IsNullOrWhiteSpace(request.Workshop)
            ? await _settings.GetAsync(SettingKeys.CompanyName, cancellationToken)
            : request.Workshop;

        var model = request with { Workshop = workshop };
        var copies = Math.Clamp(request.Copies, 1, 200);
        var path = Path.Combine(folder,
            $"label-{kind}-{Sanitize(request.Code)}-{_clock.UtcNow:HHmmss}.pdf");

        AdminPdfDocuments.Labels(model, kind).GeneratePdf(path);
        return await Task.FromResult(Result.Success(path));
    }

    private static string Sanitize(string value) =>
        new(value.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
}
