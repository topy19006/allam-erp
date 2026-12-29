using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record DeliveryRunResult(int Id, string Title, string Status, string Message, string? Path);

/// <summary>
/// بند ١٦٧: تقارير مجدولة بتتبعت لوحدها على واتساب/إيميل أو بتتحفظ في فولدر،
/// مع سجل إرسال وحالة نجاح/فشل لكل محاولة.
/// </summary>
public sealed class ReportDeliveryService
{
    private readonly IIntegrationDbContext _db;
    private readonly OutboundMessagingService _messaging;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public ReportDeliveryService(IIntegrationDbContext db, OutboundMessagingService messaging, IClock clock,
        ICurrentUser user)
    {
        _db = db;
        _messaging = messaging;
        _clock = clock;
        _user = user;
    }

    public async Task<IReadOnlyList<ReportDelivery>> ListAsync(CancellationToken cancellationToken = default) =>
        await _db.ReportDeliveries.OrderBy(d => d.NextRunAt).ToListAsync(cancellationToken);

    public async Task<ReportDelivery> SaveAsync(int? id, string reportKey, string title, string frequency,
        string channel, string recipient, string format, bool isActive, CancellationToken cancellationToken = default)
    {
        var row = id is int existingId
            ? await _db.ReportDeliveries.FirstOrDefaultAsync(d => d.Id == existingId, cancellationToken)
            : null;
        if (row is null)
        {
            row = new ReportDelivery { CreatedAt = _clock.UtcNow, CreatedByUserId = _user.UserId };
            _db.ReportDeliveries.Add(row);
        }

        row.ReportKey = reportKey;
        row.Title = title;
        row.Frequency = frequency;
        row.Channel = channel;
        row.Recipient = recipient;
        row.Format = format;
        row.IsActive = isActive;
        row.NextRunAt = NextRun(frequency, _clock.Today).ToDateTime(new TimeOnly(7, 0)).ToUniversalTime();
        await _db.SaveChangesAsync(cancellationToken);
        return row;
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await _db.ReportDeliveries.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (row is null) return;
        _db.ReportDeliveries.Remove(row);
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>بينفّذ التسليمات المستحقة. بياخد دالة تولّد الملف لأن التوليد في طبقة الشاشة.</summary>
    public async Task<IReadOnlyList<DeliveryRunResult>> RunDueAsync(
        Func<ReportDelivery, Task<string?>> generate, CancellationToken cancellationToken = default)
    {
        var due = await _db.ReportDeliveries
            .Where(d => d.IsActive && d.NextRunAt <= _clock.UtcNow)
            .OrderBy(d => d.NextRunAt)
            .ToListAsync(cancellationToken);

        var results = new List<DeliveryRunResult>();
        foreach (var delivery in due)
        {
            string? path = null;
            string status;
            string message;
            try
            {
                path = await generate(delivery);
                if (path is null)
                {
                    status = "failed";
                    message = "التقرير اتولد فاضي — مفيش بيانات";
                }
                else if (delivery.Channel == "folder")
                {
                    status = "ok";
                    message = $"اتحفظ في {path}";
                }
                else
                {
                    var sent = await _messaging.SendAsync(new OutboundRequest(delivery.Channel, "report",
                        delivery.Recipient, OutboundMessagingService.Template("report", "عميلنا", "علام تكستايل",
                            delivery.Title), Subject: delivery.Title, AttachmentPath: path,
                        RelatedType: nameof(ReportDelivery), RelatedId: delivery.Id), cancellationToken);
                    status = sent.Sent ? "ok" : sent.Status == "needs-config" ? "needs-config" : "failed";
                    message = sent.Message;
                }
            }
            catch (Exception ex)
            {
                status = "failed";
                message = ex.Message;
            }

            delivery.LastRunAt = _clock.UtcNow;
            delivery.LastStatus = status;
            delivery.LastError = status == "ok" ? null : message;
            delivery.NextRunAt = NextRun(delivery.Frequency, _clock.Today).ToDateTime(new TimeOnly(7, 0))
                .ToUniversalTime();
            results.Add(new DeliveryRunResult(delivery.Id, delivery.Title, status, message, path));
        }

        if (due.Count > 0) await _db.SaveChangesAsync(cancellationToken);
        return results;
    }

    private static DateOnly NextRun(string frequency, DateOnly today) => frequency switch
    {
        "daily" => today.AddDays(1),
        "weekly" => today.AddDays(7),
        _ => new DateOnly(today.Year, today.Month, 1).AddMonths(1)
    };
}
