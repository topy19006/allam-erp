using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace AllamErp.Infrastructure.Integrations.Eta;

/// <summary>نتيجة طلب التوكن — من غير أي سر جوه.</summary>
public sealed record EtaTokenResult(bool Ok, string? AccessToken, string? ErrorCode, string? ErrorMessage,
    DateTimeOffset? ExpiresAt);

/// <summary>مصدر توكن ETA (OAuth 2.0 client credentials).</summary>
public interface IEtaAccessTokenProvider
{
    /// <summary>بيرجع توكن صالح، وبينسخه من الكاش لو لسه ما انتهاش.</summary>
    Task<EtaTokenResult> GetAccessTokenAsync(EtaApiOptions options, bool forceRefresh = false,
        CancellationToken cancellationToken = default);

    /// <summary>بيلغي التوكن المخزّن (بعد 401 مثلاً) عشان الطلب الجاي يجيب واحد جديد.</summary>
    void Invalidate(EtaApiOptions options);
}

/// <summary>
/// POST /connect/token على خدمة الهوية، OAuth 2.0 client credentials:
/// Basic(base64(clientId:clientSecret)) + grant_type=client_credentials.
/// التوكن بيتخزن في الذاكرة لكل (بيئة + Client ID) وبينتهي قبل انتهائه الحقيقي بهامش.
/// مفيش أي سر أو توكن بيتكتب في اللوج.
/// </summary>
public sealed class EtaAccessTokenProvider : IEtaAccessTokenProvider
{
    private sealed record CachedToken(string Token, DateTimeOffset ExpiresAt);

    private readonly ConcurrentDictionary<string, CachedToken> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);
    private readonly HttpClient _http;
    private readonly ILogger<EtaAccessTokenProvider> _logger;
    private readonly Func<DateTimeOffset> _now;

    public EtaAccessTokenProvider(HttpClient http, ILogger<EtaAccessTokenProvider> logger,
        Func<DateTimeOffset>? now = null)
    {
        _http = http;
        _logger = logger;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    private static string CacheKey(EtaApiOptions options) =>
        $"{options.IdentityBaseUrl}|{options.ClientId}|{options.OnBehalfOf}";

    public void Invalidate(EtaApiOptions options) => _cache.TryRemove(CacheKey(options), out _);

    public async Task<EtaTokenResult> GetAccessTokenAsync(EtaApiOptions options, bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        if (!options.IsConfigured)
            return new EtaTokenResult(false, null, "NotConfigured", options.Missing, null);

        var key = CacheKey(options);
        if (!forceRefresh && _cache.TryGetValue(key, out var cached) && cached.ExpiresAt > _now())
            return new EtaTokenResult(true, cached.Token, null, null, cached.ExpiresAt);

        var gate = _gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // حد تاني ممكن يكون جاب توكن واحنا مستنيين.
            if (!forceRefresh && _cache.TryGetValue(key, out cached) && cached.ExpiresAt > _now())
                return new EtaTokenResult(true, cached.Token, null, null, cached.ExpiresAt);

            return await RequestTokenAsync(options, key, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<EtaTokenResult> RequestTokenAsync(EtaApiOptions options, string key,
        CancellationToken cancellationToken)
    {
        var url = $"{options.IdentityBaseUrl.TrimEnd('/')}/connect/token";
        using var request = new HttpRequestMessage(HttpMethod.Post, url);

        // Basic authentication per RFC 2617: client id + client secret. مابيتسجلوش في أي لوج.
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.ClientId}:{options.ClientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(options.OnBehalfOf))
            request.Headers.TryAddWithoutValidation("onbehalfof", options.OnBehalfOf);

        var form = new List<KeyValuePair<string, string>>
        {
            new("grant_type", "client_credentials")
        };
        if (!string.IsNullOrWhiteSpace(options.Scope)) form.Add(new("scope", options.Scope!));
        request.Content = new FormUrlEncodedContent(form);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.RequestTimeout);

        string body;
        int status;
        try
        {
            using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            status = (int)response.StatusCode;
            body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("ETA token request timed out after {Timeout} against {Url}", options.RequestTimeout, url);
            return new EtaTokenResult(false, null, "Timeout", "خدمة هوية ETA ما ردّتش في الوقت المحدد", null);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("ETA token request failed: {Reason}", ex.Message);
            return new EtaTokenResult(false, null, "NetworkError", $"مشكلة شبكة مع خدمة هوية ETA: {ex.Message}", null);
        }

        if (status is < 200 or >= 300)
        {
            var (code, message) = ParseError(body);
            _logger.LogWarning("ETA token request rejected with HTTP {Status} ({Code}): {Message}", status, code,
                message);
            return new EtaTokenResult(false, null, code ?? $"HTTP{status}",
                message ?? $"خدمة هوية ETA ردّت بكود {status}", null);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var token = root.TryGetProperty("access_token", out var tokenElement) ? tokenElement.GetString() : null;
            if (string.IsNullOrWhiteSpace(token))
                return new EtaTokenResult(false, null, "BadTokenResponse", "رد خدمة هوية ETA مفيهوش access_token", null);

            var expiresIn = root.TryGetProperty("expires_in", out var expiresElement) &&
                            expiresElement.TryGetInt32(out var seconds) && seconds > 0
                ? seconds
                : 3600;

            var lifetime = TimeSpan.FromSeconds(expiresIn) - options.TokenExpirySkew;
            if (lifetime < TimeSpan.FromSeconds(30)) lifetime = TimeSpan.FromSeconds(30);
            var expiresAt = _now() + lifetime;

            _cache[key] = new CachedToken(token!, expiresAt);
            _logger.LogInformation("ETA access token issued for {Environment}, valid until {ExpiresAt:O}",
                options.Environment, expiresAt);
            return new EtaTokenResult(true, token, null, null, expiresAt);
        }
        catch (JsonException)
        {
            _logger.LogWarning("ETA token response was not valid JSON (HTTP {Status})", status);
            return new EtaTokenResult(false, null, "BadTokenResponse", "رد خدمة هوية ETA مش JSON صالح", null);
        }
    }

    /// <summary>بيقرا شكل الخطأ القياسي {error:{code,message}} وشكل الـthrottling {error,message,code}.</summary>
    private static (string? Code, string? Message) ParseError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return (null, null);
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object)
                {
                    var code = error.TryGetProperty("code", out var codeElement) ? codeElement.GetString() : null;
                    var message = error.TryGetProperty("message", out var messageElement)
                        ? messageElement.GetString()
                        : null;
                    return (code, message);
                }

                var flatCode = error.ValueKind == JsonValueKind.String ? error.GetString() : null;
                var flatMessage = root.TryGetProperty("message", out var rootMessage)
                    ? rootMessage.GetString()
                    : root.TryGetProperty("error_description", out var description)
                        ? description.GetString()
                        : null;
                return (flatCode, flatMessage);
            }

            if (root.TryGetProperty("error_description", out var onlyDescription))
                return (null, onlyDescription.GetString());
        }
        catch (JsonException)
        {
            // مش JSON — بنرجع من غير تفاصيل.
        }

        return (null, null);
    }
}
