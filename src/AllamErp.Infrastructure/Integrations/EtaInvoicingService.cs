using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

/// <summary>
/// تنفيذ واجهة الفاتورة الإلكترونية اللي الشاشات بتتكلم معاها.
/// النهاردة بيعمل تلات حاجات بس: بيقرا ويكتب إعدادات ETA الموجودة، وبيقرا حالة كل فاتورة
/// وسجل المحاولات من الجدول اللي بيتسجل فيه. مفيش أي اتصال بـ ETA من هنا.
/// التنفيذ الحقيقي (التوقيع بالشهادة والرفع) بيتحط في <see cref="ResendAsync"/> لوحده،
/// من غير أي تغيير في الواجهة ولا في الشاشات.
/// </summary>
public sealed class EtaInvoicingService : IEtaInvoicingService
{
    private readonly IIntegrationDbContext _db;
    private readonly IntegrationSettingsService _settings;

    public EtaInvoicingService(IIntegrationDbContext db, IntegrationSettingsService settings)
    {
        _db = db;
        _settings = settings;
    }

    public async Task<EtaSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var config = await _settings.EtaAsync(cancellationToken);
        return new EtaSettings(config.Enabled, config.IssuerId ?? string.Empty, config.Environment,
            config.CertificatePath ?? string.Empty, config.CertificatePassword ?? string.Empty);
    }

    /// <summary>بيحفظ الأربع خانات في مفاتيح الإعدادات نفسها — مفيش جدول جديد ولا migration.</summary>
    public async Task SaveSettingsAsync(EtaSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _settings.SetAsync(IntegrationKeys.EtaEnabled, settings.Enabled ? "true" : "false", cancellationToken);
        await _settings.SetAsync(IntegrationKeys.EtaIssuerId, settings.TaxRegistrationNumber.Trim(), cancellationToken);
        await _settings.SetAsync(IntegrationKeys.EtaEnvironment,
            settings.IsProduction ? EtaSettings.Production : EtaSettings.PreProduction, cancellationToken);
        await _settings.SetAsync(IntegrationKeys.EtaCertificatePath, settings.CertificateReference.Trim(),
            cancellationToken);
        await _settings.SetAsync(IntegrationKeys.EtaCertificatePassword, settings.SigningKey, cancellationToken);
    }

    public async Task<EtaReadiness> GetReadinessAsync(CancellationToken cancellationToken = default)
    {
        var config = await _settings.EtaAsync(cancellationToken);
        return new EtaReadiness(config.IsReady, config.Missing);
    }

    public async Task<IReadOnlyDictionary<int, EtaInvoiceStatus>> GetStatusesAsync(
        IReadOnlyCollection<int> invoiceIds, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<int, EtaInvoiceStatus>();
        if (invoiceIds.Count == 0) return result;

        var ids = invoiceIds.Distinct().ToArray();
        var rows = await _db.EtaSubmissions.AsNoTracking()
            .Where(row => ids.Contains(row.InvoiceId))
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            result[row.InvoiceId] = new EtaInvoiceStatus(row.InvoiceId, row.InvoiceNumber, row.Status, row.Uuid,
                row.SubmittedAt, row.Error, row.DocumentPath, row.Total);
        }

        return result;
    }

    public async Task<IReadOnlyList<EtaAttempt>> GetAttemptsAsync(int take = 200,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.EtaSubmissions.AsNoTracking()
            .OrderByDescending(row => row.SubmittedAt ?? row.CreatedAt)
            .Take(take <= 0 ? 200 : take)
            .ToListAsync(cancellationToken);

        return rows.Select(row => new EtaAttempt(row.InvoiceId, row.InvoiceNumber,
            row.SubmittedAt ?? row.CreatedAt,
            row.Status is EtaStatus.Submitted or EtaStatus.Failed or EtaStatus.NeedsCertificate
                ? "إرسال"
                : "تصدير",
            row.Status, row.Error, row.Uuid)).ToList();
    }

    /// <summary>
    /// نقطة الإرسال. لسه مش موصولة بأي حاجة خارجية: بترجع رسالة واضحة من غير أي اتصال بـ ETA،
    /// عشان الشاشة تبقى شغالة والتنفيذ الحقيقي يتكتب هنا لوحده بعدين.
    /// </summary>
    public Task<EtaSendResult> ResendAsync(int invoiceId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new EtaSendResult(false, "not-wired",
            "الإرسال لسه مش موصّل — الواجهة جاهزة، والتنفيذ بيتحط في EtaInvoicingService.ResendAsync.",
            null));
}
