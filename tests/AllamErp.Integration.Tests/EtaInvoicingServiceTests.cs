using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Eta;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الفاتورة الإلكترونية من الأول للآخر على قاعدة SQLite حقيقية: توليد المستند، التوقيع بشهادة،
/// الرفع لبيئة اختبار ETA (بسيرفر مزيّف بيرد بنفس شكل رد ETA الرسمي)، ومتابعة الحالة.
/// </summary>
public sealed class EtaInvoicingServiceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-eta-{Guid.NewGuid():N}.db");
    private readonly string _certificatePath = Path.Combine(Path.GetTempPath(), $"allam-eta-{Guid.NewGuid():N}.pfx");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public EtaInvoicingServiceTests()
    {
        EtaApiClient.ClearTokenCache();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "محمد علام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        CreateCertificateFile();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _path, _certificatePath })
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (IOException)
            {
                // ملف مؤقت
            }
        }
    }

    [Fact]
    public async Task Prepared_document_is_signed_and_saved_with_the_eta_shape()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        var service = Service(db, new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}")));
        await SaveSetupAsync(service);

        var result = await service.PrepareAsync(invoice.Id);

        result.Ok.Should().BeTrue(result.Message + " | " + string.Join(" · ", result.Problems));

        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Status.Should().Be(EtaDocumentStatus.Prepared);
        record.CanonicalHash.Should().HaveLength(64);
        record.TotalAmount.Should().Be(1311m);
        File.Exists(record.DocumentPath!).Should().BeTrue();

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(record.DocumentPath!));
        var root = json.RootElement;
        root.GetProperty("documentType").GetString().Should().Be("i");
        root.GetProperty("internalId").GetString().Should().Be(invoice.InvoiceNumber);
        root.GetProperty("issuer").GetProperty("id").GetString().Should().Be("123456789");
        root.GetProperty("totalAmount").GetDecimal().Should().Be(1311m);
        root.GetProperty("invoiceLines").GetArrayLength().Should().Be(3);

        var signature = root.GetProperty("signatures")[0];
        signature.GetProperty("type").GetString().Should().Be("I");
        Convert.FromBase64String(signature.GetProperty("value").GetString()!).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Submit_accepts_the_document_and_stores_the_eta_uuid()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);

        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/connect/token" => Json(HttpStatusCode.OK,
                """{"access_token":"token-1","token_type":"Bearer","expires_in":3600,"scope":"InvoicingAPI"}"""),
            "/api/v1.0/documentsubmissions/" => Json(HttpStatusCode.Accepted,
                """{"submissionUUID":"SUB-123","acceptedDocuments":[{"uuid":"UUID-ABC","longId":"LONG-1","internalId":"INV-E1"}],"rejectedDocuments":[]}"""),
            _ => Json(HttpStatusCode.NotFound, "{}")
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);

        var result = await service.SubmitAsync(invoice.Id);

        result.Ok.Should().BeTrue(result.Message);
        result.Status.Should().Be(EtaDocumentStatus.Submitted);

        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Uuid.Should().Be("UUID-ABC");
        record.SubmissionId.Should().Be("SUB-123");
        record.Attempts.Should().Be(1);
        record.SubmittedAt.Should().NotBeNull();

        var attempts = await db.EtaSubmissionAttempts.AsNoTracking().ToListAsync();
        attempts.Should().Contain(a => a.Kind == "submit" && a.HttpStatus == 202 && a.Ok);

        // الإرسال الفعلي لازم يكون فيه التوكن والحمولة بالتوقيع
        var submit = handler.Requests.Single(r => r.Path == "/api/v1.0/documentsubmissions/");
        submit.Authorization.Should().Be("Bearer token-1");
        submit.Body.Should().Contain("\"signatures\"");
        submit.Body.Should().Contain("\"documents\"");
    }

    [Fact]
    public async Task Refresh_reads_the_final_state_from_eta()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);

        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/connect/token" => Json(HttpStatusCode.OK, """{"access_token":"token-1","expires_in":3600}"""),
            "/api/v1.0/documentsubmissions/" => Json(HttpStatusCode.Accepted,
                """{"submissionUUID":"SUB-1","acceptedDocuments":[{"uuid":"UUID-ABC","longId":"LONG-1","internalId":"INV-E1"}]}"""),
            var path when path.StartsWith("/api/v1.0/documents/") => Json(HttpStatusCode.OK,
                """{"uuid":"UUID-ABC","status":"Valid","longId":"LONG-1","validationResults":{"status":"Valid","validationSteps":[]}}"""),
            _ => Json(HttpStatusCode.NotFound, "{}")
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);
        (await service.SubmitAsync(invoice.Id)).Ok.Should().BeTrue();

        var refreshed = await service.RefreshStatusAsync(invoice.Id);

        refreshed.Status.Should().Be(EtaDocumentStatus.Valid);
        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Status.Should().Be(EtaDocumentStatus.Valid);
        record.LongId.Should().Be("LONG-1");
        record.StatusCheckedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Invalid_document_keeps_the_eta_reasons()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);

        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/connect/token" => Json(HttpStatusCode.OK, """{"access_token":"token-1","expires_in":3600}"""),
            "/api/v1.0/documentsubmissions/" => Json(HttpStatusCode.Accepted,
                """{"submissionUUID":"SUB-1","acceptedDocuments":[{"uuid":"UUID-ABC","longId":"LONG-1","internalId":"INV-E1"}]}"""),
            var path when path.StartsWith("/api/v1.0/documents/") => Json(HttpStatusCode.OK,
                """{"uuid":"UUID-ABC","status":"Invalid","validationResults":{"status":"Invalid","validationSteps":[{"name":"Code Validator","status":"Invalid","error":{"code":"InvalidCode","message":"item code not found"}}]}}"""),
            _ => Json(HttpStatusCode.NotFound, "{}")
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);
        await service.SubmitAsync(invoice.Id);

        var refreshed = await service.RefreshStatusAsync(invoice.Id);

        refreshed.Ok.Should().BeFalse();
        refreshed.Status.Should().Be(EtaDocumentStatus.Invalid);
        refreshed.Message.Should().Contain("Code Validator");

        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Status.Should().Be(EtaDocumentStatus.Invalid);
        record.StatusDetail.Should().Contain("item code not found");
    }

    [Fact]
    public async Task Rejected_submission_is_logged_with_the_eta_error()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);

        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/connect/token" => Json(HttpStatusCode.OK, """{"access_token":"token-1","expires_in":3600}"""),
            "/api/v1.0/documentsubmissions/" => Json(HttpStatusCode.Accepted,
                """{"submissionUUID":"SUB-1","acceptedDocuments":[],"rejectedDocuments":[{"internalId":"INV-E1","error":{"code":"ValidationError","message":"issuer is not registered","details":[{"message":"RIN not found","target":"issuer.id"}]}}]}"""),
            _ => Json(HttpStatusCode.NotFound, "{}")
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);

        var result = await service.SubmitAsync(invoice.Id);

        result.Ok.Should().BeFalse();
        result.Message.Should().Contain("issuer is not registered");

        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Status.Should().Be(EtaDocumentStatus.Failed);
        record.LastError.Should().Contain("issuer is not registered");
    }

    [Fact]
    public async Task Submission_without_setup_returns_the_missing_pieces_and_never_calls_eta()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var service = Service(db, handler);

        var result = await service.SubmitAsync(invoice.Id);

        result.Ok.Should().BeFalse();
        result.Problems.Should().NotBeEmpty();
        handler.Requests.Should().BeEmpty();
        (await db.EtaDocuments.AsNoTracking().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task List_shows_every_invoice_with_its_eta_state()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        var service = Service(db, new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}")));

        var before = await service.ListAsync();
        before.Should().ContainSingle();
        before[0].Status.Should().BeEmpty();

        await SaveSetupAsync(service);
        await service.PrepareAsync(invoice.Id);

        var after = await service.ListAsync();
        after[0].Status.Should().Be(EtaDocumentStatus.Prepared);
        after[0].StatusLabel.Should().Be("جاهزة للإرسال");
    }

    // ===== نماذج ردود ETA الرسمية: إعادة الإرسال بعد 401، الحد الأقصى للطلبات، التكرار، وتبديل البيئة =====

    [Fact]
    public async Task Expired_token_is_refreshed_once_and_the_resend_succeeds()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        var tokenCalls = 0;
        var submitCalls = 0;

        var handler = new RecordingHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/connect/token")
            {
                tokenCalls++;
                return Json(HttpStatusCode.OK,
                    $$"""{"access_token":"token-{{tokenCalls}}","token_type":"Bearer","expires_in":3600,"scope":"InvoicingAPI"}""");
            }

            if (path == "/api/v1.0/documentsubmissions/")
            {
                submitCalls++;
                if (submitCalls == 1)
                    return Json(HttpStatusCode.Unauthorized,
                        """{"error":"invalid_token","error_description":"The access token is expired"}""");

                return Json(HttpStatusCode.Accepted,
                    """{"submissionUUID":"TZRKK8MFZCPSTW9XCYWBMKME10","acceptedDocuments":[{"uuid":"TZRKK8MFZCPSTW9XCYWBMKME11","longId":"TZRKK8MFZCPSTW9XCYWBMKME10ABC1231602681697","internalId":"INV-E1"}],"rejectedDocuments":[]}""");
            }

            return Json(HttpStatusCode.NotFound, "{}");
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);

        var result = await service.SubmitAsync(invoice.Id);

        result.Ok.Should().BeTrue(result.Message);
        submitCalls.Should().Be(2, "التوكن المنتهي بيتجدد مرة واحدة والمستند بيترفع تاني بنفس الملف");
        tokenCalls.Should().Be(2);

        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Status.Should().Be(EtaDocumentStatus.Submitted);
        record.Uuid.Should().Be("TZRKK8MFZCPSTW9XCYWBMKME11");
        record.SubmissionId.Should().Be("TZRKK8MFZCPSTW9XCYWBMKME10");
        record.Attempts.Should().Be(2);
        (await db.EtaSubmissionAttempts.AsNoTracking().CountAsync(a => a.Kind == "submit")).Should().Be(2);
    }

    [Fact]
    public async Task Rate_limit_says_how_long_eta_asked_us_to_wait()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);

        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/connect/token" => Json(HttpStatusCode.OK, """{"access_token":"token-1","expires_in":3600}"""),
            "/api/v1.0/documentsubmissions/" => Throttled(),
            _ => Json(HttpStatusCode.NotFound, "{}")
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);

        var result = await service.SubmitAsync(invoice.Id);

        result.Ok.Should().BeFalse();
        result.Message.Should().Contain("ثانية", "رسالة الانتظار لازم تقول المدة اللي ETA طلبتها");
        result.Message.Should().Contain("30");

        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Status.Should().Be(EtaDocumentStatus.Failed);
        record.LastError.Should().NotBeNull();
    }

    [Fact]
    public async Task Duplicate_submission_is_explained_instead_of_a_raw_error()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);

        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/connect/token" => Json(HttpStatusCode.OK, """{"access_token":"token-1","expires_in":3600}"""),
            "/api/v1.0/documentsubmissions/" => Json((HttpStatusCode)422,
                """{"error":{"code":"DuplicateSubmission","message":"Document already submitted"}}"""),
            _ => Json(HttpStatusCode.NotFound, "{}")
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);

        var result = await service.SubmitAsync(invoice.Id);

        result.Ok.Should().BeFalse();
        result.Message.Should().Contain("نفس المستند اترفع");
        (await db.EtaDocuments.AsNoTracking().SingleAsync()).Status.Should().Be(EtaDocumentStatus.Failed);
    }

    [Fact]
    public async Task Accepted_document_with_a_different_internal_id_is_flagged()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);

        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/connect/token" => Json(HttpStatusCode.OK, """{"access_token":"token-1","expires_in":3600}"""),
            "/api/v1.0/documentsubmissions/" => Json(HttpStatusCode.Accepted,
                """{"submissionUUID":"SUB-1","acceptedDocuments":[{"uuid":"UUID-ABC","longId":"LONG-1","internalId":"INV-OTHER"}],"rejectedDocuments":[]}"""),
            _ => Json(HttpStatusCode.NotFound, "{}")
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);

        var result = await service.SubmitAsync(invoice.Id);

        result.Ok.Should().BeTrue();
        result.Message.Should().Contain("INV-OTHER");
        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Uuid.Should().Be("UUID-ABC");
        record.StatusDetail.Should().Contain("INV-OTHER");
    }

    [Fact]
    public async Task Document_signed_on_preprod_is_refused_after_switching_to_production()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var service = Service(db, handler);
        await SaveSetupAsync(service);

        (await service.PrepareAsync(invoice.Id)).Ok.Should().BeTrue();

        await SaveSetupAsync(service, environment: EtaEnvironments.Production);
        var submit = await service.SubmitAsync(invoice.Id);

        submit.Ok.Should().BeFalse();
        submit.Message.Should().Contain("الإنتاج");
        handler.Requests.Should().BeEmpty("المستند الموقّع على بيئة تانية مش بيترفع على غيرها");
    }

    [Fact]
    public async Task Refreshing_a_status_without_credentials_explains_it_and_never_calls_eta()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/connect/token" => Json(HttpStatusCode.OK, """{"access_token":"token-1","expires_in":3600}"""),
            "/api/v1.0/documentsubmissions/" => Json(HttpStatusCode.Accepted,
                """{"submissionUUID":"SUB-1","acceptedDocuments":[{"uuid":"UUID-ABC","longId":"LONG-1","internalId":"INV-E1"}]}"""),
            _ => Json(HttpStatusCode.NotFound, "{}")
        });

        var service = Service(db, handler);
        await SaveSetupAsync(service);
        (await service.SubmitAsync(invoice.Id)).Ok.Should().BeTrue();
        var callsBefore = handler.Requests.Count;

        await SaveSetupAsync(service, withCredentials: false);
        var refreshed = await service.RefreshStatusAsync(invoice.Id);

        refreshed.Ok.Should().BeFalse();
        refreshed.Message.Should().Contain("بيانات الدخول");
        handler.Requests.Count.Should().Be(callsBefore, "من غير بيانات دخول مفيش نداء للضريبة أصلاً");
    }

    // ===== أدوات =====

    /// <summary>رد 429 رسمي من ETA ومعاه Retry-After بالثواني.</summary>
    private static HttpResponseMessage Throttled()
    {
        var response = Json((HttpStatusCode)429,
            """{"error":{"code":"TooManyRequests","message":"Rate limit is exceeded"}}""");
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
        return response;
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    [Fact]
    public async Task An_unset_national_id_threshold_lets_the_invoice_through_and_records_that_the_check_did_not_run()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        // العميل من غير رقم ضريبي ولا قومي — الحالة اللي الفحص بيتكلم عنها.
        var customer = await db.Customers.SingleAsync(c => c.Id == invoice.CustomerId);
        customer.TaxRegNo = null;
        customer.CommRegNo = null;
        await db.SaveChangesAsync();

        var service = Service(db, new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}")));
        await SaveSetupAsync(service);
        // نفس الإعداد بس من غير الحد: الحالة الافتراضية في أي تركيب جديد.
        await service.SaveSetupAsync((await service.LoadSetupAsync()) with { NationalIdThreshold = null });

        var built = await service.BuildDocumentAsync(invoice.Id);

        built.Should().NotBeNull();
        built!.Outcome.Ok.Should().BeTrue("البيع مايتقفلش بسبب حد مش متسجل");
        built.Outcome.Warnings.Should().Contain(w => w.Contains("من غير فحص"),
            "المستخدم لازم يقرا إن الفحص ماعملش، مش إن الفحص عدّى");

        var audit = await db.AuditLogs.AsNoTracking()
            .Where(a => a.Reason == "national_id_threshold_not_configured").ToListAsync();
        audit.Should().HaveCount(1, "الفحص اللي ماعملش بيتسجل مرة، مش يعدّي في صمت");
        audit[0].Action.Should().Be("eta.document.national_id_threshold_unconfigured");
        audit[0].EntityId.Should().Be(invoice.Id.ToString());
        audit[0].NewValueJson.Should().Contain(invoice.InvoiceNumber);
    }

    [Fact]
    public async Task Prepare_without_a_certificate_saves_a_draft_and_submit_is_refused()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        var service = Service(db, new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}")));
        await SaveSetupAsync(service, withCertificate: false);

        var prepared = await service.PrepareAsync(invoice.Id);

        // المستند بيتولّد ويتحفظ مسودة من غير توقيع — الشغل ما بيقفش على الشهادة.
        prepared.Ok.Should().BeTrue(prepared.Message + " | " + string.Join(" · ", prepared.Problems));
        prepared.Status.Should().Be(EtaDocumentStatus.Draft);
        prepared.Problems.Should().Contain(p => p.Contains("eSeal"));

        var record = await db.EtaDocuments.AsNoTracking().SingleAsync();
        record.Status.Should().Be(EtaDocumentStatus.Draft);
        record.SignedAt.Should().BeNull();
        record.CanonicalHash.Should().HaveLength(64);
        record.TotalAmount.Should().Be(1311m);
        File.Exists(record.DocumentPath!).Should().BeTrue();

        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(record.DocumentPath!)))
        {
            json.RootElement.GetProperty("internalId").GetString().Should().Be(invoice.InvoiceNumber);
            json.RootElement.GetProperty("totalAmount").GetDecimal().Should().Be(1311m);
            json.RootElement.TryGetProperty("signatures", out _).Should().BeFalse(
                "المسودة بتتحفظ من غير توقيع لحد ما شهادة eSeal تتسجل");
        }

        // الرفع ممنوع وهو مسودة، والرسالة بتقول السبب.
        var submit = await service.SubmitAsync(invoice.Id);
        submit.Ok.Should().BeFalse();
        (submit.Message + " " + string.Join(" · ", submit.Problems)).Should().Contain("eSeal");
    }

    [Fact]
    public async Task Normal_invoice_without_vat_is_not_sent_to_eta()
    {
        var db = await SeedAsync();
        var invoice = await SeedInvoiceAsync(db);
        foreach (var line in db.InvoiceLines.Where(l => l.InvoiceId == invoice.Id))
        {
            line.VatRatePct = 0m;
            line.Vat = 0m;
        }

        invoice.VatAmount = 0m;
        invoice.Total = 1150m;
        invoice.Kind = InvoiceKinds.Normal;
        await db.SaveChangesAsync();

        var service = Service(db, new RecordingHandler(_ => Json(HttpStatusCode.OK, "{}")));
        await SaveSetupAsync(service);

        var result = await service.PrepareAsync(invoice.Id);

        result.Ok.Should().BeFalse();
        result.Message.Should().Contain("عادية");
        (await db.EtaDocuments.AsNoTracking().CountAsync()).Should().Be(0);
    }

    private EtaInvoicingService Service(AppDbContext db, HttpMessageHandler handler) =>
        new(db, _scope.ServiceProvider.GetRequiredService<IClock>(),
            _scope.ServiceProvider.GetRequiredService<ICurrentUser>(), new HttpClient(handler));

    private async Task<AppDbContext> SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        return db;
    }

    private static async Task<Invoice> SeedInvoiceAsync(AppDbContext db)
    {
        var customer = new Customer { Code = "ETA-1", Name = "شركة النور", TaxRegNo = "987654321", Address = "شارع الجيش" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-E1",
            CustomerId = customer.Id,
            InvoiceDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            Status = InvoiceStatus.Issued,
            Subtotal = 1100m,
            AdditionAmount = 50m,
            AdditionNote = "شحن",
            VatAmount = 161m,
            Total = 1311m
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        db.InvoiceLines.AddRange(
            new InvoiceLine
            {
                InvoiceId = invoice.Id, LineNo = 1, Description = "تيشيرت مطبوع", Qty = 10m, UnitPrice = 100m,
                Net = 1000m, VatRatePct = 14m, Vat = 140m, Total = 1140m
            },
            new InvoiceLine
            {
                InvoiceId = invoice.Id, LineNo = 2, Description = "فيلم سلك", Qty = 2m, UnitPrice = 50m,
                Net = 100m, VatRatePct = 14m, Vat = 14m, Total = 114m
            });
        await db.SaveChangesAsync();
        return invoice;
    }

    private async Task SaveSetupAsync(EtaInvoicingService service, bool withCertificate = true,
        string environment = EtaEnvironments.PreProduction, bool withCredentials = true) =>
        await service.SaveSetupAsync(EtaSetup.Empty with
        {
            Enabled = true,
            Environment = environment,
            ClientId = withCredentials ? "client" : null,
            ClientSecret = withCredentials ? "secret" : null,
            CertificatePath = withCertificate ? _certificatePath : null,
            CertificatePassword = withCertificate ? "pass" : null,
            Rin = "123456789",
            IssuerName = "مطبعة علام",
            ActivityCode = "1811",
            BranchId = "0",
            Governate = "الشرقية",
            City = "بلبيس",
            Street = "شارع الجمهورية",
            BuildingNumber = "12",
            DefaultItemType = "EGS",
            DefaultItemCode = "EG-0001",
            DefaultUnitType = "EA",
            NationalIdThreshold = 0m
        });

    private void CreateCertificateFile()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=ALLAM PRINTING 123456789, O=ALLAM, C=EG", rsa,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(1));
        File.WriteAllBytes(_certificatePath, certificate.Export(X509ContentType.Pfx, "pass"));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    /// <summary>سيرفر ETA مزيّف: بيرد بالشكل الرسمي ويسجّل كل طلب عشان نتأكد من الهيدرز والحمولة.</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

        public List<RecordedRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest(request.RequestUri!.AbsolutePath, request.Method.Method,
                request.Headers.Authorization?.ToString(), body));
            return _responder(request);
        }
    }

    private sealed record RecordedRequest(string Path, string Method, string? Authorization, string Body);
}
