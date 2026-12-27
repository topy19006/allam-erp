using System.Text.Json;

namespace Allam.Separation.Update;

/// <summary>حالة فحص التحديث زي ما الشاشة بتعرضها.</summary>
public enum UpdateState { UpToDate, Available, Mandatory, Failed }

/// <summary>بيان التحديث اللي بيتقرا من سيرفر التحديثات (JSON).</summary>
public sealed record UpdateManifest(string Version, string Url, string Notes, bool Mandatory);

/// <summary>نتيجة الفحص: الحالة + الأرقام + رسالة تشرح السبب لو فشل.</summary>
public sealed record UpdateStatus(
    string CurrentVersion,
    string? LatestVersion,
    UpdateState State,
    string Message,
    string? DownloadUrl,
    string? Notes)
{
    public bool IsMandatory => State == UpdateState.Mandatory;

    public string StateLabel => State switch
    {
        UpdateState.Mandatory => "تحديث إجباري",
        UpdateState.Available => "تحديث متاح",
        UpdateState.UpToDate => "النسخة محدّثة",
        _ => "مش قادر يفحص",
    };
}

/// <summary>
/// فحص التحديثات: مقارنة نسخة البرنامج ببيان التحديث. التحديث الإجباري بيقفل الشغل
/// لحد ما الفني ينزّله — ده اللي البرنامج المرجعي بيعمله، وهو اللي كان ناقص عندنا.
/// </summary>
public static class SeparationUpdate
{
    /// <summary>سيرفر التحديثات الافتراضي — ملف JSON ثابت على الفرع الرئيسي.</summary>
    public const string DefaultManifestUrl =
        "https://raw.githubusercontent.com/topy19006/allam-erp/main/update.json";

    public static string CurrentVersion =>
        typeof(SeparationUpdate).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>مقارنة نسختين: هل البيان أحدث من اللي عندنا؟</summary>
    public static bool IsNewer(string? latest, string current)
    {
        if (string.IsNullOrWhiteSpace(latest)) return false;
        return Parse(latest) > Parse(current);
    }

    private static Version Parse(string text)
    {
        var clean = text.Trim().TrimStart('v', 'V');
        var dash = clean.IndexOfAny(new[] { '-', '+' });
        if (dash > 0) clean = clean[..dash];
        return Version.TryParse(clean, out var version) ? version : new Version(0, 0);
    }

    public static UpdateStatus Evaluate(string current, UpdateManifest? manifest, string? failure = null)
    {
        if (manifest is null)
        {
            return new UpdateStatus(current, null, UpdateState.Failed,
                failure ?? "مش قادر يوصل لسيرفر التحديثات — جرّب تاني لما النت يرجع.", null, null);
        }

        if (!IsNewer(manifest.Version, current))
        {
            return new UpdateStatus(current, manifest.Version, UpdateState.UpToDate,
                $"النسخة {current} هي الأحدث.", null, manifest.Notes);
        }

        return manifest.Mandatory
            ? new UpdateStatus(current, manifest.Version, UpdateState.Mandatory,
                $"النسخة {manifest.Version} إجبارية — لازم تحدّث قبل ما تكمّل شغل.", manifest.Url, manifest.Notes)
            : new UpdateStatus(current, manifest.Version, UpdateState.Available,
                $"فيه نسخة أحدث: {manifest.Version}.", manifest.Url, manifest.Notes);
    }

    /// <summary>قراءة البيان من ملف محلي (اختبارات/لقطات) — نفس شكل اللي على السيرفر.</summary>
    public static UpdateManifest? ReadManifestFile(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(path))
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// فحص فعلي عبر الشبكة. أي فشل (نت مقطوع، سيرفر واقف، JSON غلط) بيرجع Failed
    /// برسالة مفهومة — الشغل مايقفش عشان فحص التحديث.
    /// </summary>
    public static async Task<UpdateStatus> CheckAsync(string current, string? manifestPath = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(manifestPath))
        {
            var local = ReadManifestFile(manifestPath!);
            return Evaluate(current, local, $"مفيش بيان تحديث في {manifestPath}.");
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            var json = await http.GetStringAsync(DefaultManifestUrl, cancellationToken);
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json);
            return Evaluate(current, manifest, "بيان التحديث على السيرفر مش مقروء.");
        }
        catch (Exception ex)
        {
            return Evaluate(current, null, $"مش قادر يوصل لسيرفر التحديثات ({ex.GetType().Name}).");
        }
    }
}
