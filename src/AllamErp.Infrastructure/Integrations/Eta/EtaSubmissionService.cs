using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AllamErp.Infrastructure.Integrations.Eta;

/// <summary>
/// بيربط عميل ETA بالجدول اللي بيحفظ الحالة: بعد كل إرسال أو استعلام، الحالة والـUUID
/// ورسالة الخطأ زي ما جت من المنظومة بتتحفظ في EtaApiSubmissions.
/// </summary>
public sealed class EtaSubmissionService
{
    private readonly IEtaDocumentTrackingContext _db;
    private readonly IEtaApiClient _client;
    private readonly IEtaApiOptionsProvider _options;
    private readonly IClock _clock;
    private readonly ILogger<EtaSubmissionService> _logger;

    public EtaSubmissionService(IEtaDocumentTrackingContext db, IEtaApiClient client,
        IEtaApiOptionsProvider options, IClock clock, ILogger<EtaSubmissionService> logger)
    {
        _db = db;
        _client = client;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>يرفع المستندات ويحفظ نتيجة كل مستند (UUID، حالة، رسالة الخطأ، عدد المحاولات).</summary>
    public async Task<EtaSubmitResult> SubmitAsync(IReadOnlyList<EtaDocumentPayload> documents,
        CancellationToken cancellationToken = default) =>
        await SubmitAsync(documents, null, cancellationToken).ConfigureAwait(false);

    public async Task<EtaSubmitResult> SubmitAsync(IReadOnlyList<EtaDocumentPayload> documents, int? invoiceId,
        CancellationToken cancellationToken = default)
    {
        var options = await _options.GetAsync(cancellationToken).ConfigureAwait(false);
        var result = await _client.SubmitAsync(documents, cancellationToken).ConfigureAwait(false);

        foreach (var payload in documents)
        {
            var outcome = result.Document(payload.InternalId)
                          ?? new EtaDocumentOutcome(payload.InternalId, EtaDocumentStatus.Pending, null, null,
                              result.ErrorCode, result.ErrorMessage);

            var row = await GetOrCreateAsync(options, payload.InternalId, invoiceId, cancellationToken)
                .ConfigureAwait(false);

            row.Attempts += Math.Max(1, result.Attempts);
            row.LastHttpStatusCode = result.HttpStatusCode;
            row.UpdatedAt = _clock.UtcNow;
            row.SubmissionUuid = result.SubmissionUuid ?? row.SubmissionUuid;
            row.Status = outcome.Status.ToStorage();
            row.ErrorCode = outcome.ErrorCode ?? result.ErrorCode;
            row.ErrorMessage = outcome.ErrorMessage ?? result.ErrorMessage;

            if (outcome.Status == EtaDocumentStatus.Submitted)
            {
                row.DocumentUuid = outcome.DocumentUuid ?? row.DocumentUuid;
                row.LongId = outcome.LongId ?? row.LongId;
                row.SubmittedAt ??= _clock.UtcNow;
                row.RawStatus ??= "submitted";
            }

            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// بيسأل ETA عن حالة مستند اترفع قبل كده ويحدّث السجل.
    /// بيرجع null لو المستند لسه ما اترفعش (مفيش UUID).
    /// </summary>
    public async Task<EtaDocumentStatusResult?> RefreshAsync(string internalId,
        CancellationToken cancellationToken = default)
    {
        var options = await _options.GetAsync(cancellationToken).ConfigureAwait(false);
        var row = await FindAsync(options, internalId, cancellationToken).ConfigureAwait(false);
        if (row?.DocumentUuid is null) return null;

        var status = await _client.GetDocumentStatusAsync(row.DocumentUuid, cancellationToken).ConfigureAwait(false);

        row.LastCheckedAt = _clock.UtcNow;
        row.UpdatedAt = _clock.UtcNow;
        row.LastHttpStatusCode = status.HttpStatusCode;

        if (status.Ok)
        {
            row.Status = status.Status.ToStorage();
            row.RawStatus = status.RawStatus ?? row.RawStatus;
            row.LongId = status.LongId ?? row.LongId;
            row.SubmissionUuid = status.SubmissionUuid ?? row.SubmissionUuid;
            row.ErrorCode = status.ErrorCode;
            row.ErrorMessage = status.ValidationSummary ?? status.ErrorMessage;
        }
        else
        {
            row.ErrorCode = status.ErrorCode;
            row.ErrorMessage = status.ErrorMessage;
        }

        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("ETA document {InternalId} refreshed: {Status} ({RawStatus})", internalId,
            row.Status, row.RawStatus ?? "-");
        return status;
    }

    /// <summary>المستندات اللي محتاجة متابعة: اترفعت ولسه ما اتقبلتش/اترفضتش نهائيًا.</summary>
    public async Task<IReadOnlyList<EtaApiSubmission>> AwaitingResultAsync(int take = 100,
        CancellationToken cancellationToken = default)
    {
        var options = await _options.GetAsync(cancellationToken).ConfigureAwait(false);
        var statuses = new[] { "pending", "submitted" };
        return await _db.EtaApiSubmissions.AsNoTracking()
            .Where(x => x.Environment == options.Environment && statuses.Contains(x.Status))
            .OrderBy(x => x.UpdatedAt)
            .Take(Math.Max(1, take))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>آخر سجلات الإرسال — للعرض أو للتقرير.</summary>
    public async Task<IReadOnlyList<EtaApiSubmission>> RecentAsync(int take = 100,
        CancellationToken cancellationToken = default) =>
        await _db.EtaApiSubmissions.AsNoTracking()
            .OrderByDescending(x => x.UpdatedAt)
            .Take(Math.Max(1, take))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<EtaApiSubmission?> FindAsync(string internalId, CancellationToken cancellationToken = default)
    {
        var options = await _options.GetAsync(cancellationToken).ConfigureAwait(false);
        return await FindAsync(options, internalId, cancellationToken).ConfigureAwait(false);
    }

    private Task<EtaApiSubmission?> FindAsync(EtaApiOptions options, string internalId,
        CancellationToken cancellationToken) =>
        _db.EtaApiSubmissions.FirstOrDefaultAsync(
            x => x.InternalId == internalId && x.Environment == options.Environment, cancellationToken);

    private async Task<EtaApiSubmission> GetOrCreateAsync(EtaApiOptions options, string internalId, int? invoiceId,
        CancellationToken cancellationToken)
    {
        var row = await FindAsync(options, internalId, cancellationToken).ConfigureAwait(false);
        if (row is not null)
        {
            if (invoiceId is not null) row.InvoiceId ??= invoiceId;
            return row;
        }

        row = new EtaApiSubmission
        {
            InternalId = internalId,
            InvoiceId = invoiceId,
            Environment = options.Environment,
            Status = EtaDocumentStatus.Pending.ToStorage(),
            CreatedAt = _clock.UtcNow,
            UpdatedAt = _clock.UtcNow
        };
        _db.EtaApiSubmissions.Add(row);
        return row;
    }
}
