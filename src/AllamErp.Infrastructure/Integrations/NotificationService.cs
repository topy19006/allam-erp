using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record NotificationSettingRow(string Kind, string Title, bool Enabled, string Channel, string Recipient);

public sealed record NotificationRunResult(int Sent, int Skipped, int Failed, IReadOnlyList<string> Details);

/// <summary>
/// بند ١٩٣: تنبيهات على إيميل/رسالة (فاتورة صدرت، شيك استحق، أمر تأخر) بإعداد لكل نوع
/// ومين بيستقبله. كل تنبيه بيتسجل في سجل الرسائل، فمفيش تنبيه بيتكرر مرتين.
/// </summary>
public sealed class NotificationService
{
    private readonly IIntegrationDbContext _db;
    private readonly OutboundMessagingService _messaging;
    private readonly IntegrationSettingsService _settings;
    private readonly IClock _clock;

    public NotificationService(IIntegrationDbContext db, OutboundMessagingService messaging,
        IntegrationSettingsService settings, IClock clock)
    {
        _db = db;
        _messaging = messaging;
        _settings = settings;
        _clock = clock;
    }

    public static readonly IReadOnlyList<(string Kind, string Title)> Kinds = new[]
    {
        ("invoice-issued", "فاتورة صدرت"),
        ("cheque-due", "شيك استحق"),
        ("order-late", "أمر تأخر")
    };

    public async Task<IReadOnlyList<NotificationSettingRow>> LoadSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        var rows = new List<NotificationSettingRow>();
        foreach (var (kind, title) in Kinds)
        {
            var key = kind switch
            {
                "invoice-issued" => IntegrationKeys.NotifyInvoiceIssued,
                "cheque-due" => IntegrationKeys.NotifyChequeDue,
                _ => IntegrationKeys.NotifyOrderLate
            };
            var enabled = await _settings.GetBoolAsync(key, false, cancellationToken);
            var channel = await _settings.GetAsync(key + ".Channel", cancellationToken) ?? "email";
            var recipient = await _settings.GetAsync(key + ".Recipient", cancellationToken)
                            ?? await _settings.GetAsync(IntegrationKeys.NotifyRecipient, cancellationToken) ?? string.Empty;
            rows.Add(new NotificationSettingRow(kind, title, enabled, channel, recipient));
        }

        return rows;
    }

    public async Task SaveSettingAsync(string kind, bool enabled, string channel, string recipient,
        CancellationToken cancellationToken = default)
    {
        var key = kind switch
        {
            "invoice-issued" => IntegrationKeys.NotifyInvoiceIssued,
            "cheque-due" => IntegrationKeys.NotifyChequeDue,
            _ => IntegrationKeys.NotifyOrderLate
        };
        await _settings.SetAsync(key, enabled ? "true" : "false", cancellationToken);
        await _settings.SetAsync(key + ".Channel", channel, cancellationToken);
        await _settings.SetAsync(key + ".Recipient", recipient, cancellationToken);
    }

    /// <summary>
    /// بيدور على الأحداث المستحقة النهارده اللي لسه ماتبلّغش عنها، ويبعت لكل نوع مفعّل.
    /// </summary>
    public async Task<NotificationRunResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var sent = 0;
        var skipped = 0;
        var failed = 0;
        var details = new List<string>();
        var settings = await LoadSettingsAsync(cancellationToken);
        var company = await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyName, cancellationToken)
                      ?? "علام تكستايل";

        foreach (var setting in settings)
        {
            if (!setting.Enabled || string.IsNullOrWhiteSpace(setting.Recipient))
            {
                skipped++;
                continue;
            }

            var items = setting.Kind switch
            {
                "invoice-issued" => await _db.Invoices
                    .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate == today)
                    .Select(i => new { Ref = i.InvoiceNumber, Amount = i.Total }).ToListAsync(cancellationToken),
                "cheque-due" => await _db.Cheques
                    .Where(c => c.DueDate == today).Select(c => new { Ref = c.ChequeNumber, Amount = c.Amount })
                    .ToListAsync(cancellationToken),
                _ => await _db.ProductionOrders
                    .Where(o => !o.IsDeleted && o.DueDate == today && o.Status != "delivered" && o.Status != "closed"
                                && o.Status != "cancelled")
                    // الأعمدة العشرية مخزّنة ×١٠^٤، فضرب عمودين في SQL بيطلع ×١٠^٨ — القسمة على 1m
                    // (بتتترجم /10000) بترجّع القيمة الحقيقية.
                    .Select(o => new { Ref = o.OrderNumber, Amount = o.SalePrice * o.Qty / 1m })
                    .ToListAsync(cancellationToken)
            };

            if (items.Count == 0)
            {
                skipped++;
                continue;
            }

            // منع التكرار: نفس النوع ونفس المستند النهارده مش بيتبعت مرتين.
            // رسائل النوع النهارده باستعلام واحد بدل استعلام لكل مستند.
            var sentToday = await _db.OutboundMessages
                .Where(m => m.Kind == setting.Kind
                            && m.RelatedId != null
                            && m.CreatedAt >= today.ToDateTime(TimeOnly.MinValue).ToUniversalTime())
                .Select(m => m.Body)
                .ToListAsync(cancellationToken);

            foreach (var item in items)
            {
                var already = sentToday.Any(body => body.Contains(item.Ref));
                if (already)
                {
                    skipped++;
                    continue;
                }

                var body = $"{setting.Title}: {item.Ref} — {(item.Amount).ToString("N2", CultureInfo.InvariantCulture)} ج.م\n{company}";
                var result = await _messaging.SendAsync(new OutboundRequest(setting.Channel, setting.Kind,
                    setting.Recipient, body, Subject: setting.Title, RelatedType: setting.Kind),
                    cancellationToken);
                if (result.Sent) sent++;
                else if (result.Status == "needs-config") failed++;
                else failed++;
                details.Add($"{setting.Title} · {item.Ref}: {result.Message}");
            }
        }

        return new NotificationRunResult(sent, skipped, failed, details);
    }
}
