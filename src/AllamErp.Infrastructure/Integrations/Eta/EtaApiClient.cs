using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace AllamErp.Infrastructure.Integrations.Eta;

/// <summary>
/// عميل واجهة الفاتورة الإلكترونية المصرية (ETA): المصادقة، الإرسال، وقراءة الاستجابة والحالة.
/// النطاق هنا هو الـAPI بس — المستند نفسه (البيانات والتوقيع) بييجي جاهز من <see cref="IEtaPayloadSource"/>
/// والعميل بيلفّه في مظروف الإرسال زي ما هو.
/// المراجع الرسمية: https://sdk.invoicing.eta.gov.eg/api/01-login-as-taxpayer-system/
/// https://sdk.invoicing.eta.gov.eg/einvoicingapi/01-submit-documents/
/// https://sdk.invoicing.eta.gov.eg/einvoicingapi/11-get-document-details/
/// https://sdk.invoicing.eta.gov.eg/einvoicingapi/09-get-submission/
/// https://sdk.invoicing.eta.gov.eg/standard-error-response/
/// https://sdk.invoicing.eta.gov.eg/apigovernance/
/// </summary>
public sealed class EtaApiClient : IEtaApiClient
{
    /// <summary>المسار الرسمي للإرسال. المفتاح في التوثيق: POST /api/v1.0/documentsubmissions/</summary>
    internal const string SubmissionsPath = "/api/v1.0/documentsubmissions";

    private readonly HttpClient _http;
    private readonly IEtaAccessTokenProvider _tokens;
    private readonly IEtaApiOptionsProvider _optionsProvider;
    private readonly ILogger<EtaApiClient> _logger;

    public EtaApiClient(HttpClient http, IEtaAccessTokenProvider tokens, IEtaApiOptionsProvider optionsProvider,
        ILogger<EtaApiClient> logger)
    {
        _http = http;
        _tokens = tokens;
        _optionsProvider = optionsProvider;
        _logger = logger;
    }

    private sealed record RawResponse(
        int Status,
        string Body,
        string? CorrelationId,
        int? RetryAfterSeconds,
        int Attempts,
        string? ErrorCode,
        string? ErrorMessage)
    {
        public bool Ok => Status is >= 200 and < 300;
        public bool Transport => Status == 0;
    }

    // ===== الإرسال =====

    public async Task<EtaSubmitResult> SubmitAsync(IReadOnlyList<EtaDocumentPayload> documents,
        CancellationToken cancellationToken = default)
    {
        var options = await _optionsProvider.GetAsync(cancellationToken).ConfigureAwait(false);

        var validation = ValidatePayloads(documents);
        if (validation.Error is not null)
            return new EtaSubmitResult(0, null, PendingOutcomes(documents, "InvalidPayload", validation.Error), 0, false,
                null, "InvalidPayload", validation.Error, null);

        if (!options.IsConfigured)
            return new EtaSubmitResult(0, null, PendingOutcomes(documents, "NotConfigured", options.Missing), 0, false,
                null, "NotConfigured", options.Missing, null);

        var url = $"{options.ApiBaseUrl.TrimEnd('/')}{SubmissionsPath}";
        var raw = await SendWithRetryAsync(options, HttpMethod.Post, url, BuildSubmissionBody(documents),
            validation.ContentType, cancellationToken).ConfigureAwait(false);

        var result = ParseSubmit(raw, documents);
        _logger.LogInformation(
            "ETA submit for {Count} document(s) finished: HTTP {Status}, submission {SubmissionUuid}, attempts {Attempts}, statuses {Statuses}",
            documents.Count, raw.Status, result.SubmissionUuid ?? "-", raw.Attempts,
            string.Join(",", result.Documents.Select(d => $"{d.InternalId}:{d.Status.ToStorage()}")));
        return result;
    }

    // ===== استعلام حالة مستند =====

    public async Task<EtaDocumentStatusResult> GetDocumentStatusAsync(string documentUuid,
        CancellationToken cancellationToken = default)
    {
        var options = await _optionsProvider.GetAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(documentUuid))
            return new EtaDocumentStatusResult(0, EtaDocumentStatus.Pending, null, null, null, null,
                Array.Empty<EtaValidationError>(), "BadArgument", "UUID المستند مطلوب", null);

        if (!options.IsConfigured)
            return new EtaDocumentStatusResult(0, EtaDocumentStatus.Pending, null, null, documentUuid, null,
                Array.Empty<EtaValidationError>(), "NotConfigured", options.Missing, null);

        var url = $"{options.ApiBaseUrl.TrimEnd('/')}/api/v1.0/documents/{Uri.EscapeDataString(documentUuid)}/details";
        var raw = await SendWithRetryAsync(options, HttpMethod.Get, url, null, null, cancellationToken)
            .ConfigureAwait(false);

        var result = ParseDocumentStatus(raw, documentUuid);
        _logger.LogInformation("ETA document {DocumentUuid} status: HTTP {Status}, {EtaStatus}",
            documentUuid, raw.Status, result.RawStatus ?? "-");
        return result;
    }

    // ===== استعلام حالة إرسال كامل =====

    public async Task<EtaSubmissionStatusResult> GetSubmissionStatusAsync(string submissionUuid,
        CancellationToken cancellationToken = default)
    {
        var options = await _optionsProvider.GetAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(submissionUuid))
            return new EtaSubmissionStatusResult(0, null, null, 0, Array.Empty<EtaDocumentOutcome>(), "BadArgument",
                "UUID الإرسال مطلوب", null);

        if (!options.IsConfigured)
            return new EtaSubmissionStatusResult(0, submissionUuid, null, 0, Array.Empty<EtaDocumentOutcome>(),
                "NotConfigured", options.Missing, null);

        var url =
            $"{options.ApiBaseUrl.TrimEnd('/')}{SubmissionsPath}/{Uri.EscapeDataString(submissionUuid)}";
        var raw = await SendWithRetryAsync(options, HttpMethod.Get, url, null, null, cancellationToken)
            .ConfigureAwait(false);

        return ParseSubmissionStatus(raw, submissionUuid);
    }

    // ===== التحقق من المستندات (مش بناء للـpayload) =====

    private static (string? Error, string? ContentType) ValidatePayloads(IReadOnlyList<EtaDocumentPayload> documents)
    {
        if (documents.Count == 0) return ("مفيش مستندات للإرسال", null);

        foreach (var document in documents)
        {
            if (string.IsNullOrWhiteSpace(document.InternalId)) return ("مستند من غير رقم داخلي", null);
            if (string.IsNullOrWhiteSpace(document.Json)) return ($"المستند {document.InternalId} فاضي", null);
            try
            {
                using var parsed = JsonDocument.Parse(document.Json);
                if (parsed.RootElement.ValueKind != JsonValueKind.Object)
                    return ($"المستند {document.InternalId} مش JSON object", null);
            }
            catch (JsonException)
            {
                return ($"المستند {document.InternalId} مش JSON صالح", null);
            }
        }

        var contentType = documents[0].ContentType;
        // كل مستندات الإرسال الواحد لازم تكون نفس الصيغة (شرط ETA في توثيق الإرسال).
        if (documents.Any(d => !string.Equals(d.ContentType, contentType, StringComparison.OrdinalIgnoreCase)))
            return ("كل مستندات الإرسال الواحد لازم تكون نفس الصيغة (JSON أو XML)", null);

        return (null, contentType);
    }

    /// <summary>بيلف المستندات في {"documents":[...]} من غير ما يقرا أو يعيد تسلسل محتواها.</summary>
    private static string BuildSubmissionBody(IReadOnlyList<EtaDocumentPayload> documents)
    {
        var builder = new StringBuilder("{\"documents\":[");
        for (var index = 0; index < documents.Count; index++)
        {
            if (index > 0) builder.Append(',');
            builder.Append(documents[index].Json.Trim());
        }

        builder.Append("]}");
        return builder.ToString();
    }

    // ===== المحاولات والمهلة =====

    private async Task<RawResponse> SendWithRetryAsync(EtaApiOptions options, HttpMethod method, string url,
        string? body, string? contentType, CancellationToken cancellationToken)
    {
        var attempts = 0;
        var forceRefresh = false;
        var maxAttempts = Math.Max(1, options.MaxAttempts);

        while (true)
        {
            attempts++;
            cancellationToken.ThrowIfCancellationRequested();

            var token = await _tokens.GetAccessTokenAsync(options, forceRefresh, cancellationToken)
                .ConfigureAwait(false);
            forceRefresh = false;
            if (!token.Ok)
            {
                if (attempts < maxAttempts && IsRetryableAuthFailure(token.ErrorCode))
                {
                    await DelayAsync(options, attempts, null, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return new RawResponse(0, string.Empty, null, null, attempts, token.ErrorCode, token.ErrorMessage);
            }

            int status;
            string responseBody;
            string? correlationId = null;
            int? retryAfter = null;
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            // عربي في رسائل الخطأ اللي بتترجع للمستخدم.
            request.Headers.AcceptLanguage.ParseAdd("ar");
            if (body is not null)
                request.Content = new StringContent(body, Encoding.UTF8,
                    contentType ?? "application/json");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.RequestTimeout);

            try
            {
                using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
                status = (int)response.StatusCode;
                responseBody = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                correlationId = ReadHeader(response, "correlationId");
                retryAfter = ReadRetryAfter(response);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("ETA call {Method} {Url} timed out after {Timeout} (attempt {Attempt})", method,
                    url, options.RequestTimeout, attempts);
                if (attempts < maxAttempts)
                {
                    await DelayAsync(options, attempts, null, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return new RawResponse(0, string.Empty, null, null, attempts, "Timeout",
                    "ETA ما ردّتش في الوقت المحدد");
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning("ETA call {Method} {Url} failed: {Reason} (attempt {Attempt})", method, url,
                    ex.Message, attempts);
                if (attempts < maxAttempts)
                {
                    await DelayAsync(options, attempts, null, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return new RawResponse(0, string.Empty, null, null, attempts, "NetworkError",
                    $"مشكلة شبكة مع ETA: {ex.Message}");
            }

            if (status is >= 200 and < 300)
                return new RawResponse(status, responseBody, correlationId, retryAfter, attempts, null, null);

            // 401 = التوكن انتهى أو باظ: نجيب واحد جديد ونحاول تاني (مرة واحدة كافية).
            if (status == (int)HttpStatusCode.Unauthorized && attempts < maxAttempts)
            {
                _tokens.Invalidate(options);
                forceRefresh = true;
                _logger.LogInformation("ETA returned 401, refreshing access token (attempt {Attempt})", attempts);
                continue;
            }

            if (IsRetryableStatus(status) && attempts < maxAttempts)
            {
                _logger.LogInformation("ETA returned {Status} for {Url}, retrying (attempt {Attempt})", status, url,
                    attempts);
                await DelayAsync(options, attempts, retryAfter, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var (code, message) = ParseError(responseBody);
            return new RawResponse(status, responseBody, correlationId, retryAfter, attempts, code, message);
        }
    }

    private static bool IsRetryableStatus(int status) =>
        status is 408 or 429 or 500 or 502 or 503 or 504;

    private static bool IsRetryableAuthFailure(string? errorCode) =>
        errorCode is "NetworkError" or "Timeout";

    /// <summary>تراجع أسّي: base × 2^(المحاولة-1) بسقف، مع احترام Retry-After لو ETA بعتته.</summary>
    private static async Task DelayAsync(EtaApiOptions options, int attempt, int? retryAfterSeconds,
        CancellationToken cancellationToken)
    {
        TimeSpan delay;
        if (retryAfterSeconds is { } seconds && seconds >= 0)
        {
            delay = TimeSpan.FromSeconds(Math.Min(seconds, 120));
        }
        else
        {
            var factor = Math.Pow(2, Math.Max(0, attempt - 1));
            var ticks = (long)(options.BaseRetryDelay.Ticks * factor);
            delay = TimeSpan.FromTicks(Math.Min(ticks, options.MaxRetryDelay.Ticks));
            // تشتيت بسيط عشان كل الأنظمة ما تعملش retry في نفس اللحظة (مش على تأخيرات الاختبار القصيرة).
            if (delay >= TimeSpan.FromSeconds(1)) delay += TimeSpan.FromMilliseconds(Random.Shared.Next(0, 250));
        }

        if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
    }

    private static string? ReadHeader(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static int? ReadRetryAfter(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Retry-After", out var values)) return null;
        var raw = values.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)) return seconds;
        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
                out var when))
        {
            var delta = when - DateTimeOffset.UtcNow;
            return delta > TimeSpan.Zero ? (int)Math.Ceiling(delta.TotalSeconds) : 0;
        }

        return null;
    }

    // ===== قراءة الاستجابات =====

    private static EtaSubmitResult ParseSubmit(RawResponse raw, IReadOnlyList<EtaDocumentPayload> documents)
    {
        if (raw.Transport)
            return new EtaSubmitResult(0, null, PendingOutcomes(documents, raw.ErrorCode, raw.ErrorMessage),
                raw.Attempts, raw.ErrorCode is "NetworkError" or "Timeout", null, raw.ErrorCode, raw.ErrorMessage,
                raw.CorrelationId);

        if (!raw.Ok)
        {
            var retryable = IsRetryableStatus(raw.Status);
            return new EtaSubmitResult(raw.Status, null, PendingOutcomes(documents, raw.ErrorCode, raw.ErrorMessage),
                raw.Attempts, retryable, raw.RetryAfterSeconds, raw.ErrorCode,
                raw.ErrorMessage ?? $"ETA ردّت بكود {raw.Status}", raw.CorrelationId);
        }

        string? submissionUuid = null;
        var outcomes = new List<EtaDocumentOutcome>(documents.Count);
        try
        {
            using var document = JsonDocument.Parse(raw.Body);
            var root = document.RootElement;
            submissionUuid = TryString(root, "submissionUUID") ?? TryString(root, "submissionUuid");

            var accepted = new Dictionary<string, (string? Uuid, string? LongId)>(StringComparer.Ordinal);
            if (root.TryGetProperty("acceptedDocuments", out var acceptedElement) &&
                acceptedElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in acceptedElement.EnumerateArray())
                {
                    var internalId = TryString(item, "internalId");
                    if (string.IsNullOrWhiteSpace(internalId)) continue;
                    accepted[internalId!] = (TryString(item, "uuid"), TryString(item, "longId"));
                }
            }

            var rejected = new Dictionary<string, (string? Code, string? Message)>(StringComparer.Ordinal);
            if (root.TryGetProperty("rejectedDocuments", out var rejectedElement) &&
                rejectedElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in rejectedElement.EnumerateArray())
                {
                    var internalId = TryString(item, "internalId");
                    if (string.IsNullOrWhiteSpace(internalId)) continue;
                    var (code, message) = item.TryGetProperty("error", out var error)
                        ? ParseErrorElement(error)
                        : (null, null);
                    rejected[internalId!] = (code, message);
                }
            }

            foreach (var payload in documents)
            {
                if (accepted.TryGetValue(payload.InternalId, out var ok))
                {
                    outcomes.Add(new EtaDocumentOutcome(payload.InternalId, EtaDocumentStatus.Submitted, ok.Uuid,
                        ok.LongId, null, null));
                }
                else if (rejected.TryGetValue(payload.InternalId, out var bad))
                {
                    // رفض وقت الإرسال = فشل تحقق/هيكل، مش رفض من المستلم.
                    outcomes.Add(new EtaDocumentOutcome(payload.InternalId, EtaDocumentStatus.Invalid, null, null,
                        bad.Code, bad.Message));
                }
                else
                {
                    outcomes.Add(new EtaDocumentOutcome(payload.InternalId, EtaDocumentStatus.Pending, null, null,
                        "NoDocumentInResponse", "ETA ما رجعتش نتيجة للمستند ده في الاستجابة"));
                }
            }
        }
        catch (JsonException)
        {
            return new EtaSubmitResult(raw.Status, submissionUuid,
                PendingOutcomes(documents, "BadResponse", "رد ETA مش JSON صالح"), raw.Attempts, false, null,
                "BadResponse", "رد ETA مش JSON صالح", raw.CorrelationId);
        }

        return new EtaSubmitResult(raw.Status, submissionUuid, outcomes, raw.Attempts, false, null, null, null,
            raw.CorrelationId);
    }

    private static EtaDocumentStatusResult ParseDocumentStatus(RawResponse raw, string documentUuid)
    {
        if (!raw.Ok)
        {
            var (code, message) = raw.Transport
                ? (raw.ErrorCode, raw.ErrorMessage)
                : ParseError(raw.Body);
            return new EtaDocumentStatusResult(raw.Status, EtaDocumentStatus.Pending, null, null, documentUuid, null,
                Array.Empty<EtaValidationError>(), code ?? raw.ErrorCode,
                message ?? raw.ErrorMessage ?? $"ETA ردّت بكود {raw.Status}", raw.CorrelationId);
        }

        try
        {
            using var document = JsonDocument.Parse(raw.Body);
            var root = document.RootElement;
            var rawStatus = TryString(root, "status");
            var errors = new List<EtaValidationError>();

            if (root.TryGetProperty("validationResults", out var validation))
            {
                if (validation.TryGetProperty("validationSteps", out var steps) &&
                    steps.ValueKind == JsonValueKind.Array)
                {
                    foreach (var step in steps.EnumerateArray())
                    {
                        if (!step.TryGetProperty("error", out var error)) continue;
                        CollectErrors(error, errors, TryString(step, "name"));
                    }
                }
            }

            return new EtaDocumentStatusResult(raw.Status, MapStatus(rawStatus), rawStatus,
                TryString(root, "submissionUUID") ?? TryString(root, "submissionUuid"), documentUuid,
                TryString(root, "longId"), errors, null, null, raw.CorrelationId);
        }
        catch (JsonException)
        {
            return new EtaDocumentStatusResult(raw.Status, EtaDocumentStatus.Pending, null, null, documentUuid, null,
                Array.Empty<EtaValidationError>(), "BadResponse", "رد ETA مش JSON صالح", raw.CorrelationId);
        }
    }

    private static EtaSubmissionStatusResult ParseSubmissionStatus(RawResponse raw, string submissionUuid)
    {
        if (!raw.Ok)
        {
            var (code, message) = raw.Transport ? (raw.ErrorCode, raw.ErrorMessage) : ParseError(raw.Body);
            return new EtaSubmissionStatusResult(raw.Status, submissionUuid, null, 0,
                Array.Empty<EtaDocumentOutcome>(), code ?? raw.ErrorCode,
                message ?? raw.ErrorMessage ?? $"ETA ردّت بكود {raw.Status}", raw.CorrelationId);
        }

        try
        {
            using var document = JsonDocument.Parse(raw.Body);
            var root = document.RootElement;
            var outcomes = new List<EtaDocumentOutcome>();
            if (root.TryGetProperty("documentSummary", out var summary) &&
                summary.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in summary.EnumerateArray())
                {
                    var rawStatus = TryString(item, "status");
                    outcomes.Add(new EtaDocumentOutcome(
                        TryString(item, "internalId") ?? string.Empty,
                        MapStatus(rawStatus), TryString(item, "uuid"), TryString(item, "longId"), null, rawStatus));
                }
            }

            var count = root.TryGetProperty("documentCount", out var countElement) &&
                        countElement.TryGetInt32(out var parsed)
                ? parsed
                : outcomes.Count;

            return new EtaSubmissionStatusResult(raw.Status,
                TryString(root, "uuid") ?? submissionUuid, TryString(root, "overallStatus"), count, outcomes, null,
                null, raw.CorrelationId);
        }
        catch (JsonException)
        {
            return new EtaSubmissionStatusResult(raw.Status, submissionUuid, null, 0,
                Array.Empty<EtaDocumentOutcome>(), "BadResponse", "رد ETA مش JSON صالح", raw.CorrelationId);
        }
    }

    /// <summary>خريطة حالات ETA إلى حالاتنا: valid=accepted، submitted=submitted، invalid، rejected/cancelled.</summary>
    internal static EtaDocumentStatus MapStatus(string? rawStatus) => rawStatus?.Trim().ToLowerInvariant() switch
    {
        "valid" => EtaDocumentStatus.Accepted,
        "submitted" => EtaDocumentStatus.Submitted,
        "invalid" => EtaDocumentStatus.Invalid,
        "rejected" => EtaDocumentStatus.Rejected,
        "cancelled" or "canceled" => EtaDocumentStatus.Rejected,
        _ => EtaDocumentStatus.Pending
    };

    private static List<EtaDocumentOutcome> PendingOutcomes(IReadOnlyList<EtaDocumentPayload> documents,
        string? code, string? message) =>
        documents.Select(d => new EtaDocumentOutcome(d.InternalId, EtaDocumentStatus.Pending, null, null, code,
            message)).ToList();

    private static void CollectErrors(JsonElement error, List<EtaValidationError> into, string? stepName)
    {
        if (error.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in error.EnumerateArray()) CollectErrors(item, into, stepName);
            return;
        }

        if (error.ValueKind != JsonValueKind.Object) return;
        var (code, message) = ParseErrorElement(error);
        var target = TryString(error, "target") ?? stepName;
        if (code is not null || message is not null) into.Add(new EtaValidationError(code, message, target));
        if (error.TryGetProperty("details", out var details)) CollectErrors(details, into, stepName);
    }

    /// <summary>شكل الخطأ القياسي {code,message,target} أو الغلاف {error:{...}} أو شكل الـthrottling {error,message,code}.</summary>
    private static (string? Code, string? Message) ParseErrorElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return (null, null);
        return (TryString(element, "code"), TryString(element, "message"));
    }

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
                    var nested = ParseErrorElement(error);
                    if (nested.Code is not null || nested.Message is not null) return nested;
                }

                var flatCode = error.ValueKind == JsonValueKind.String ? error.GetString() : null;
                var flatMessage = TryString(root, "message") ?? TryString(root, "error_description");
                return (flatCode, flatMessage);
            }

            return (TryString(root, "code"), TryString(root, "message") ?? TryString(root, "error_description"));
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string? TryString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
