using System.Text.Json;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using AllamErp.Infrastructure.Persistence;

namespace AllamErp.Infrastructure.Eta;

/// <summary>الجزء الثاني من خدمة الفاتورة الإلكترونية: الرفع، متابعة الحالة، والتصدير.</summary>
public sealed partial class EtaInvoicingService
{
    /// <summary>
    /// بيرفع مستند الفاتورة. لو المستند مش متولّد بيتولّد الأول، ولو متولّد قبل كده بيتبعت نفس الملف
    /// الموقّع بالظبط (مهم: أي تغيير في الملف بعد التوقيع بيخلي التوقيع باطل).
    /// </summary>
    public async Task<EtaOperationResult> SubmitAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);
        if (!setup.CanSubmit)
        {
            var problems = setup.Problems;
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed,
                problems.Count > 0 ? problems[0] : "إعدادات ETA مش كاملة.", problems);
        }

        var record = await _db.EtaDocuments
            .Where(d => d.InvoiceId == invoiceId && d.DocumentType == "i")
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);

        if (record is not null && EtaDocumentStatus.IsFinal(record.Status))
            return EtaOperationResult.Success(record.Status,
                $"الفاتورة خلصت خلاص عند الضريبة ({EtaDocumentStatus.Label(record.Status)}) — مش محتاجة إرسال تاني.");

        // المستند المسودة اتحفظ من غير توقيع (شهادة eSeal كانت مش مسجلة) — لازم يتوقّع الأول،
        // وإلا هنرفع مستند من غير توقيع والضريبة هترفضه.
        if (record is not null && EtaDocumentStatus.NeedsSignature(record.Status))
        {
            var prepared = await PrepareAsync(invoiceId, cancellationToken);
            if (!prepared.Ok) return prepared;

            record = await _db.EtaDocuments
                .Where(d => d.InvoiceId == invoiceId && d.DocumentType == "i")
                .OrderByDescending(d => d.Id).FirstAsync(cancellationToken);
            if (EtaDocumentStatus.NeedsSignature(record.Status))
                return EtaOperationResult.Fail(EtaDocumentStatus.Draft,
                    "المستند لسه مسودة من غير توقيع — سجّل شهادة eSeal وأعد التوليد قبل الإرسال.",
                    new[] { record.StatusDetail ?? "شهادة eSeal مش مسجلة." });
        }

        // ١) مستند جاهز؟ لو لأ، بنولّده ونوقّعه دلوقتي.
        if (record is null || string.IsNullOrWhiteSpace(record.DocumentPath) || !File.Exists(record.DocumentPath))
        {
            var prepared = await PrepareAsync(invoiceId, cancellationToken);
            if (!prepared.Ok) return prepared;
            record = await _db.EtaDocuments
                .Where(d => d.InvoiceId == invoiceId && d.DocumentType == "i")
                .OrderByDescending(d => d.Id).FirstAsync(cancellationToken);
        }

        return await UploadRecordAsync(record!, setup, cancellationToken);
    }

    /// <summary>
    /// بيرفع مستند إشعار دائن بعد قبول الفاتورة الأصلية. المستند بيتولّد ويتوقّع لو لسه،
    /// وبعدها بيمشي على نفس مسار رفع الفاتورة بالظبط (توكن، محاولة، إعادة بعد 401، تحليل الرد).
    /// </summary>
    public async Task<EtaOperationResult> SubmitCreditNoteAsync(int creditNoteId,
        CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);
        if (!setup.CanSubmit)
        {
            var problems = setup.Problems;
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed,
                problems.Count > 0 ? problems[0] : "إعدادات ETA مش كاملة.", problems);
        }

        var note = await _db.CreditNotes.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == creditNoteId, cancellationToken);
        if (note is null) return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "الإشعار الدائن غير موجود.");

        var record = await LoadCreditNoteRecordAsync(creditNoteId, note.NoteNumber, cancellationToken);

        if (record is not null && EtaDocumentStatus.IsFinal(record.Status))
            return EtaOperationResult.Success(record.Status,
                $"الإشعار {note.NoteNumber} خلص عند الضريبة ({EtaDocumentStatus.Label(record.Status)}).");

        if (record is null || EtaDocumentStatus.NeedsSignature(record.Status) ||
            string.IsNullOrWhiteSpace(record.DocumentPath) || !File.Exists(record.DocumentPath))
        {
            var prepared = await PrepareCreditNoteAsync(creditNoteId, cancellationToken);
            if (!prepared.Ok) return prepared;

            record = await LoadCreditNoteRecordAsync(creditNoteId, note.NoteNumber, cancellationToken);
            if (record is null || EtaDocumentStatus.NeedsSignature(record.Status))
                return EtaOperationResult.Fail(EtaDocumentStatus.Draft,
                    "مستند الإشعار لسه مسودة من غير توقيع — سجّل شهادة eSeal قبل الإرسال.",
                    new[] { record?.StatusDetail ?? "شهادة eSeal مش مسجلة." });
        }

        return await UploadRecordAsync(record, setup, cancellationToken);
    }

    /// <summary>سجل مستند الإشعار: بالعمود الجديد لو متسجل، وإلا برقم الإشعار (توافق مع السجلات القديمة).</summary>
    private async Task<EtaDocumentRecord?> LoadCreditNoteRecordAsync(int creditNoteId, string noteNumber,
        CancellationToken cancellationToken)
    {
        var byColumn = await _db.EtaDocuments
            .Where(d => d.DocumentType == "c" && d.CreditNoteId == creditNoteId)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);
        if (byColumn is not null) return byColumn;

        return await _db.EtaDocuments
            .Where(d => d.DocumentType == "c" && d.InternalId == noteNumber)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>رفع مستند موقّع ومحفوظ على القرص — نفس المسار للفاتورة والإشعار.</summary>
    private async Task<EtaOperationResult> UploadRecordAsync(EtaDocumentRecord record, EtaSetup setup,
        CancellationToken cancellationToken)
    {
        if (record.Environment != setup.Environment)
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed,
                $"المستند ده اتوقّع على {EtaEnvironments.Label(record.Environment)} — مش هينفع يترفع على {EtaEnvironments.Label(setup.Environment)}. ولّد المستند تاني.");

        var payload = await File.ReadAllTextAsync(record.DocumentPath!, cancellationToken);
        // الحمولة بتتبني من نفس نص الملف الموقّع حرفيًا: أي إعادة تسلسل للكائن بعد التوقيع ممكن
        // تغيّر شكل الأرقام (1.10 تبقى 1.1) فيتغيّر الهاش والتوقيع يبقى باطل عند ETA.
        var envelope = SubmissionEnvelope(payload);

        // ٢) توكن (بيتجدد تلقائيًا لو انتهى).
        var token = await _client.GetTokenAsync(setup.Endpoints, setup.ClientId!, setup.ClientSecret!, false, cancellationToken);
        if (!token.Ok)
        {
            await LogAttemptAsync(record, "token", 0, false, token.Message, 0, cancellationToken);
            return await FailAsync(record, token.Message ?? "فشل تسجيل الدخول عند ETA.", cancellationToken);
        }

        // ٣) الرفع.
        var startedAt = _clock.UtcNow;
        var response = await _client.SubmitAsync(setup.Endpoints, token.AccessToken!, envelope, cancellationToken);
        record.Attempts++;
        await LogAttemptAsync(record, "submit", response.HttpStatus, response.Ok, response.Summary,
            (int)(_clock.UtcNow - startedAt).TotalMilliseconds, cancellationToken);

        if (response.HttpStatus == 401)
        {
            // التوكن ممكن يكون اتلغى من ناحية ETA — محاولة واحدة بتوكن جديد.
            var refreshed = await _client.GetTokenAsync(setup.Endpoints, setup.ClientId!, setup.ClientSecret!, true, cancellationToken);
            if (refreshed.Ok)
            {
                startedAt = _clock.UtcNow;
                response = await _client.SubmitAsync(setup.Endpoints, refreshed.AccessToken!, envelope, cancellationToken);
                // المحاولة التانية رفع فعلي كمان — بتتحسب عشان السجل يقول الحقيقة عن عدد المرات اللي المستند اترفع فيها.
                record.Attempts++;
                await LogAttemptAsync(record, "submit", response.HttpStatus, response.Ok, "إعادة بعد تجديد التوكن: " + response.Summary,
                    (int)(_clock.UtcNow - startedAt).TotalMilliseconds, cancellationToken);
            }
        }

        if (!response.Ok)
        {
            var reason = response.ErrorMessage ?? response.ErrorCode ?? $"HTTP {response.HttpStatus}";
            if (response.HttpStatus == 422 && string.Equals(response.ErrorCode, "DuplicateSubmission", StringComparison.OrdinalIgnoreCase))
                reason = "نفس المستند اترفع خلال آخر 10 دقايق — استنى شوية وبعدين حدّث الحالة بدل ما ترفع تاني. " +
                         EtaApiClient.DescribeRetry(response.RetryAfter);

            if (response.HttpStatus == 429) reason += " " + EtaApiClient.DescribeRetry(response.RetryAfter);
            return await FailAsync(record, reason.Trim(), cancellationToken);
        }

        return await ApplySubmissionResponseAsync(record, response.Body, cancellationToken);
    }


    /// <summary>بيرفع كل المستندات الجاهزة اللي لسه ما اترفعتش (دفعة واحدة فاتورة فاتورة).</summary>
    public async Task<EtaOperationResult> SubmitPendingAsync(int max = 25, CancellationToken cancellationToken = default)
    {
        var pending = await _db.EtaDocuments.AsNoTracking()
            .Where(d => d.DocumentType == "i"
                        && (d.Status == EtaDocumentStatus.Prepared || d.Status == EtaDocumentStatus.Failed))
            .OrderBy(d => d.Id).Take(max)
            .Select(d => d.InvoiceId)
            .ToListAsync(cancellationToken);

        if (pending.Count == 0)
            return EtaOperationResult.Success(EtaDocumentStatus.Prepared, "مفيش مستندات جاهزة للإرسال.");

        var sent = 0;
        var failed = 0;
        var firstError = string.Empty;

        foreach (var invoiceId in pending)
        {
            var result = await SubmitAsync(invoiceId, cancellationToken);
            if (result.Ok) sent++;
            else
            {
                failed++;
                if (firstError.Length == 0) firstError = result.Message;
            }
        }

        return new EtaOperationResult(failed == 0, failed == 0 ? EtaDocumentStatus.Submitted : EtaDocumentStatus.Failed,
            $"اترفع {sent} · فشل {failed}" + (firstError.Length > 0 ? $" — أول خطأ: {firstError}" : string.Empty),
            Array.Empty<string>(), Array.Empty<string>());
    }

    /// <summary>بيسأل ETA عن حالة المستند ويحدّث السجل (الحالة + أسباب الرفض لو فيه).</summary>
    public async Task<EtaOperationResult> RefreshStatusAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);
        var record = await _db.EtaDocuments
            .Where(d => d.InvoiceId == invoiceId && d.DocumentType == "i")
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);

        if (record is null)
            return EtaOperationResult.Fail(EtaDocumentStatus.Prepared, "الفاتورة دي ملهاش مستند عند الضريبة لسه.");

        if (string.IsNullOrWhiteSpace(record.Uuid))
            return EtaOperationResult.Fail(record.Status, "مفيش UUID — المستند لسه ماتقبلش عند ETA.");

        // من غير بيانات دخول النداء هيروح للضريبة ويرجع 401 ويقول «بيانات غلط» بدل السبب الحقيقي.
        if (!setup.HasCredentials)
            return EtaOperationResult.Fail(record.Status,
                "بيانات الدخول (Client ID / Client Secret) ناقصة — سجّلها من إعدادات التسجيل قبل متابعة الحالة.",
                new[] { "متابعة الحالة محتاجة توكن من بوابة ETA." });

        var token = await _client.GetTokenAsync(setup.Endpoints, setup.ClientId ?? string.Empty, setup.ClientSecret ?? string.Empty,
            false, cancellationToken);
        if (!token.Ok) return EtaOperationResult.Fail(record.Status, token.Message ?? "فشل تسجيل الدخول عند ETA.");

        var startedAt = _clock.UtcNow;
        var response = await _client.GetDocumentDetailsAsync(setup.Endpoints, token.AccessToken!, record.Uuid!, cancellationToken);
        await LogAttemptAsync(record, "details", response.HttpStatus, response.Ok, response.Summary,
            (int)(_clock.UtcNow - startedAt).TotalMilliseconds, cancellationToken);

        record.StatusCheckedAt = _clock.UtcNow;

        if (!response.Ok)
        {
            await _db.SaveChangesAsync(cancellationToken);
            return EtaOperationResult.Fail(record.Status,
                $"ETA مارجعتش تفاصيل المستند: {response.ErrorMessage ?? response.ErrorCode ?? response.HttpStatus.ToString()}");
        }

        var parsed = ParseDetails(response.Body);
        if (parsed is null)
        {
            await _db.SaveChangesAsync(cancellationToken);
            return EtaOperationResult.Fail(record.Status, "رد ETA مش مفهوم — راجع سجل المحاولات.");
        }

        record.Status = parsed.Status;
        record.StatusDetail = Truncate(parsed.Detail, 250);
        if (parsed.LongId is { Length: > 0 }) record.LongId = parsed.LongId;
        await _db.SaveChangesAsync(cancellationToken);

        var message = parsed.Status switch
        {
            EtaDocumentStatus.Valid => "الضريبة قالت سليمة — المستند مقبول نهائيًا.",
            EtaDocumentStatus.Invalid => "الضريبة رفضت المستند: " + (parsed.Detail ?? "من غير تفاصيل"),
            EtaDocumentStatus.Submitted => "المستند لسه تحت الفحص عند الضريبة.",
            EtaDocumentStatus.Rejected => "المستلم رفض الفاتورة: " + (parsed.Detail ?? string.Empty),
            EtaDocumentStatus.Cancelled => "الفاتورة ملغاة عند الضريبة.",
            _ => $"الحالة عند الضريبة: {parsed.Status}"
        };

        return new EtaOperationResult(parsed.Status is not (EtaDocumentStatus.Invalid or EtaDocumentStatus.Rejected),
            parsed.Status, message, Array.Empty<string>(), Array.Empty<string>());
    }

    /// <summary>بيصدّر المستند الموقّع لملف تختاره (أو لمجلد المستندات) — للمراجعة أو للأرشفة.</summary>
    public async Task<EtaOperationResult> ExportAsync(int invoiceId, string? targetPath = null,
        CancellationToken cancellationToken = default)
    {
        var record = await _db.EtaDocuments.AsNoTracking().Where(d => d.InvoiceId == invoiceId)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);

        if (record?.DocumentPath is null || !File.Exists(record.DocumentPath))
        {
            var prepared = await PrepareAsync(invoiceId, cancellationToken);
            if (!prepared.Ok) return prepared;
            record = await _db.EtaDocuments.AsNoTracking().Where(d => d.InvoiceId == invoiceId)
                .OrderByDescending(d => d.Id).FirstAsync(cancellationToken);
        }

        var path = string.IsNullOrWhiteSpace(targetPath) ? record!.DocumentPath! : targetPath!;
        if (!string.Equals(path, record!.DocumentPath, StringComparison.Ordinal))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.Copy(record.DocumentPath!, path, overwrite: true);
        }

        // ملف الرفع اليدوي: نفس شكل الحمولة اللي ETA بتستقبلها ({"documents":[...]})، عشان يقدر
        // يترفع من بوابة الضريبة لو بيانات الدخول أو الشهادة لسه مش متسجلة في البرنامج.
        var folder = Path.GetDirectoryName(path);
        var envelopePath = Path.Combine(string.IsNullOrWhiteSpace(folder) ? "." : folder,
            Path.GetFileNameWithoutExtension(path) + "-submission.json");
        var documentJson = await File.ReadAllTextAsync(path, cancellationToken);
        await File.WriteAllTextAsync(envelopePath, SubmissionEnvelope(documentJson),
            new System.Text.UTF8Encoding(false), cancellationToken);

        var signed = !string.Equals(record.Status, EtaDocumentStatus.Draft, StringComparison.OrdinalIgnoreCase);
        return EtaOperationResult.Success(record.Status,
            signed
                ? $"المستند الموقّع وملف الرفع اليدوي: {envelopePath}"
                : $"المستند اتحفظ مسودة من غير توقيع — ينفع للمراجعة ومالوش قيمة عند الضريبة قبل شهادة eSeal. الملف: {envelopePath}");
    }

    /// <summary>غلاف الإرسال: نفس شكل الحمولة اللي <c>POST /api/v1.0/documentsubmissions/</c> بتستقبله.</summary>
    internal static string SubmissionEnvelope(string documentJson) =>
        "{\"documents\":[" + documentJson.Trim() + "]}";

    /// <summary>
    /// نسخة الضريبة الرسمية (PDF) بالـUUID والـQR: ETA هي اللي بتولّدها بعد قبول المستند، والتوثيق بيقول
    /// إن الـQR اللي فيها بيوصل لصفحة المستند من غير تسجيل دخول، والـPDF بيتحط عليه علامة مائية حسب الحالة.
    /// https://sdk.invoicing.eta.gov.eg/einvoicingapi/10-get-document-printout/
    /// البرنامج ما بيعملش الـQR بنفسه: محتواه هو رابط ETA العام للمستند، ومعرفوش قبل ما ETA تقبل المستند.
    /// </summary>
    public async Task<EtaOperationResult> DownloadPrintoutAsync(int invoiceId,
        CancellationToken cancellationToken = default)
    {
        var setup = await LoadSetupAsync(cancellationToken);
        var record = await _db.EtaDocuments
            .Where(d => d.InvoiceId == invoiceId && d.DocumentType == "i")
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);

        if (record is null)
            return EtaOperationResult.Fail(EtaDocumentStatus.Prepared,
                "الفاتورة دي ملهاش مستند عند الضريبة لسه — ولّد المستند وارفعه الأول.");

        if (string.IsNullOrWhiteSpace(record.Uuid))
            return EtaOperationResult.Fail(record.Status,
                "مفيش UUID — نسخة الضريبة بتتطلب بعد ما ETA تقبل المستند وترجّع رقمه.");

        if (!setup.HasCredentials)
            return EtaOperationResult.Fail(record.Status,
                "بيانات الدخول (Client ID / Client Secret) ناقصة — تحميل نسخة الضريبة محتاج توكن من بوابة ETA.");

        var token = await _client.GetTokenAsync(setup.Endpoints, setup.ClientId ?? string.Empty,
            setup.ClientSecret ?? string.Empty, false, cancellationToken);
        if (!token.Ok)
            return EtaOperationResult.Fail(record.Status, token.Message ?? "فشل تسجيل الدخول عند ETA.");

        var startedAt = _clock.UtcNow;
        var response = await _client.GetPrintoutAsync(setup.Endpoints, token.AccessToken!, record.Uuid!, cancellationToken);
        await LogAttemptAsync(record, "printout", response.HttpStatus, response.Ok,
            response.Ok ? $"PDF {response.Content.Length} بايت" : response.ErrorMessage,
            (int)(_clock.UtcNow - startedAt).TotalMilliseconds, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        if (!response.Ok)
        {
            // 400 NotReady = المستند لسه بيتفحص؛ 404 = الحالة مش من الحالات اللي ليها نسخة.
            var reason = response.HttpStatus switch
            {
                400 => "ETA لسه بتفحص المستند — استنى وحدّث الحالة وبعدين اطلب النسخة.",
                404 => "ETA مش بتدي نسخة للمستند في حالته الحالية.",
                _ => response.ErrorMessage ?? response.ErrorCode ?? $"HTTP {response.HttpStatus}"
            };
            return EtaOperationResult.Fail(record.Status, reason);
        }

        var path = Path.Combine(DocumentFolder(setup.Environment),
            $"{SafeFileName(record.InternalId)}-{SafeFileName(record.Uuid!)}-eta.pdf");
        await File.WriteAllBytesAsync(path, response.Content, cancellationToken);

        return EtaOperationResult.Success(record.Status,
            $"نسخة الضريبة (فيها الـUUID والـQR) اتحفظت: {path}");
    }

    // ===== أكواد الأصناف عند ETA =====

    public async Task<IReadOnlyList<EtaItemCode>> LoadItemCodesAsync(CancellationToken cancellationToken = default) =>
        await _db.EtaItemCodes.AsNoTracking().OrderBy(c => c.ItemId).ToListAsync(cancellationToken);

    public async Task SaveItemCodeAsync(int itemId, string itemType, string itemCode, string unitType, string taxSubType,
        CancellationToken cancellationToken = default)
    {
        var row = await _db.EtaItemCodes.FirstOrDefaultAsync(c => c.ItemId == itemId, cancellationToken);
        if (row is null)
        {
            row = new EtaItemCode { ItemId = itemId };
            _db.EtaItemCodes.Add(row);
        }

        row.ItemType = string.IsNullOrWhiteSpace(itemType) ? "EGS" : itemType.Trim().ToUpperInvariant();
        row.ItemCode = (itemCode ?? string.Empty).Trim();
        row.UnitType = string.IsNullOrWhiteSpace(unitType) ? "EA" : unitType.Trim().ToUpperInvariant();
        row.TaxSubType = string.IsNullOrWhiteSpace(taxSubType) ? "V009" : taxSubType.Trim().ToUpperInvariant();
        row.UpdatedAt = _clock.UtcNow;
        row.UpdatedByUserId = _user.UserId;
        await _db.SaveChangesAsync(cancellationToken);
    }

    // ===== الداخل =====

    private async Task<EtaBuildInput?> LoadInputAsync(int invoiceId, EtaSetup setup, CancellationToken cancellationToken)
    {
        var invoice = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return null;

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        var lines = await _db.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == invoiceId)
            .OrderBy(l => l.LineNo).ToListAsync(cancellationToken);

        var itemIds = lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i, cancellationToken);
        var codes = await _db.EtaItemCodes.AsNoTracking().Where(c => itemIds.Contains(c.ItemId))
            .ToDictionaryAsync(c => c.ItemId, c => c, cancellationToken);

        return new EtaBuildInput(invoice, customer, lines, items, codes, setup);
    }

    /// <summary>تحليل رد الرفع: acceptedDocuments فيها الـUUID، و rejectedDocuments فيها سبب الرفض.</summary>
    private async Task<EtaOperationResult> ApplySubmissionResponseAsync(EtaDocumentRecord record, string body,
        CancellationToken cancellationToken)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;

            var submissionId = root.TryGetProperty("submissionUUID", out var submission) ? submission.GetString() : null;
            if (submissionId is not null) record.SubmissionId = submissionId;

            var accepted = root.TryGetProperty("acceptedDocuments", out var acceptedElement) &&
                           acceptedElement.ValueKind == JsonValueKind.Array
                ? acceptedElement.EnumerateArray().FirstOrDefault()
                : default;

            if (accepted.ValueKind == JsonValueKind.Object)
            {
                // ETA بترجّع internalId اللي بعتناه مع كل مستند مقبول — لو مختلف يبقى الـUUID ده مش للفاتورة دي.
                var acceptedInternalId = GetString(accepted, "internalId");
                var mismatch = !string.IsNullOrWhiteSpace(acceptedInternalId) &&
                               !string.Equals(acceptedInternalId, record.InternalId, StringComparison.Ordinal)
                    ? $"ETA رجّعت internalId مختلف ({acceptedInternalId}) بدل {record.InternalId} — راجع إن المستند المرفوع هو الفاتورة الصح."
                    : null;

                record.Uuid = GetString(accepted, "uuid") ?? record.Uuid;
                record.LongId = GetString(accepted, "longId") ?? record.LongId;
                record.Status = EtaDocumentStatus.Submitted;
                record.StatusDetail = Truncate(mismatch, 250);
                record.LastError = null;
                record.SubmittedAt = _clock.UtcNow;
                await _db.SaveChangesAsync(cancellationToken);

                var message = $"ETA قبلت المستند وبدأت تفحصه. UUID: {record.Uuid} — الإرسال {record.SubmissionId}";
                if (mismatch is not null) message += " · " + mismatch;
                return EtaOperationResult.Success(EtaDocumentStatus.Submitted, message);
            }

            var rejected = root.TryGetProperty("rejectedDocuments", out var rejectedElement) &&
                           rejectedElement.ValueKind == JsonValueKind.Array
                ? rejectedElement.EnumerateArray().FirstOrDefault()
                : default;

            if (rejected.ValueKind == JsonValueKind.Object)
            {
                var error = rejected.TryGetProperty("error", out var errorElement) ? errorElement : default;
                var code = error.ValueKind == JsonValueKind.Object ? GetString(error, "code") : null;
                var message = error.ValueKind == JsonValueKind.Object ? GetString(error, "message") : null;
                var details = ReadErrorDetails(error);

                var reason = $"{code}: {message}".Trim(' ', ':');
                if (details.Count > 0) reason += " — " + string.Join(" · ", details.Take(3));

                record.Status = EtaDocumentStatus.Failed;
                record.LastError = Truncate(reason, 250);
                record.StatusDetail = Truncate(reason, 250);
                await _db.SaveChangesAsync(cancellationToken);

                return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "ETA رفضت المستند شكليًا: " + reason,
                    details.Count > 0 ? details : new[] { reason });
            }

            record.Status = EtaDocumentStatus.Submitted;
            record.StatusDetail = Truncate(body, 250);
            await _db.SaveChangesAsync(cancellationToken);
            return EtaOperationResult.Success(EtaDocumentStatus.Submitted, "الإرسال اتم — راجع الحالة بعد شوية.");
        }
        catch (JsonException)
        {
            record.StatusDetail = Truncate(body, 250);
            await _db.SaveChangesAsync(cancellationToken);
            return EtaOperationResult.Fail(EtaDocumentStatus.Failed, "رد ETA مش JSON مفهوم — راجع سجل المحاولات.");
        }
    }

    /// <summary>قراءة تفاصيل المستند: الحالة + أسباب الفحص الفاشل.</summary>
    public static ParsedDetails? ParseDetails(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var status = (GetString(root, "status") ?? string.Empty).ToLowerInvariant();
            var longId = GetString(root, "longId");
            var errors = new List<string>();

            if (root.TryGetProperty("validationResults", out var validation) && validation.ValueKind == JsonValueKind.Object &&
                validation.TryGetProperty("validationSteps", out var steps) && steps.ValueKind == JsonValueKind.Array)
            {
                foreach (var step in steps.EnumerateArray())
                {
                    var stepStatus = (GetString(step, "status") ?? string.Empty).ToLowerInvariant();
                    if (stepStatus != "invalid") continue;

                    var stepName = GetString(step, "name");
                    if (step.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                    {
                        var message = GetString(error, "message");
                        var details = ReadErrorDetails(error);
                        var text = string.IsNullOrWhiteSpace(stepName) ? message : $"{stepName}: {message}";
                        errors.Add(string.IsNullOrWhiteSpace(text) ? "خطأ فحص" : text!);
                        errors.AddRange(details);
                    }
                }
            }

            var mapped = status switch
            {
                "valid" => EtaDocumentStatus.Valid,
                "invalid" => EtaDocumentStatus.Invalid,
                "rejected" => EtaDocumentStatus.Rejected,
                "cancelled" => EtaDocumentStatus.Cancelled,
                "submitted" => EtaDocumentStatus.Submitted,
                _ => EtaDocumentStatus.Submitted
            };

            return new ParsedDetails(mapped, errors.Count > 0 ? string.Join(" · ", errors) : null, longId);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public sealed record ParsedDetails(string Status, string? Detail, string? LongId);

    private static List<string> ReadErrorDetails(JsonElement error)
    {
        var details = new List<string>();
        if (error.ValueKind != JsonValueKind.Object) return details;
        if (!error.TryGetProperty("details", out var list) || list.ValueKind != JsonValueKind.Array) return details;

        foreach (var item in list.EnumerateArray())
        {
            var message = GetString(item, "message");
            var target = GetString(item, "target");
            var text = string.IsNullOrWhiteSpace(target) ? message : $"{target}: {message}";
            if (!string.IsNullOrWhiteSpace(text)) details.Add(text!);
        }

        return details;
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<EtaOperationResult> FailAsync(EtaDocumentRecord record, string message,
        CancellationToken cancellationToken)
    {
        record.Status = EtaDocumentStatus.Failed;
        record.LastError = Truncate(message, 250);
        record.StatusDetail = Truncate(message, 250);
        await _db.SaveChangesAsync(cancellationToken);
        return EtaOperationResult.Fail(EtaDocumentStatus.Failed, message);
    }

    private async Task LogAttemptAsync(EtaDocumentRecord record, string kind, int httpStatus, bool ok, string? notes,
        int durationMs, CancellationToken cancellationToken)
    {
        _db.EtaSubmissionAttempts.Add(new EtaSubmissionAttempt
        {
            EtaDocumentRecordId = record.Id,
            Kind = kind,
            HttpStatus = httpStatus,
            Ok = ok,
            StartedAt = _clock.UtcNow.AddMilliseconds(-durationMs),
            DurationMs = durationMs,
            Notes = Truncate(notes, 500),
            CreatedByUserId = _user.UserId
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static string Truncate(string? value, int max)
    {
        var text = value ?? string.Empty;
        return text.Length <= max ? text : text[..max];
    }

    private static string SafeFileName(string value) =>
        new string(value.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray());
}
