using System.Net;
using System.Text;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Integrations.Eta;
using Microsoft.Extensions.Logging;

namespace AllamErp.Integration.Tests;

/// <summary>سجل نداء واحد اتراح لسيرفر ETA المزيّف.</summary>
internal sealed record FakeCall(string Method, string Url, string? Body, string? Authorization, string? ContentType,
    string? AcceptLanguage);

/// <summary>بديل HttpMessageHandler: بيرجع ردود جاهزة بالترتيب وبيسجّل كل نداء — بدون أي اتصال حقيقي.</summary>
internal sealed class FakeEtaHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _responses = new();

    public List<FakeCall> Calls { get; } = new();

    public FakeEtaHandler Enqueue(HttpStatusCode status, string body,
        Action<HttpResponseMessage>? configure = null) =>
        Enqueue(() =>
        {
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            configure?.Invoke(response);
            return response;
        });

    public FakeEtaHandler Enqueue(Func<HttpResponseMessage> factory)
    {
        _responses.Enqueue(factory);
        return this;
    }

    public FakeEtaHandler EnqueueThrow(Exception exception) =>
        Enqueue(() => throw exception);

    public static string TokenJson(string token, int expiresIn = 3600) =>
        $"{{\"access_token\":\"{token}\",\"token_type\":\"Bearer\",\"expires_in\":{expiresIn}}}";

    public static string AcceptedJson(string submissionUuid, string internalId, string documentUuid,
        string longId) =>
        "{\"submissionUUID\":\"" + submissionUuid + "\",\"acceptedDocuments\":[{\"uuid\":\"" + documentUuid +
        "\",\"longId\":\"" + longId + "\",\"internalId\":\"" + internalId + "\"}],\"rejectedDocuments\":[]}";

    public static string RejectedJson(string submissionUuid, string internalId, string code, string message) =>
        "{\"submissionUUID\":\"" + submissionUuid + "\",\"acceptedDocuments\":[],\"rejectedDocuments\":[{" +
        "\"internalId\":\"" + internalId + "\",\"error\":{\"code\":\"" + code + "\",\"message\":\"" + message +
        "\",\"target\":\"documents[0]\"}}]}";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var body = request.Content is null
            ? null
            : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        Calls.Add(new FakeCall(request.Method.Method, request.RequestUri?.ToString() ?? string.Empty, body,
            request.Headers.Authorization?.ToString(),
            request.Content?.Headers.ContentType?.MediaType,
            string.Join(",", request.Headers.AcceptLanguage.Select(l => l.ToString()))));

        if (_responses.Count == 0)
            throw new InvalidOperationException($"نداء مش متوقع: {request.Method} {request.RequestUri}");

        return _responses.Dequeue()();
    }
}

/// <summary>إعدادات ثابتة للاختبار — من غير قاعدة بيانات.</summary>
internal sealed class FixedEtaOptionsProvider : IEtaApiOptionsProvider
{
    private readonly EtaApiOptions _options;

    public FixedEtaOptionsProvider(EtaApiOptions options) => _options = options;

    public Task<EtaApiOptions> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_options);

    public static EtaApiOptions Preprod() => new()
    {
        Enabled = true,
        Environment = "preprod",
        ClientId = "client-1",
        ClientSecret = "secret-value",
        RequestTimeout = TimeSpan.FromSeconds(5),
        MaxAttempts = 3,
        BaseRetryDelay = TimeSpan.FromMilliseconds(1),
        MaxRetryDelay = TimeSpan.FromMilliseconds(5)
    };
}

/// <summary>عميل ETA مزيّف بيرجع نتائج جاهزة — لاختبارات حفظ الحالة.</summary>
internal sealed class StubEtaClient : IEtaApiClient
{
    public EtaSubmitResult NextSubmit { get; set; } =
        new(202, "SUB-1", Array.Empty<EtaDocumentOutcome>(), 1, false, null, null, null, null);

    public EtaDocumentStatusResult NextStatus { get; set; } =
        new(200, EtaDocumentStatus.Accepted, "valid", "SUB-1", "DOC-1", "LONG-1",
            Array.Empty<EtaValidationError>(), null, null, null);

    public int SubmitCalls { get; private set; }
    public int StatusCalls { get; private set; }

    public Task<EtaSubmitResult> SubmitAsync(IReadOnlyList<EtaDocumentPayload> documents,
        CancellationToken cancellationToken = default)
    {
        SubmitCalls++;
        return Task.FromResult(NextSubmit);
    }

    public Task<EtaDocumentStatusResult> GetDocumentStatusAsync(string documentUuid,
        CancellationToken cancellationToken = default)
    {
        StatusCalls++;
        return Task.FromResult(NextStatus);
    }

    public Task<EtaSubmissionStatusResult> GetSubmissionStatusAsync(string submissionUuid,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new EtaSubmissionStatusResult(200, submissionUuid, "valid", 1,
            Array.Empty<EtaDocumentOutcome>(), null, null, null));
}

/// <summary>لوج بيحتفظ بالنص عشان نتأكد إن مفيش أسرار بتتكتب.</summary>
internal sealed class CollectingLogger<T> : ILogger<T>
{
    public List<string> Messages { get; } = new();

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => EmptyScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Messages.Add(formatter(state, exception));

    private sealed class EmptyScope : IDisposable
    {
        public static readonly EmptyScope Instance = new();

        public void Dispose()
        {
        }
    }
}
