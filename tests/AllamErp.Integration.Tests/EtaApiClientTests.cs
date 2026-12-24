using System.Net;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Integrations.Eta;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// عميل واجهة الفاتورة الإلكترونية المصرية (ETA) — إرسال واستعلام حالة، بمحاكاة ردود
/// الـAPI (مفيش أي اتصال حقيقي بـETA هنا).
/// المراجع: https://sdk.invoicing.eta.gov.eg/einvoicingapi/01-submit-documents/
/// https://sdk.invoicing.eta.gov.eg/einvoicingapi/11-get-document-details/
/// https://sdk.invoicing.eta.gov.eg/api/01-login-as-taxpayer-system/
/// </summary>
public sealed class EtaApiClientTests
{
    private static EtaDocumentPayload Payload(string internalId = "INV-1", string contentType = "application/json") =>
        new(internalId, "{\"internalID\":\"" + internalId + "\",\"documentType\":\"I\",\"totalAmount\":1140.00}")
        {
            ContentType = contentType
        };

    private static (EtaApiClient Client, FakeEtaHandler Handler) Build(EtaApiOptions? options = null,
        ILogger<EtaApiClient>? logger = null, ILogger<EtaAccessTokenProvider>? tokenLogger = null)
    {
        var handler = new FakeEtaHandler();
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var tokenProvider = new EtaAccessTokenProvider(http,
            tokenLogger ?? NullLogger<EtaAccessTokenProvider>.Instance);
        var client = new EtaApiClient(http, tokenProvider,
            new FixedEtaOptionsProvider(options ?? FixedEtaOptionsProvider.Preprod()),
            logger ?? NullLogger<EtaApiClient>.Instance);
        return (client, handler);
    }

    [Fact]
    public async Task Submit_sends_the_token_and_the_document_envelope_and_reads_eta_ids()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.Accepted,
            FakeEtaHandler.AcceptedJson("SUB-1", "INV-1", "DOC-1", "LONG-1"));

        var result = await client.SubmitAsync(new[] { Payload() });

        result.Ok.Should().BeTrue();
        result.HttpStatusCode.Should().Be(202);
        result.SubmissionUuid.Should().Be("SUB-1");
        result.Attempts.Should().Be(1);
        var document = result.Document("INV-1")!;
        document.Status.Should().Be(EtaDocumentStatus.Submitted);
        document.DocumentUuid.Should().Be("DOC-1");
        document.LongId.Should().Be("LONG-1");

        handler.Calls.Should().HaveCount(2);
        handler.Calls[0].Url.Should().Be("https://id.preprod.eta.gov.eg/connect/token");
        handler.Calls[0].Method.Should().Be("POST");
        handler.Calls[0].Authorization.Should().Be("Basic " +
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("client-1:secret-value")));
        handler.Calls[0].Body.Should().Contain("grant_type=client_credentials");

        handler.Calls[1].Url.Should().Be("https://api.preprod.invoicing.eta.gov.eg/api/v1.0/documentsubmissions");
        handler.Calls[1].Authorization.Should().Be("Bearer tok-1");
        handler.Calls[1].ContentType.Should().Be("application/json");
        handler.Calls[1].AcceptLanguage.Should().Contain("ar");
        handler.Calls[1].Body.Should().StartWith("{\"documents\":[{")
            .And.Contain("\"internalID\":\"INV-1\"");
    }

    [Fact]
    public async Task Production_environment_switches_both_hosts()
    {
        var options = FixedEtaOptionsProvider.Preprod() with { Environment = "production" };
        var (client, handler) = Build(options);
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-prod"));
        handler.Enqueue(HttpStatusCode.Accepted, FakeEtaHandler.AcceptedJson("SUB-9", "INV-1", "DOC-9", "LONG-9"));

        await client.SubmitAsync(new[] { Payload() });

        handler.Calls[0].Url.Should().Be("https://id.eta.gov.eg/connect/token");
        handler.Calls[1].Url.Should().Be("https://api.invoicing.eta.gov.eg/api/v1.0/documentsubmissions");
    }

    [Fact]
    public async Task Any_unknown_environment_falls_back_to_preproduction()
    {
        var options = FixedEtaOptionsProvider.Preprod() with { Environment = "staging" };
        var (client, handler) = Build(options);
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.Accepted, FakeEtaHandler.AcceptedJson("SUB-1", "INV-1", "DOC-1", "LONG-1"));

        await client.SubmitAsync(new[] { Payload() });

        handler.Calls[1].Url.Should().StartWith("https://api.preprod.invoicing.eta.gov.eg");
    }

    [Fact]
    public async Task A_document_rejected_at_submission_is_saved_as_invalid_with_eta_message()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.Accepted,
            FakeEtaHandler.RejectedJson("SUB-2", "INV-1", "InvalidTaxpayerActivityCode", "كود النشاط غير صحيح"));

        var result = await client.SubmitAsync(new[] { Payload() });

        var document = result.Document("INV-1")!;
        document.Status.Should().Be(EtaDocumentStatus.Invalid);
        document.ErrorCode.Should().Be("InvalidTaxpayerActivityCode");
        document.ErrorMessage.Should().Be("كود النشاط غير صحيح");
        result.Attempts.Should().Be(1, "رفض التحقق مش خطأ شبكة فمفيش إعادة محاولة");
    }

    [Fact]
    public async Task Throttling_429_is_retried_and_succeeds()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue((HttpStatusCode)429, "{\"error\":\"Too many requests\",\"code\":429}", r =>
            r.Headers.TryAddWithoutValidation("Retry-After", "0"));
        handler.Enqueue(HttpStatusCode.Accepted, FakeEtaHandler.AcceptedJson("SUB-3", "INV-1", "DOC-3", "LONG-3"));

        var result = await client.SubmitAsync(new[] { Payload() });

        result.Ok.Should().BeTrue();
        result.Attempts.Should().Be(2);
        handler.Calls.Count(c => c.Url.EndsWith("/documentsubmissions", StringComparison.Ordinal)).Should().Be(2);
    }

    [Fact]
    public async Task Server_errors_are_retried_then_reported_without_throwing()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        for (var i = 0; i < 3; i++)
            handler.Enqueue(HttpStatusCode.ServiceUnavailable,
                "{\"error\":\"Too many requests\",\"message\":\"temporary overload\",\"code\":503}");

        var result = await client.SubmitAsync(new[] { Payload() });

        result.Ok.Should().BeFalse();
        result.HttpStatusCode.Should().Be(503);
        result.Attempts.Should().Be(3, "MaxAttempts = 3");
        result.Retryable.Should().BeTrue();
        result.ErrorMessage.Should().Contain("temporary overload");
        result.Document("INV-1")!.Status.Should().Be(EtaDocumentStatus.Pending);
    }

    [Fact]
    public async Task A_bad_request_is_not_retried()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.BadRequest,
            "{\"error\":{\"code\":\"BadStructure\",\"message\":\"documents tag missing\"}}");

        var result = await client.SubmitAsync(new[] { Payload() });

        result.Attempts.Should().Be(1);
        result.Retryable.Should().BeFalse();
        result.ErrorCode.Should().Be("BadStructure");
        result.ErrorMessage.Should().Be("documents tag missing");
    }

    [Fact]
    public async Task Duplicate_submission_422_reports_retry_after_without_retrying()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue((HttpStatusCode)422,
            "{\"error\":{\"code\":\"DuplicateSubmission\",\"message\":\"duplicate\"}}",
            r => r.Headers.TryAddWithoutValidation("Retry-After", "30"));

        var result = await client.SubmitAsync(new[] { Payload() });

        result.Attempts.Should().Be(1);
        result.Retryable.Should().BeFalse();
        result.RetryAfterSeconds.Should().Be(30);
        result.ErrorCode.Should().Be("DuplicateSubmission");
    }

    [Fact]
    public async Task Unauthorized_refreshes_the_token_once_and_retries()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-old"));
        handler.Enqueue(HttpStatusCode.Unauthorized, "{\"error\":{\"code\":\"Unauthorized\"}}");
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-new"));
        handler.Enqueue(HttpStatusCode.Accepted, FakeEtaHandler.AcceptedJson("SUB-4", "INV-1", "DOC-4", "LONG-4"));

        var result = await client.SubmitAsync(new[] { Payload() });

        result.Ok.Should().BeTrue();
        result.Attempts.Should().Be(2);
        handler.Calls[2].Url.Should().Be("https://id.preprod.eta.gov.eg/connect/token");
        handler.Calls[3].Authorization.Should().Be("Bearer tok-new");
    }

    [Fact]
    public async Task The_token_is_reused_between_submissions()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.Accepted, FakeEtaHandler.AcceptedJson("SUB-5", "INV-1", "DOC-5", "LONG-5"));
        handler.Enqueue(HttpStatusCode.Accepted, FakeEtaHandler.AcceptedJson("SUB-6", "INV-2", "DOC-6", "LONG-6"));

        await client.SubmitAsync(new[] { Payload("INV-1") });
        await client.SubmitAsync(new[] { Payload("INV-2") });

        handler.Calls.Count(c => c.Url.EndsWith("/connect/token", StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public async Task A_transport_failure_is_retried()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.EnqueueThrow(new HttpRequestException("connection reset"));
        handler.Enqueue(HttpStatusCode.Accepted, FakeEtaHandler.AcceptedJson("SUB-7", "INV-1", "DOC-7", "LONG-7"));

        var result = await client.SubmitAsync(new[] { Payload() });

        result.Ok.Should().BeTrue();
        result.Attempts.Should().Be(2);
    }

    [Fact]
    public async Task Document_status_maps_valid_to_accepted()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.OK,
            "{\"submissionUUID\":\"SUB-1\",\"status\":\"valid\",\"longId\":\"LONG-1\"," +
            "\"validationResults\":{\"status\":\"Valid\",\"validationSteps\":[]}}");

        var result = await client.GetDocumentStatusAsync("DOC-1");

        result.Ok.Should().BeTrue();
        result.Status.Should().Be(EtaDocumentStatus.Accepted);
        result.RawStatus.Should().Be("valid");
        result.LongId.Should().Be("LONG-1");
        handler.Calls[1].Url.Should().Be("https://api.preprod.invoicing.eta.gov.eg/api/v1.0/documents/DOC-1/details");
        handler.Calls[1].Method.Should().Be("GET");
    }

    [Fact]
    public async Task Document_status_keeps_the_validation_errors_of_an_invalid_document()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.OK,
            "{\"status\":\"invalid\",\"validationResults\":{\"status\":\"Invalid\",\"validationSteps\":[" +
            "{\"name\":\"TaxTotal\",\"status\":\"Invalid\",\"error\":{\"code\":\"TaxAmountMismatch\"," +
            "\"message\":\"قيمة الضريبة غير مطابقة\",\"target\":\"taxTotals[0]\"}}]}}");

        var result = await client.GetDocumentStatusAsync("DOC-2");

        result.Status.Should().Be(EtaDocumentStatus.Invalid);
        result.ValidationErrors.Should().ContainSingle();
        result.ValidationSummary.Should().Contain("TaxAmountMismatch").And.Contain("قيمة الضريبة غير مطابقة");
    }

    [Fact]
    public async Task A_cancelled_document_is_reported_as_rejected_and_keeps_the_raw_status()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.OK, "{\"status\":\"cancelled\"}");

        var result = await client.GetDocumentStatusAsync("DOC-3");

        result.Status.Should().Be(EtaDocumentStatus.Rejected);
        result.RawStatus.Should().Be("cancelled");
    }

    [Fact]
    public async Task Submission_status_reads_the_overall_and_per_document_status()
    {
        var (client, handler) = Build();
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.OK,
            "{\"uuid\":\"SUB-8\",\"documentCount\":2,\"overallStatus\":\"partially valid\",\"documentSummary\":[" +
            "{\"uuid\":\"D1\",\"internalId\":\"INV-1\",\"status\":\"valid\"}," +
            "{\"uuid\":\"D2\",\"internalId\":\"INV-2\",\"status\":\"invalid\"}]}");

        var result = await client.GetSubmissionStatusAsync("SUB-8");

        result.OverallStatus.Should().Be("partially valid");
        result.DocumentCount.Should().Be(2);
        result.Documents.Should().HaveCount(2);
        result.Documents[0].Status.Should().Be(EtaDocumentStatus.Accepted);
        result.Documents[1].Status.Should().Be(EtaDocumentStatus.Invalid);
    }

    [Fact]
    public async Task A_disabled_integration_never_touches_the_network()
    {
        var options = FixedEtaOptionsProvider.Preprod() with { Enabled = false };
        var (client, handler) = Build(options);

        var result = await client.SubmitAsync(new[] { Payload() });

        handler.Calls.Should().BeEmpty();
        result.Ok.Should().BeFalse();
        result.ErrorCode.Should().Be("NotConfigured");
        result.ErrorMessage.Should().Contain("مش مفعّلة");
        result.Document("INV-1")!.Status.Should().Be(EtaDocumentStatus.Pending);
    }

    [Fact]
    public async Task A_missing_client_secret_is_reported_as_not_configured()
    {
        var options = FixedEtaOptionsProvider.Preprod() with { ClientSecret = null };
        var (client, handler) = Build(options);

        var result = await client.SubmitAsync(new[] { Payload() });

        handler.Calls.Should().BeEmpty();
        result.ErrorMessage.Should().Contain("Client Secret");
    }

    [Fact]
    public async Task Mixed_document_formats_are_refused_before_any_call()
    {
        var (client, handler) = Build();

        var result = await client.SubmitAsync(new[]
        {
            Payload("INV-1"), Payload("INV-2", "application/xml")
        });

        handler.Calls.Should().BeEmpty();
        result.ErrorCode.Should().Be("InvalidPayload");
        result.ErrorMessage.Should().Contain("نفس الصيغة");
    }

    [Fact]
    public async Task A_payload_that_is_not_json_is_refused_before_any_call()
    {
        var (client, handler) = Build();

        var result = await client.SubmitAsync(new[] { new EtaDocumentPayload("INV-1", "<Invoice>") });

        handler.Calls.Should().BeEmpty();
        result.ErrorCode.Should().Be("InvalidPayload");
    }

    [Fact]
    public async Task Secrets_and_tokens_never_reach_the_log()
    {
        var clientLogger = new CollectingLogger<EtaApiClient>();
        var tokenLogger = new CollectingLogger<EtaAccessTokenProvider>();
        var (client, handler) = Build(logger: clientLogger, tokenLogger: tokenLogger);
        handler.Enqueue(HttpStatusCode.OK, FakeEtaHandler.TokenJson("tok-1"));
        handler.Enqueue(HttpStatusCode.Accepted, FakeEtaHandler.AcceptedJson("SUB-1", "INV-1", "DOC-1", "LONG-1"));
        handler.Enqueue(HttpStatusCode.ServiceUnavailable, "{\"error\":\"down\"}");
        handler.Enqueue(HttpStatusCode.ServiceUnavailable, "{\"error\":\"down\"}");
        handler.Enqueue(HttpStatusCode.ServiceUnavailable, "{\"error\":\"down\"}");

        await client.SubmitAsync(new[] { Payload() });
        await client.SubmitAsync(new[] { Payload("INV-2") });

        var all = string.Join("\n", clientLogger.Messages.Concat(tokenLogger.Messages));
        all.Should().NotBeEmpty();
        all.Should().NotContain("secret-value");
        all.Should().NotContain("tok-1");
        all.Should().NotContain("Basic ");
    }
}
