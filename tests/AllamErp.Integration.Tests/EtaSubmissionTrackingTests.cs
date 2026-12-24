using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Integrations.Eta;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// حفظ حالة الفاتورة الإلكترونية: الـUUID والحالة ورسالة الخطأ وعدد المحاولات في جدول
/// EtaApiSubmissions، وتبديل البيئة من الإعدادات.
/// </summary>
public sealed class EtaSubmissionTrackingTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-eta-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public EtaSubmissionTrackingTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // ملف مؤقت
        }
    }

    private async Task<(EtaSubmissionService Service, StubEtaClient Client, AppDbContext Db)> BuildAsync(
        EtaApiOptions? options = null)
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var stub = new StubEtaClient();
        var service = new EtaSubmissionService(db, stub,
            new FixedEtaOptionsProvider(options ?? FixedEtaOptionsProvider.Preprod()),
            _scope.ServiceProvider.GetRequiredService<IClock>(),
            NullLogger<EtaSubmissionService>.Instance);
        return (service, stub, db);
    }

    private static EtaDocumentPayload Payload(string internalId = "INV-1") =>
        new(internalId, "{\"internalID\":\"" + internalId + "\",\"documentType\":\"I\"}");

    private static EtaSubmitResult Submitted(string internalId, string submissionUuid = "SUB-1",
        int attempts = 1) =>
        new(202, submissionUuid,
            new[] { new EtaDocumentOutcome(internalId, EtaDocumentStatus.Submitted, "DOC-1", "LONG-1", null, null) },
            attempts, false, null, null, null, "corr-1");

    [Fact]
    public async Task A_submitted_document_saves_the_eta_uuid_status_and_attempts()
    {
        var (service, client, db) = await BuildAsync();
        client.NextSubmit = Submitted("INV-1", attempts: 2);

        var result = await service.SubmitAsync(new[] { Payload() }, invoiceId: 42);

        result.Ok.Should().BeTrue();
        var row = await db.EtaApiSubmissions.SingleAsync();
        row.InternalId.Should().Be("INV-1");
        row.InvoiceId.Should().Be(42);
        row.Environment.Should().Be("preprod");
        row.Status.Should().Be("submitted");
        row.SubmissionUuid.Should().Be("SUB-1");
        row.DocumentUuid.Should().Be("DOC-1");
        row.LongId.Should().Be("LONG-1");
        row.Attempts.Should().Be(2);
        row.LastHttpStatusCode.Should().Be(202);
        row.SubmittedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task A_failed_submission_is_saved_as_pending_with_the_eta_error_and_the_next_try_adds_up()
    {
        var (service, client, db) = await BuildAsync();
        client.NextSubmit = new EtaSubmitResult(503, null, Array.Empty<EtaDocumentOutcome>(), 3, true, 30,
            "ServiceUnavailable", "temporary overload", "corr-2");

        await service.SubmitAsync(new[] { Payload() });

        var row = await db.EtaApiSubmissions.SingleAsync();
        row.Status.Should().Be("pending");
        row.ErrorCode.Should().Be("ServiceUnavailable");
        row.ErrorMessage.Should().Be("temporary overload");
        row.Attempts.Should().Be(3);
        row.LastHttpStatusCode.Should().Be(503);
        row.SubmittedAt.Should().BeNull();

        client.NextSubmit = Submitted("INV-1", attempts: 1);
        await service.SubmitAsync(new[] { Payload() });

        var same = await db.EtaApiSubmissions.SingleAsync();
        same.Attempts.Should().Be(4, "المحاولات بتتجمع على نفس السجل");
        same.Status.Should().Be("submitted");
        same.DocumentUuid.Should().Be("DOC-1");
    }

    [Fact]
    public async Task Refreshing_the_status_moves_submitted_to_accepted()
    {
        var (service, client, db) = await BuildAsync();
        client.NextSubmit = Submitted("INV-1");
        await service.SubmitAsync(new[] { Payload() });

        client.NextStatus = new EtaDocumentStatusResult(200, EtaDocumentStatus.Accepted, "valid", "SUB-1", "DOC-1",
            "LONG-1", Array.Empty<EtaValidationError>(), null, null, "corr-3");
        var status = await service.RefreshAsync("INV-1");

        status!.Status.Should().Be(EtaDocumentStatus.Accepted);
        var row = await db.EtaApiSubmissions.SingleAsync();
        row.Status.Should().Be("accepted");
        row.RawStatus.Should().Be("valid");
        row.LastCheckedAt.Should().NotBeNull();
        client.StatusCalls.Should().Be(1);
    }

    [Fact]
    public async Task Refreshing_an_invalid_document_keeps_the_validation_message()
    {
        var (service, client, db) = await BuildAsync();
        client.NextSubmit = Submitted("INV-1");
        await service.SubmitAsync(new[] { Payload() });

        client.NextStatus = new EtaDocumentStatusResult(200, EtaDocumentStatus.Invalid, "invalid", "SUB-1", "DOC-1",
            "LONG-1",
            new[] { new EtaValidationError("TaxAmountMismatch", "قيمة الضريبة غير مطابقة", "taxTotals[0]") },
            null, null, "corr-4");
        await service.RefreshAsync("INV-1");

        var row = await db.EtaApiSubmissions.SingleAsync();
        row.Status.Should().Be("invalid");
        row.RawStatus.Should().Be("invalid");
        row.ErrorMessage.Should().Contain("TaxAmountMismatch").And.Contain("قيمة الضريبة غير مطابقة");
    }

    [Fact]
    public async Task Refreshing_a_document_that_was_never_submitted_returns_null()
    {
        var (service, client, db) = await BuildAsync();

        var status = await service.RefreshAsync("INV-MISSING");

        status.Should().BeNull();
        client.StatusCalls.Should().Be(0);
        (await db.EtaApiSubmissions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Each_environment_keeps_its_own_row()
    {
        var (preprod, client, db) = await BuildAsync();
        client.NextSubmit = Submitted("INV-1", "SUB-PRE");
        await preprod.SubmitAsync(new[] { Payload() });

        var productionOptions = FixedEtaOptionsProvider.Preprod() with { Environment = "production" };
        var production = new EtaSubmissionService(db, client, new FixedEtaOptionsProvider(productionOptions),
            _scope.ServiceProvider.GetRequiredService<IClock>(), NullLogger<EtaSubmissionService>.Instance);
        client.NextSubmit = Submitted("INV-1", "SUB-PROD");
        await production.SubmitAsync(new[] { Payload() });

        var rows = await db.EtaApiSubmissions.OrderBy(x => x.Id).ToListAsync();
        rows.Should().HaveCount(2);
        rows[0].Environment.Should().Be("preprod");
        rows[0].SubmissionUuid.Should().Be("SUB-PRE");
        rows[1].Environment.Should().Be("production");
        rows[1].SubmissionUuid.Should().Be("SUB-PROD");
    }

    [Fact]
    public async Task Awaiting_result_lists_only_unfinished_documents_of_the_current_environment()
    {
        var (service, client, db) = await BuildAsync();
        client.NextSubmit = Submitted("INV-1");
        await service.SubmitAsync(new[] { Payload("INV-1") });

        client.NextStatus = new EtaDocumentStatusResult(200, EtaDocumentStatus.Accepted, "valid", "SUB-1", "DOC-1",
            "LONG-1", Array.Empty<EtaValidationError>(), null, null, null);
        await service.RefreshAsync("INV-1");

        client.NextSubmit = new EtaSubmitResult(202, "SUB-2",
            new[] { new EtaDocumentOutcome("INV-2", EtaDocumentStatus.Submitted, "DOC-2", "LONG-2", null, null) },
            1, false, null, null, null, null);
        await service.SubmitAsync(new[] { Payload("INV-2") });

        var awaiting = await service.AwaitingResultAsync();
        awaiting.Should().ContainSingle();
        awaiting[0].InternalId.Should().Be("INV-2");
        (await db.EtaApiSubmissions.CountAsync()).Should().Be(2);
    }
}
