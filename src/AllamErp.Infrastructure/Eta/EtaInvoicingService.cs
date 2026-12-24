using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
// الحالة نص في الكيان وenum في الـAbstractions — بنستخدم نص الكيان هنا عشان AmbiguousReference.
using EtaDocumentStatus = AllamErp.Domain.Entities.EtaDocumentStatus;

namespace AllamErp.Infrastructure.Eta;

/// <summary>نتيجة أي عملية على مستند: نجحت ولا لأ، والحالة اللي وصلها، ورسالة عربية للعرض.</summary>
public sealed record EtaOperationResult(bool Ok, string Status, string Message, IReadOnlyList<string> Problems)
{
    public static EtaOperationResult Fail(string status, string message, IReadOnlyList<string>? problems = null) =>
        new(false, status, message, problems ?? Array.Empty<string>());

    public static EtaOperationResult Success(string status, string message) =>
        new(true, status, message, Array.Empty<string>());
}

/// <summary>صف في شاشة المتابعة: فاتورة + حالتها عند ETA.</summary>
public sealed record EtaInvoiceRow(int InvoiceId, string InvoiceNumber, string CustomerName, DateOnly InvoiceDate,
    decimal Total, string Status, string StatusLabel, string Tone, string? Uuid, string Environment,
    DateTime? SubmittedAt, string? LastError, bool HasDocument);

/// <summary>
/// الفاتورة الإلكترونية المصرية من الأول للآخر: بناء المستند، النسخة القانونية، التوقيع،
/// الرفع لبيئة الاختبار/الإنتاج، ومتابعة الحالة لحد ما الضريبة تقول سليمة أو مرفوضة.
/// كل محاولة بتتسجل بالكود والنص، ومسار المستند الموقّع بيتحفظ عشان إعادة الإرسال تبقى بنفس الملف.
/// </summary>
public sealed partial class EtaInvoicingService
{
    private readonly IEtaDbContext _db;
    private readonly EtaSettingsStore _settings;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;
    private readonly EtaApiClient _client;
    private readonly EtaDocumentBuilder _builder = new();

    public EtaInvoicingService(IEtaDbContext db, IClock clock, ICurrentUser user, HttpClient? http = null)
    {
        _db = db;
        _settings = new EtaSettingsStore(db);
        _clock = clock;
        _user = user;
        _client = new EtaApiClient(http);
    }

    /// <summary>مجلد المستندات الموقّعة — جنب مستندات المستخدم، ومقسّم على البيئة.</summary>
    public static string DocumentFolder(string environment)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
        var folder = Path.Combine(root, "AllamERP", "eta", EtaEnvironments.IsProduction(environment) ? "production" : "preprod");
        Directory.CreateDirectory(folder);
        return folder;
    }

    public Task<EtaSetup> LoadSetupAsync(CancellationToken cancellationToken = default) =>
        _settings.LoadAsync(cancellationToken);

    public Task SaveSetupAsync(EtaSetup setup, CancellationToken cancellationToken = default) =>
        _settings.SaveAsync(setup, cancellationToken);

    /// <summary>آخر ٣٠٠ فاتورة مرحّلة/معتمدة مع حالتها عند ETA (واللي لسه ما اتبعتش بتظهر كمان).</summary>
    public async Task<IReadOnlyList<EtaInvoiceRow>> ListAsync(int take = 300, CancellationToken cancellationToken = default)
    {
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted)
            .OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id)
            .Take(take)
            .Select(i => new { i.Id, i.InvoiceNumber, i.CustomerId, i.InvoiceDate, i.Total, i.Status })
            .ToListAsync(cancellationToken);

        var ids = invoices.Select(i => i.Id).ToList();
        var documents = await _db.EtaDocuments.AsNoTracking()
            .Where(d => ids.Contains(d.InvoiceId))
            .ToListAsync(cancellationToken);
        var byInvoice = documents.GroupBy(d => d.InvoiceId).ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.Id).First());

        var customerIds = invoices.Select(i => i.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        return invoices.Select(invoice =>
        {
            byInvoice.TryGetValue(invoice.Id, out var document);
            var status = document?.Status ?? string.Empty;
            return new EtaInvoiceRow(invoice.Id, invoice.InvoiceNumber,
                customers.TryGetValue(invoice.CustomerId, out var name) ? name : "—",
                invoice.InvoiceDate, invoice.Total, status, EtaDocumentStatus.Label(status),
                EtaDocumentStatus.Tone(status), document?.Uuid, document?.Environment ?? EtaEnvironments.PreProduction,
                document?.SubmittedAt, document?.LastError, document is not null);
        }).ToList();
    }

    /// <summary>سجل المحاولات لمستند فاتورة معيّنة — بيرجّع آخر ٥٠ محاولة.</summary>
    public async Task<IReadOnlyList<EtaSubmissionAttempt>> AttemptsAsync(int invoiceId,
        CancellationToken cancellationToken = default)
    {
        var document = await _db.EtaDocuments.AsNoTracking()
            .Where(d => d.InvoiceId == invoiceId).OrderByDescending(d => d.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null) return Array.Empty<EtaSubmissionAttempt>();

        return await _db.EtaSubmissionAttempts.AsNoTracking()
            .Where(a => a.EtaDocumentRecordId == document.Id)
            .OrderByDescending(a => a.Id).Take(50)
            .ToListAsync(cancellationToken);
    }

    /// <summary>بيانات الشهادة المسجلة — للعرض قبل الإرسال.</summary>
    public EtaCertificateInfo? DescribeCertificate(EtaSetup setup)
    {
        try
        {
            var certificate = EtaSigner.Load(setup.CertificatePath, setup.CertificatePassword, setup.CertificateThumbprint);
            return EtaSigner.Describe(certificate);
        }
        catch (EtaCertificateException)
        {
            return null;
        }
    }

    /// <summary>اختبار الاتصال: بيطلب توكن من بيئة ETA المختارة ويقول النتيجة.</summary>
    public async Task<EtaOperationResult> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);
        if (!setup.HasCredentials)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "بيانات الدخول (Client ID / Client Secret) ناقصة.");

        var token = await _client.GetTokenAsync(setup.Endpoints, setup.ClientId!, setup.ClientSecret!, force: true,
            cancellationToken);
        if (!token.Ok)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed, token.Message ?? "فشل تسجيل الدخول عند ETA.");

        return EtaOperationResult.Success(EtaDocumentStatus.Prepared,
            $"الاتصال شغال على {EtaEnvironments.Label(setup.Environment)} — التوكن صالح لحد {token.ExpiresAtUtc.ToLocalTime():HH:mm}.");
    }

    /// <summary>بيبني المستند بس (من غير توقيع) — للمراجعة أو التصدير.</summary>
    public async Task<EtaBuiltDocument?> BuildDocumentAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);
        var input = await LoadInputAsync(invoiceId, setup, cancellationToken);
        if (input is null) return null;

        var outcome = _builder.Build(input);
        var json = outcome.Document is null ? string.Empty : EtaJson.Serialize(outcome.Document, indented: true);
        return new EtaBuiltDocument(outcome, json, setup.IssuerName, input.Invoice.InvoiceNumber);
    }

    /// <summary>
    /// بيبني المستند ويوقّعه ويحفظه (من غير رفع). بيستخدمه اللي عايز يراجع المستند قبل الإرسال،
    /// وبيرجّع أسباب المنع بالعربي لو فيه حاجة ناقصة.
    /// </summary>
    public async Task<EtaOperationResult> PrepareAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);
        var input = await LoadInputAsync(invoiceId, setup, cancellationToken);
        if (input is null) return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "الفاتورة غير موجودة.");

        var outcome = _builder.Build(input);
        if (!outcome.Ok || outcome.Document is null)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "المستند مش جاهز — الأسباب تحت.", outcome.Problems);

        var document = outcome.Document;
        var unsignedJson = EtaJson.Serialize(document);
        var canonical = EtaCanonicalizer.Canonicalize(unsignedJson);
        var hash = EtaCanonicalizer.HashHex(canonical);

        string signature;
        try
        {
            var certificate = EtaSigner.Load(setup.CertificatePath, setup.CertificatePassword, setup.CertificateThumbprint);
            signature = EtaSigner.Sign(canonical, certificate, _clock.UtcNow);
        }
        catch (EtaCertificateException ex)
        {
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed, ex.Message, new[] { ex.Message });
        }

        document.Signatures = new List<EtaSignature> { new() { Type = "I", Value = signature } };
        var signedJson = EtaJson.Serialize(document);

        var record = await _db.EtaDocuments.Where(d => d.InvoiceId == invoiceId)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);
        if (record is null)
        {
            record = new EtaDocumentRecord
            {
                InvoiceId = invoiceId,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _user.UserId
            };
            _db.EtaDocuments.Add(record);
        }

        var path = Path.Combine(DocumentFolder(setup.Environment), $"{SafeFileName(input.Invoice.InvoiceNumber)}-{hash[..8]}.json");
        await File.WriteAllTextAsync(path, signedJson, new System.Text.UTF8Encoding(false), cancellationToken);

        record.InternalId = input.Invoice.InvoiceNumber;
        record.Environment = setup.Environment;
        record.Status = EtaDocumentStatus.Prepared;
        record.StatusDetail = null;
        record.LastError = null;
        record.TotalAmount = document.TotalAmount;
        record.CanonicalHash = hash;
        record.DocumentPath = path;
        record.IssuedAt = document.DateTimeIssued is null
            ? _clock.UtcNow
            : DateTime.Parse(document.DateTimeIssued, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
        record.SignedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        return EtaOperationResult.Success(EtaDocumentStatus.Prepared,
            $"المستند اتولّد واتوقّع ({EtaCanonicalizer.HashHex(canonical)[..8]}) — {document.InvoiceLines.Count} بند بإجمالي {document.TotalAmount:0.##}.");
    }
}

/// <summary>مستند مبني قبل التوقيع.</summary>
public sealed record EtaBuiltDocument(EtaBuildOutcome Outcome, string Json, string IssuerName, string InvoiceNumber);
