using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Licensing;

/// <summary>
/// إعدادات سيرفر التراخيص.
///
/// المفتاح اللي تحت مفتاح عميل بيتبعت من التطبيق نفسه — مش سر حقيقي (أي حد يفكّ الـexe
/// هيشوفه). الحماية الحقيقية إن السيرفر مش بيوقّع ترخيص غير بسيريال صحيح مربوط ببصمة
/// الجهاز، وإن المفتاح الخاص للتوقيع مش موجود في التطبيق ولا في الريبو.
///
/// تقدر تغيّر العنوان أو المفتاح من متغيرات البيئة من غير build:
///   ALLAM_LICENSE_URL, ALLAM_LICENSE_API_KEY
/// </summary>
public sealed record CloudLicenseOptions(string BaseUrl, string ApiKey, TimeSpan Timeout)
{
    public const string DefaultBaseUrl = "https://allam-license.allamtextile.workers.dev";
    public const string DefaultApiKey = "e13882706fe6087986791b12236e4c21f562d0b9102634b3";

    public static CloudLicenseOptions FromEnvironment()
    {
        var url = Environment.GetEnvironmentVariable("ALLAM_LICENSE_URL");
        var key = Environment.GetEnvironmentVariable("ALLAM_LICENSE_API_KEY");
        return new CloudLicenseOptions(
            string.IsNullOrWhiteSpace(url) ? DefaultBaseUrl : url.Trim(),
            string.IsNullOrWhiteSpace(key) ? DefaultApiKey : key.Trim(),
            TimeSpan.FromSeconds(10));
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>
/// عميل سيرفر التراخيص (Cloudflare Worker).
///
/// قاعدة أساسية: مفيش استثناء بيطلع من هنا. أي مشكلة شبكة بترجع Result فاشل، والمستدعي
/// بيسيب حالة الترخيص المحلية زي ما هي — يعني النت المقطوع عمرو ما يقفل ورشة.
/// </summary>
public sealed class CloudLicenseClient : ICloudLicenseClient, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly CloudLicenseOptions _options;

    public CloudLicenseClient(CloudLicenseOptions options)
    {
        _options = options;
        _http = new HttpClient
        {
            BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/"),
            Timeout = options.Timeout
        };
        _http.DefaultRequestHeaders.Add("x-api-key", options.ApiKey);
    }

    public bool IsConfigured => _options.IsConfigured;

    public async Task<Result<CloudActivation>> ActivateAsync(string serial, string machineId, string appVersion,
        CancellationToken cancellationToken = default)
    {
        var body = new Dictionary<string, string?>
        {
            ["code"] = serial,
            ["fingerprint"] = machineId,
            ["machineName"] = Environment.MachineName,
            ["appVersion"] = appVersion
        };

        var response = await PostAsync("v1/wpf/activate", body, cancellationToken).ConfigureAwait(false);
        if (response.IsFailure) return Result.Failure<CloudActivation>(response.Error);

        var parsed = response.Value;
        if (parsed.License is null || string.IsNullOrWhiteSpace(parsed.License.Payload))
            return Result.Failure<CloudActivation>(new Error("license.cloud.empty",
                "سيرفر الترخيص ما بعتش ترخيص — جرّب تاني أو كلّم المالك."));

        return Result.Success(new CloudActivation(
            parsed.Serial ?? string.Empty,
            parsed.CustomerName,
            parsed.Plan,
            GraceDays(parsed),
            SerializeEnvelope(parsed.License),
            ServerTime(parsed),
            parsed.MaxDevices));
    }

    public async Task<Result<CloudCheck>> CheckAsync(string serial, string machineId, string appVersion,
        CancellationToken cancellationToken = default)
    {
        var body = new Dictionary<string, string?>
        {
            ["code"] = serial,
            ["fingerprint"] = machineId,
            ["appVersion"] = appVersion
        };

        var response = await PostAsync("v1/wpf/check", body, cancellationToken).ConfigureAwait(false);
        if (response.IsFailure) return Result.Failure<CloudCheck>(response.Error);

        var parsed = response.Value;
        var status = parsed.Status switch
        {
            "active" => CloudLicenseStatus.Active,
            "revoked" => CloudLicenseStatus.Revoked,
            "suspended" => CloudLicenseStatus.Suspended,
            "expired" => CloudLicenseStatus.Expired,
            _ => CloudLicenseStatus.Unknown
        };

        return Result.Success(new CloudCheck(
            status,
            parsed.License is null ? null : SerializeEnvelope(parsed.License),
            parsed.CustomerName,
            parsed.Plan,
            GraceDays(parsed),
            ServerTime(parsed),
            parsed.Message,
            parsed.MaxDevices));
    }

    private async Task<Result<ServerResponse>> PostAsync(string path, Dictionary<string, string?> body,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            return Result.Failure<ServerResponse>(new Error("license.cloud.disabled",
                "التفعيل الأونلاين مش متظبّط في النسخة دي — استخدم كود التفعيل أو ملف الترخيص."));

        HttpResponseMessage response;
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8,
                "application/json");
            response = await _http.PostAsync(path, content, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result.Failure<ServerResponse>(NetworkError());
        }
        catch (HttpRequestException)
        {
            return Result.Failure<ServerResponse>(NetworkError());
        }
        catch (UriFormatException)
        {
            return Result.Failure<ServerResponse>(new Error("license.cloud.url",
                "عنوان سيرفر الترخيص غير صحيح."));
        }

        using (response)
        {
            string payload;
            try
            {
                payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return Result.Failure<ServerResponse>(NetworkError());
            }

            ServerResponse? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<ServerResponse>(payload, Json);
            }
            catch (JsonException)
            {
                return Result.Failure<ServerResponse>(new Error("license.cloud.server",
                    "سيرفر الترخيص رد برد غير مفهوم — جرّب تاني بعد شوية."));
            }

            if (parsed is null)
                return Result.Failure<ServerResponse>(new Error("license.cloud.server",
                    "سيرفر الترخيص رد برد فاضي."));

            if (!parsed.Ok)
            {
                var code = string.IsNullOrWhiteSpace(parsed.Error) ? "license.cloud.server" : $"license.{parsed.Error}";
                var message = string.IsNullOrWhiteSpace(parsed.Message)
                    ? "سيرفر الترخيص رفض الطلب — جرّب تاني أو كلّم المالك."
                    : parsed.Message!;
                return Result.Failure<ServerResponse>(new Error(code, message));
            }

            return Result.Success(parsed);
        }
    }

    private static Error NetworkError() => new("license.network",
        "مفيش اتصال بسيرفر الترخيص. البرنامج شغال عادي — جرّب تاني لما النت يرجع.");

    private static int GraceDays(ServerResponse parsed) => EffectiveGraceDays(parsed.GraceDays);

    /// <summary>
    /// مهلة الأوفلاين اللي بتيجي من رد السيرفر. لو الحقل ناقص أو بره المدى، الافتراضي
    /// هو اللي محمد طلبه (١٠ أيام) — مش رقم تاني. أي تعديل هنا لازم يعدّي على
    /// <c>Grace_defaults_to_ten_days_when_the_field_is_missing</c>.
    /// </summary>
    public static int EffectiveGraceDays(int? fromServer) =>
        fromServer is > 0 and <= 365 ? Math.Min(fromServer.Value, 90) : 10;

    private static DateTime ServerTime(ServerResponse parsed)
    {
        if (string.IsNullOrWhiteSpace(parsed.ServerTime)) return DateTime.UtcNow;
        return DateTime.TryParse(parsed.ServerTime, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsedTime)
            ? parsedTime
            : DateTime.UtcNow;
    }

    private static string SerializeEnvelope(EnvelopeDto dto) => JsonSerializer.Serialize(new LicenseEnvelope
    {
        Payload = dto.Payload ?? string.Empty,
        Signature = dto.Signature ?? string.Empty,
        Algorithm = string.IsNullOrWhiteSpace(dto.Algorithm) ? "ECDSA-P256-SHA256" : dto.Algorithm!
    });

    public void Dispose() => _http.Dispose();

    private sealed class ServerResponse
    {
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        [JsonPropertyName("message")] public string? Message { get; set; }
        [JsonPropertyName("status")] public string? Status { get; set; }
        [JsonPropertyName("serial")] public string? Serial { get; set; }
        [JsonPropertyName("customerName")] public string? CustomerName { get; set; }
        [JsonPropertyName("plan")] public string? Plan { get; set; }
        [JsonPropertyName("graceDays")] public int? GraceDays { get; set; }
        [JsonPropertyName("serverTime")] public string? ServerTime { get; set; }
        [JsonPropertyName("maxDevices")] public int? MaxDevices { get; set; }
        [JsonPropertyName("license")] public EnvelopeDto? License { get; set; }
    }

    private sealed class EnvelopeDto
    {
        [JsonPropertyName("payload")] public string? Payload { get; set; }
        [JsonPropertyName("signature")] public string? Signature { get; set; }
        [JsonPropertyName("algorithm")] public string? Algorithm { get; set; }
    }
}
