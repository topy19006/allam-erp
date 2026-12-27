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
    /// <summary>
    /// سيرفر التحديثات الافتراضي: آخر إصدار منشور على GitHub بتاع المشروع نفسه.
    /// (رد ٤٠٤ معناه مفيش إصدار منشور — مش خطأ.)
    /// </summary>
    public const string DefaultManifestUrl =
        "https://api.github.com/repos/topy19006/allam-erp/releases/latest";

    public const string NoEndpointMessage = "مفيش رابط تحديث متظبط — ظبّط السيرفر من الإعدادات.";

    public static string CurrentVersion =>
        typeof(SeparationUpdate).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>مقارنة نسختين: هل البيان أحدث من اللي عندنا؟</summary>
    public static bool IsNewer(string? latest, string current)
    {
        if (string.IsNullOrWhiteSpace(latest)) return false;
        return ParseVersion(latest) > ParseVersion(current);
    }

    private static Version ParseVersion(string text)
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
    public static async Task<UpdateStatus> CheckAsync(string current, string? endpoint = null,
        string? manifestPath = null, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(manifestPath))
        {
            var local = ReadManifestFile(manifestPath!);
            return Evaluate(current, local, $"مفيش بيان تحديث في {manifestPath}.");
        }

        return await CheckUrlAsync(current, string.IsNullOrWhiteSpace(endpoint) ? DefaultManifestUrl : endpoint,
            cancellationToken);
    }

    /// <summary>فحص على endpoint معيّن (الافتراضي أو اللي في الإعدادات).</summary>
    public static async Task<UpdateStatus> CheckUrlAsync(string current, string? url,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return Evaluate(current, null, NoEndpointMessage);
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AllamERP-Separation-UpdateCheck");
            using var response = await http.GetAsync(url, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // مفيش إصدار منشور على GitHub — النسخة اللي عندنا هي الأحدث عمليًا.
                return new UpdateStatus(current, null, UpdateState.UpToDate,
                    "مفيش إصدار أحدث منشور على سيرفر التحديثات.", null, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                return Evaluate(current, null,
                    $"سيرفر التحديثات رد {((int)response.StatusCode)} — جرّب تاني بعدين.");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var manifest = Parse(json);
            return Evaluate(current, manifest, "رد سيرفر التحديثات مش مقروء.");
        }
        catch (Exception ex)
        {
            return Evaluate(current, null, $"مش قادر يوصل لسيرفر التحديثات ({ex.GetType().Name}).");
        }
    }

    /// <summary>
    /// بيقبل شكلين: بياننا (Version/Url/Notes/Mandatory) أو رد GitHub releases
    /// (tag_name/html_url/body) — عشان السيرفر الافتراضي يشتغل من غير ملف إضافي.
    /// </summary>
    public static UpdateManifest? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            if (root.TryGetProperty("Version", out var version) || root.TryGetProperty("version", out version))
            {
                return new UpdateManifest(
                    version.GetString() ?? "",
                    GetString(root, "Url") ?? GetString(root, "url") ?? "",
                    GetString(root, "Notes") ?? GetString(root, "notes") ?? "",
                    GetBool(root, "Mandatory") || GetBool(root, "mandatory"));
            }

            var tag = GetString(root, "tag_name") ?? GetString(root, "name");
            if (string.IsNullOrWhiteSpace(tag)) return null;

            var body = GetString(root, "body") ?? "";
            return new UpdateManifest(
                tag!,
                GetString(root, "html_url") ?? "",
                body,
                body.Contains("[mandatory]", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool GetBool(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
