using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول التكامل الخارجي والتقارير الموسّعة — partial لوحده، مش بيلمس أي ملف مشترك.</summary>
public partial class AppDbContext : IIntegrationDbContext
{
    public DbSet<OutboundMessage> OutboundMessages => Set<OutboundMessage>();
    public DbSet<EtaSubmission> EtaSubmissions => Set<EtaSubmission>();
    public DbSet<ApiKeyRecord> ApiKeys => Set<ApiKeyRecord>();
    public DbSet<FavoriteReport> FavoriteReports => Set<FavoriteReport>();
    public DbSet<ReportDelivery> ReportDeliveries => Set<ReportDelivery>();
    public DbSet<PaymentChannel> PaymentChannels => Set<PaymentChannel>();
}
