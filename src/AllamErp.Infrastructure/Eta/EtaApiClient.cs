using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AllamErp.Domain.Entities;

namespace AllamErp.Infrastructure.Eta;

/// <summary>إعداد الاتصال ببيئة ETA: العناوين الافتراضية لكل بيئة، وينفع تتغيّر من الإعدادات.</summary>
public sealed record EtaEndpoints(string IdentityBaseUrl, string ApiBaseUrl)
{
    public static EtaEndpoints For(string? environment)
    {
        if (EtaEnvironments.IsProduction(environment))
            return new EtaEndpoints("https://id.eta.gov.eg", "https://api.invoicing.eta.gov.eg");

        return new EtaEndpoints("https://id.preprod.eta.gov.eg", "https://api.preprod.invoicing.eta.gov.eg");
    }
}

/// <summary>رد خام من ETA — الكود والنص وكود الخطأ لو موجود.</summary>
public sealed record EtaRawResponse(bool Ok, int HttpStatus, string Body, string? ErrorCode, string? ErrorMessage,
    TimeSpan? RetryAfter)
{
    public string Summary =>
        Ok ? $"HTTP {HttpStatus}" : $"HTTP {HttpStatus} · {ErrorCode ?? "error"} · {ErrorMessage ?? Truncate(Body)}";

    private static string Truncate(string body) => body.Length <= 200 ? body : body[..200] + "…";
}

/// <summary>ملف جايّ من ETA (زي نسخة الـPDF) — المحتوى بايتات عشان الـPDF ما يتلغبطش بترميز نص.</summary>
public sealed record EtaFileResponse(bool Ok, int HttpStatus, byte[] Content, string? ErrorCode, string? ErrorMessage);

/// <summary>توكن الدخول وحالته.</summary>
public sealed record EtaTokenResult(bool Ok, string? AccessToken, DateTime ExpiresAtUtc, string? Message);

/// <summary>
/// عميل واجهات ETA: توكن OAuth2، رفع المستندات، متابعة الإرسال، وتفاصيل المستند.
/// المواصفة الرسمية:
///   تسجيل الدخول  https://sdk.invoicing.eta.gov.eg/api/01-login-as-taxpayer-system/
///   رفع المستندات https://sdk.invoicing.eta.gov.eg/einvoicingapi/01-submit-documents/
///   متابعة الإرسال https://sdk.invoicing.eta.gov.eg/einvoicingapi/09-get-submission/
///   تفاصيل المستند https://sdk.invoicing.eta.gov.eg/einvoicingapi/11-get-document-details/
/// </summary>
public sealed class EtaApiClient
{
    /// <summary>التوكن عمره ساعة، وبنعيد استخدامه بين الشاشات بدل ما نطلبه كل مرة.</summary>
    private static readonly ConcurrentDictionary<string, (string Token, DateTime ExpiresAtUtc)> TokenCache = new();

    private readonly HttpClient _http;

    public EtaApiClient(HttpClient? http = null) =>
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>بيمسح التوكن المحفوظ — للاختبار ولما يتغير الـClient ID.</summary>
    public static void ClearTokenCache() => TokenCache.Clear();

    public async Task<EtaTokenResult> GetTokenAsync(EtaEndpoints endpoints, string clientId, string clientSecret,
        bool force = false, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"{endpoints.IdentityBaseUrl}|{clientId}";
        if (!force && TokenCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAtUtc > DateTime.UtcNow.AddMinutes(2))
            return new EtaTokenResult(true, cached.Token, cached.ExpiresAtUtc, null);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoints.IdentityBaseUrl}/connect/token");
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["scope"] = "InvoicingAPI"
        });

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var (code, message) = ReadError(body);
                return new EtaTokenResult(false, null, DateTime.MinValue,
                    $"ETA رفضت بيانات الدخول ({(int)response.StatusCode}): {message ?? code ?? Truncate(body)}");
            }

            using var json = JsonDocument.Parse(body);
            var token = json.RootElement.TryGetProperty("access_token", out var tokenElement)
                ? tokenElement.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(token))
                return new EtaTokenResult(false, null, DateTime.MinValue, "رد ETA مفيهوش access_token.");

            var lifetime = json.RootElement.TryGetProperty("expires_in", out var expiresElement) &&
                           expiresElement.TryGetInt32(out var seconds)
                ? seconds
                : 3600;
            var expiresAt = DateTime.UtcNow.AddSeconds(lifetime);
            TokenCache[cacheKey] = (token!, expiresAt);
            return new EtaTokenResult(true, token, expiresAt, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new EtaTokenResult(false, null, DateTime.MinValue,
                $"مش قادر أوصل لسيرفر تسجيل الدخول بتاع ETA: {ex.Message}");
        }
    }

    /// <summary>رفع مستند واحد أو أكثر. الرد 202 معناه «اتقبل للفحص» مش «سليم».</summary>
    public async Task<EtaRawResponse> SubmitAsync(EtaEndpoints endpoints, string token, string payloadJson,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoints.ApiBaseUrl}/api/v1.0/documentsubmissions/");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("ar"));
        request.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
        return await SendAsync(request, cancellationToken);
    }

    /// <summary>حالة إرسال كامل (كل المستندات اللي اترفعت مع بعض).</summary>
    public async Task<EtaRawResponse> GetSubmissionAsync(EtaEndpoints endpoints, string token, string submissionId,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{endpoints.ApiBaseUrl}/api/v1.0/documentsubmissions/{Uri.EscapeDataString(submissionId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("ar"));
        return await SendAsync(request, cancellationToken);
    }

    /// <summary>تفاصيل مستند واحد بالـUUID: الحالة، نتيجة الفحص، وأسباب الرفض.</summary>
    public async Task<EtaRawResponse> GetDocumentDetailsAsync(EtaEndpoints endpoints, string token, string uuid,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{endpoints.ApiBaseUrl}/api/v1.0/documents/{Uri.EscapeDataString(uuid)}/details");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("ar"));
        return await SendAsync(request, cancellationToken);
    }

    /// <summary>
    /// نسخة الضريبة الرسمية (PDF) — فيها الـUUID والـQR وعلامة مائية حسب الحالة.
    /// https://sdk.invoicing.eta.gov.eg/einvoicingapi/10-get-document-printout/
    /// </summary>
    public async Task<EtaFileResponse> GetPrintoutAsync(EtaEndpoints endpoints, string token, string uuid,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{endpoints.ApiBaseUrl}/api/v1.0/documents/{Uri.EscapeDataString(uuid)}/pdf");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/pdf"));

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                var (code, message) = ReadError(body);
                return new EtaFileResponse(false, (int)response.StatusCode, Array.Empty<byte>(), code, message);
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new EtaFileResponse(true, (int)response.StatusCode, bytes, null, null);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new EtaFileResponse(false, 0, Array.Empty<byte>(), "timeout", "ETA ماردتش في الوقت المحدد.");
        }
        catch (HttpRequestException ex)
        {
            return new EtaFileResponse(false, 0, Array.Empty<byte>(), "network", ex.Message);
        }
    }

    private async Task<EtaRawResponse> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var (code, message) = ReadError(body);
            return new EtaRawResponse(response.IsSuccessStatusCode, (int)response.StatusCode, body, code, message,
                RetryAfter(response));
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new EtaRawResponse(false, 0, string.Empty, "timeout", "ETA ماردتش في الوقت المحدد.", null);
        }
        catch (HttpRequestException ex)
        {
            return new EtaRawResponse(false, 0, string.Empty, "network", ex.Message, null);
        }
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var retry = response.Headers.RetryAfter;
        if (retry?.Delta is { } delta) return delta;
        if (retry?.Date is { } date) return date - DateTimeOffset.UtcNow;
        return null;
    }

    /// <summary>كود ورسالة الخطأ من رد ETA — الشكل بيختلف بين {error:{code,message}} و {code,message}.</summary>
    internal static (string? Code, string? Message) ReadError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return (null, null);
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (null, null);

            if (root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object)
                    return (String(error, "code"), String(error, "message"));
                if (error.ValueKind == JsonValueKind.String)
                    return (error.GetString(), String(root, "error_description"));
            }

            return (String(root, "code"), String(root, "message"));
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Truncate(string body) =>
        body.Length <= 300 ? body : body[..300] + "…";

    /// <summary>صياغة مدة الانتظار المطلوبة من ETA بالعربي.</summary>
    public static string DescribeRetry(TimeSpan? retryAfter) =>
        retryAfter is { TotalSeconds: > 0 } value
            ? $"ETA طلبت الانتظار {(int)Math.Ceiling(value.TotalSeconds)} ثانية قبل إعادة المحاولة."
            : string.Empty;

    /// <summary>كود حالة HTTP بصيغة مقروءة للسجل.</summary>
    public static string DescribeStatus(int status) =>
        status == 0 ? "مفيش رد" : $"{status} {(HttpStatusCode)status}";
}
