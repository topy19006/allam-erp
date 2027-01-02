using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Eta;

/// <summary>نتيجة أي عملية على مستند: نجحت ولا لأ، والحالة اللي وصلها، ورسالة عربية للعرض.</summary>
public sealed record EtaOperationResult(bool Ok, string Status, string Message, IReadOnlyList<string> Problems,
    IReadOnlyList<string> Warnings)
{
    public static EtaOperationResult Fail(string status, string message, IReadOnlyList<string>? problems = null,
        IReadOnlyList<string>? warnings = null) =>
        new(false, status, message, problems ?? Array.Empty<string>(), warnings ?? Array.Empty<string>());

    public static EtaOperationResult Success(string status, string message, IReadOnlyList<string>? warnings = null) =>
        new(true, status, message, Array.Empty<string>(), warnings ?? Array.Empty<string>());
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
            .Where(d => ids.Contains(d.InvoiceId) && d.DocumentType == "i")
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

        // حد الرقم القومي مش متسجل ⇒ المستند بيطلع (البيع مايتقفلش)، بس الفحص **ماعملش**.
        // من غير السطر ده «مفيش فحص» بيمشي كأنه «مفيش مشكلة»، والفرق بينهم هو اللي بيمنع
        // مستند يتقبل عند الإرسال من غير ما حد يعرف إن حد الرقم القومي مش متسجل أصلًا.
        if (outcome.Warnings.Any(w => w.Contains("من غير فحص")))
        {
            _db.AuditLogs.Add(new AuditLog
            {
                UserId = _user.UserId,
                Action = "eta.document.national_id_threshold_unconfigured",
                EntityName = nameof(Invoice),
                EntityId = input.Invoice.Id.ToString(),
                NewValueJson = $"invoice={input.Invoice.InvoiceNumber};total={input.Invoice.Total:0.##}",
                Reason = "national_id_threshold_not_configured",
                At = _clock.UtcNow,
                MachineName = Environment.MachineName
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        var json = outcome.Document is null ? string.Empty : EtaJson.Serialize(outcome.Document, indented: true);
        return new EtaBuiltDocument(outcome, json, setup.IssuerName, input.Invoice.InvoiceNumber);
    }

    /// <summary>
    /// بيبني المستند ويوقّعه ويحفظه (من غير رفع). بيستخدمه اللي عايز يراجع المستند قبل الإرسال،
    /// وبيرجّع أسباب المنع بالعربي لو فيه حاجة ناقصة.
    ///
    /// شهادة eSeal لو مسجلة، المستند بيتوقّع ويتحفظ «جاهز للإرسال». لو مش مسجلة، المستند بيتحفظ
    /// **مسودة** بنفس الشكل وبدون توقيع، والحالة بتقول إنها محتاجة الشهادة — الشغل ما بيقفش
    /// والرفع بيفضل ممنوع لحد ما الشهادة تتسجل ويتوقّع المستند تاني.
    /// </summary>
    public async Task<EtaOperationResult> PrepareAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);
        var input = await LoadInputAsync(invoiceId, setup, cancellationToken);
        if (input is null) return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "الفاتورة غير موجودة.");

        if (!InvoiceKinds.EtaEligible(input.Invoice, input.Lines))
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed,
                $"الفاتورة {input.Invoice.InvoiceNumber} عادية (من غير ضريبة قيمة مضافة) — الفاتورة الإلكترونية للفواتير الضريبية بس.",
                new[] { "حدّد نسبة الضريبة على البنود من إعدادات الضريبة، أو اطبعها كفاتورة عادية من غير إرسال." });

        var outcome = _builder.Build(input);
        if (!outcome.Ok || outcome.Document is null)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "المستند مش جاهز — الأسباب تحت.", outcome.Problems,
                outcome.Warnings);

        var document = outcome.Document;
        var canonical = EtaCanonicalizer.Canonicalize(EtaJson.Serialize(document));
        var hash = EtaCanonicalizer.HashHex(canonical);

        string? signature;
        string? certificateProblem;
        signature = SignDocument(setup, canonical, out certificateProblem);

        if (signature is not null)
            document.Signatures = new List<EtaSignature> { new() { Type = "I", Value = signature } };

        var status = signature is null ? EtaDocumentStatus.Draft : EtaDocumentStatus.Prepared;
        var documentJson = EtaJson.Serialize(document);

        var record = await _db.EtaDocuments
            .Where(d => d.InvoiceId == invoiceId && d.DocumentType == "i")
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
        await File.WriteAllTextAsync(path, documentJson, new System.Text.UTF8Encoding(false), cancellationToken);

        record.InternalId = input.Invoice.InvoiceNumber;
        record.Environment = setup.Environment;
        record.Status = status;
        record.StatusDetail = certificateProblem;
        record.LastError = null;
        record.TotalAmount = document.TotalAmount;
        record.CanonicalHash = hash;
        record.DocumentPath = path;
        record.IssuedAt = document.DateTimeIssued is null
            ? _clock.UtcNow
            : DateTime.Parse(document.DateTimeIssued, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
        record.SignedAt = signature is null ? null : _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        if (signature is null)
            return new EtaOperationResult(true, EtaDocumentStatus.Draft,
                $"المستند اتولّد مسودة ({hash[..8]}) — {document.InvoiceLines.Count} بند بإجمالي {document.TotalAmount:0.##}. " +
                "محتاج شهادة eSeal قبل الإرسال.",
                new[] { certificateProblem ?? "شهادة eSeal مش مسجلة." }, outcome.Warnings);

        return EtaOperationResult.Success(EtaDocumentStatus.Prepared,
            $"المستند اتولّد واتوقّع ({hash[..8]}) — {document.InvoiceLines.Count} بند بإجمالي {document.TotalAmount:0.##}.",
            outcome.Warnings);
    }
    /// <summary>
    /// إشعار دائن عند الضريبة: نوع المستند "c" ومربوط بالفاتورة الأصلية بـUUID.
    /// ETA مش بيقبل إشعار من غير مرجع للفاتورة، فلو الفاتورة نفسها ما اترفعتش بعد الإشعار بيقف
    /// برسالة واضحة بدل ما يتبعت ناقص.
    /// </summary>
    public async Task<EtaOperationResult> PrepareCreditNoteAsync(int creditNoteId,
        CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);

        var note = await _db.CreditNotes.AsNoTracking().Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == creditNoteId, cancellationToken);
        if (note is null) return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "الإشعار الدائن غير موجود.");

        var invoice = await _db.Invoices.AsNoTracking().Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == note.InvoiceId, cancellationToken);
        if (invoice is null) return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "الفاتورة الأصلية غير موجودة.");

        var original = await _db.EtaDocuments.AsNoTracking()
            .Where(d => d.InvoiceId == invoice.Id && d.DocumentType == "i")
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);
        if (original?.Uuid is null)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed,
                $"الفاتورة {invoice.InvoiceNumber} ما اترفعتش للضريبة بعد — الإشعار الدائن لازم يشير لها. ارفع الفاتورة الأول.",
                new[] { "الإشعار الدائن بيتبعت بعد قبول الفاتورة الأصلية عند ETA." });

        // فاحص المستند المرجعي عند ETA بيرفض الإشعار لو الفاتورة الأصلية لسه تحت الفحص أو مرفوضة.
        if (original.Status != EtaDocumentStatus.Valid)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed,
                $"الفاتورة {invoice.InvoiceNumber} حالتها عند الضريبة «{EtaDocumentStatus.Label(original.Status)}» — " +
                "الإشعار الدائن بيتقبل بعد ما الفاتورة الأصلية تبقى سليمة. حدّث الحالة الأول.",
                new[] { "الإشعار الدائن بيشير لمستند سليم ومقبول، مش لمستند تحت الفحص." });

        // الإشعار بيخفّض مبلغ الفاتورة الأصلية: مجموعه مينفعش يعدّي إجماليها.
        var noteRate = CurrencyCodes.IsBase(invoice.CurrencyCode) || invoice.FxRate <= 0m ? 1m : invoice.FxRate;
        var noteTotalEgp = Math.Round(note.Total * noteRate, 5, MidpointRounding.AwayFromZero);
        if (noteTotalEgp > original.TotalAmount + 0.01m)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed,
                $"إجمالي الإشعار {note.Total:0.##} أكبر من إجمالي الفاتورة الأصلية {original.TotalAmount:0.##} — " +
                "ETA بترفض إشعار أكبر من المستند اللي بيعدّله.",
                new[] { "الإشعار الدائن بيقلّل مبلغ الفاتورة، مش بيزوّده." });

        // مستند الإشعار بيتبني من سطور الإشعار نفسه، والإجماليات من الإشعار مش من الفاتورة.
        var rate = note.Subtotal > 0m ? RoundingPolicy.Percent(note.VatAmount * 100m / note.Subtotal) : 0m;
        var carrier = new Invoice
        {
            Id = invoice.Id,
            InvoiceNumber = note.NoteNumber,
            CustomerId = invoice.CustomerId,
            InvoiceDate = note.IssueDate,
            Status = invoice.Status,
            Kind = invoice.Kind,
            CurrencyCode = invoice.CurrencyCode,
            FxRate = invoice.FxRate,
            Subtotal = note.Subtotal,
            VatAmount = note.VatAmount,
            Total = note.Total
        };

        var lines = new List<InvoiceLine>();
        var lineNo = 1;
        foreach (var line in note.Lines.OrderBy(l => l.Id))
        {
            var net = RoundingPolicy.Cash(rate > 0m ? line.Amount / (1m + rate / 100m) : line.Amount);
            var vat = RoundingPolicy.Cash(line.Amount - net);
            lines.Add(new InvoiceLine
            {
                LineNo = lineNo++,
                ItemId = line.ItemId,
                Description = line.Description,
                Qty = line.Qty > 0m ? line.Qty : 1m,
                UnitPrice = line.Qty > 0m ? RoundingPolicy.Cash(line.Amount / line.Qty) : line.Amount,
                Net = net,
                VatRatePct = rate,
                Vat = vat,
                Total = RoundingPolicy.Cash(net + vat)
            });
        }

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        var itemIds = lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i, cancellationToken);
        var codes = await _db.EtaItemCodes.AsNoTracking().Where(c => itemIds.Contains(c.ItemId))
            .ToDictionaryAsync(c => c.ItemId, c => c, cancellationToken);

        var input = new EtaBuildInput(carrier, customer, lines, items, codes, setup,
            DocumentType: "c", References: new List<string> { original.Uuid! });

        var outcome = _builder.Build(input);
        if (!outcome.Ok || outcome.Document is null)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "مستند الإشعار مش جاهز — الأسباب تحت.",
                outcome.Problems, outcome.Warnings);

        var document = outcome.Document;
        var canonical = EtaCanonicalizer.Canonicalize(EtaJson.Serialize(document));
        var hash = EtaCanonicalizer.HashHex(canonical);

        var signature = SignDocument(setup, canonical, out var certificateProblem);

        if (signature is not null)
            document.Signatures = new List<EtaSignature> { new() { Type = "I", Value = signature } };

        var status = signature is null ? EtaDocumentStatus.Draft : EtaDocumentStatus.Prepared;
        var documentJson = EtaJson.Serialize(document);
        var path = Path.Combine(DocumentFolder(setup.Environment),
            $"{SafeFileName(note.NoteNumber)}-c-{hash[..8]}.json");
        await File.WriteAllTextAsync(path, documentJson, new System.Text.UTF8Encoding(false),
            cancellationToken);

        var record = await LoadCreditNoteRecordAsync(note.Id, note.NoteNumber, cancellationToken);
        if (record is null)
        {
            record = new EtaDocumentRecord
            {
                InvoiceId = invoice.Id,
                CreditNoteId = note.Id,
                DocumentType = "c",
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _user.UserId
            };
            _db.EtaDocuments.Add(record);
        }

        record.InternalId = note.NoteNumber;
        record.Environment = setup.Environment;
        record.Status = status;
        record.StatusDetail = certificateProblem;
        record.LastError = null;
        record.TotalAmount = document.TotalAmount;
        record.CanonicalHash = hash;
        record.DocumentPath = path;
        record.IssuedAt = note.IssueDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        record.SignedAt = signature is null ? null : _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        return signature is null
            ? new EtaOperationResult(true, EtaDocumentStatus.Draft,
                $"إشعار دائن {note.NoteNumber} اتولّد مسودة ({hash[..8]}) — محتاج شهادة eSeal قبل الإرسال.",
                new[] { certificateProblem ?? "شهادة eSeal مش مسجلة." }, outcome.Warnings)
            : EtaOperationResult.Success(EtaDocumentStatus.Prepared,
                $"إشعار دائن {note.NoteNumber} اتولّد واتوقّع ({hash[..8]}) ومربوط بالفاتورة {invoice.InvoiceNumber}.",
                outcome.Warnings);
    }

    /// <summary>
    /// بيوقّع النسخة القانونية، وبيرفض التوقيع لو الشهادة مش صادرة لرقم التسجيل اللي في الإعدادات:
    /// ETA بتتحقق إن رقم التسجيل في شهادة الـeSeal هو نفسه رقم المُصدر، وتوقيع بشهادة تانية بيرجع
    /// مستند مرفوض بعد الرفع. المستند بيتحفظ مسودة بالسبب بدل ما يتبعت ويتترفض.
    /// </summary>
    private string? SignDocument(EtaSetup setup, string canonical, out string? problem)
    {
        problem = null;
        try
        {
            var certificate = EtaSigner.Load(setup.CertificatePath, setup.CertificatePassword, setup.CertificateThumbprint);
            var certificateRin = EtaSigner.FindTaxRegistration(certificate.Subject);
            if (certificateRin is not null && !string.Equals(certificateRin, setup.Rin.Trim(), StringComparison.Ordinal))
            {
                problem = $"الشهادة صادرة لرقم تسجيل ضريبي {certificateRin} والمُصدر في الإعدادات {setup.Rin.Trim()} — " +
                          "ETA بترفض توقيع شهادة مش بتاعة المُصدر، فالمستند محتاج شهادة بالرقم الصح.";
                return null;
            }

            return EtaSigner.Sign(canonical, certificate, _clock.UtcNow);
        }
        catch (EtaCertificateException ex)
        {
            problem = ex.Message;
            return null;
        }
    }

}


/// <summary>مستند مبني قبل التوقيع.</summary>
public sealed record EtaBuiltDocument(EtaBuildOutcome Outcome, string Json, string IssuerName, string InvoiceNumber);
