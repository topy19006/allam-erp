using System.Text;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Eta;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

/// <summary>مستند ETA المولّد: رقم الفاتورة + JSON بالمواصفة (بعد التوقيع لو اتولّد قبل كده).</summary>
public sealed record EtaDocument(int InvoiceId, string InvoiceNumber, string Uuid, string Json, string Xml,
    decimal Total, string IssuerName);

public sealed record EtaResult(bool Ok, string Status, string Message, string? Uuid, string? Path);

/// <summary>
/// واجهة قديمة للفاتورة الإلكترونية — بقت بتفوّض بالكامل للخدمة الجديدة <see cref="EtaInvoicingService"/>
/// عشان يبقى فيه مصدر واحد بس بيبني ويوقّع ويبعت. مفيش أي منطق ETA هنا خلاص.
/// </summary>
[Obsolete("استخدم EtaInvoicingService مباشرة — الواجهة دي موجودة للتوافق بس.")]
public sealed class EtaInvoiceService
{
    private readonly IEtaDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;
    private readonly HttpClient? _http;

    public EtaInvoiceService(IIntegrationDbContext db, IntegrationSettingsService settings, IClock clock,
        ICurrentUser user, HttpClient? http = null)
    {
        _db = db as IEtaDbContext ?? throw new InvalidOperationException(
            "الفاتورة الإلكترونية محتاجة AppDbContext (IEtaDbContext).");
        _clock = clock;
        _user = user;
        _http = http;
    }

    private EtaInvoicingService Inner() => new(_db, _clock, _user, _http);

    /// <summary>مجلد مستندات ETA للبيئة الحالية.</summary>
    public static string ExportFolder => EtaInvoicingService.DocumentFolder(EtaEnvironments.PreProduction);

    /// <summary>بيبني المستند بالمواصفة (من غير توقيع) — JSON بس؛ ETA بتقبل JSON و XML وإحنا بنبعت JSON.</summary>
    public async Task<EtaDocument?> BuildAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var built = await Inner().BuildDocumentAsync(invoiceId, cancellationToken);
        if (built is null) return null;

        var record = await _db.EtaDocuments.AsNoTracking().Where(d => d.InvoiceId == invoiceId)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);

        return new EtaDocument(invoiceId, built.InvoiceNumber, record?.Uuid ?? string.Empty, built.Json,
            string.Empty, built.Outcome.Document?.TotalAmount ?? 0m, built.IssuerName);
    }

    /// <summary>بيولّد المستند ويوقّعه ويحفظه (من غير رفع).</summary>
    public async Task<EtaResult> ExportAsync(int invoiceId, string format = "json",
        CancellationToken cancellationToken = default)
    {
        var service = Inner();
        var prepared = await service.PrepareAsync(invoiceId, cancellationToken);
        if (!prepared.Ok)
            return new EtaResult(false, prepared.Status, prepared.Message, null, null);

        var exported = await service.ExportAsync(invoiceId, null, cancellationToken);
        var record = await _db.EtaDocuments.AsNoTracking().Where(d => d.InvoiceId == invoiceId)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);

        return new EtaResult(exported.Ok, exported.Status, exported.Message, record?.Uuid, record?.DocumentPath);
    }

    /// <summary>بيرفع المستند لبيئة ETA المختارة ويسجّل الـUUID اللي ETA بتديه.</summary>
    public async Task<EtaResult> SubmitAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var result = await Inner().SubmitAsync(invoiceId, cancellationToken);
        var record = await _db.EtaDocuments.AsNoTracking().Where(d => d.InvoiceId == invoiceId)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(cancellationToken);

        return new EtaResult(result.Ok, result.Status, result.Message, record?.Uuid, record?.DocumentPath);
    }

    /// <summary>آخر المستندات وحالتها (من الجدول الجديد).</summary>
    public async Task<IReadOnlyList<EtaSubmission>> RecentAsync(int take = 100,
        CancellationToken cancellationToken = default)
    {
        var documents = await _db.EtaDocuments.AsNoTracking()
            .OrderByDescending(d => d.Id).Take(take).ToListAsync(cancellationToken);

        return documents.Select(d => new EtaSubmission
        {
            Id = d.Id,
            InvoiceId = d.InvoiceId,
            InvoiceNumber = d.InternalId,
            Uuid = d.Uuid ?? string.Empty,
            Format = "json",
            DocumentPath = d.DocumentPath,
            Total = d.TotalAmount,
            Status = d.Status,
            Error = d.LastError,
            CreatedAt = d.CreatedAt,
            SubmittedAt = d.SubmittedAt,
            CreatedByUserId = d.CreatedByUserId
        }).ToList();
    }
}
