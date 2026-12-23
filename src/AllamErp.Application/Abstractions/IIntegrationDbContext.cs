using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// جداول التكامل الخارجي والتقارير الموسّعة (رسائل صادرة، فاتورة إلكترونية، مفاتيح API،
/// التقارير المفضلة وتسليم التقارير، وقنوات التحصيل) — partial لوحده مش بيلمس أي ملف مشترك.
/// </summary>
public interface IIntegrationDbContext : IAppDbContext
{
    DbSet<OutboundMessage> OutboundMessages { get; }
    DbSet<EtaSubmission> EtaSubmissions { get; }
    DbSet<ApiKeyRecord> ApiKeys { get; }
    DbSet<FavoriteReport> FavoriteReports { get; }
    DbSet<ReportDelivery> ReportDeliveries { get; }
    DbSet<PaymentChannel> PaymentChannels { get; }
}
