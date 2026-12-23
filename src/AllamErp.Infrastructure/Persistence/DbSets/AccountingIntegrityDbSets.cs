using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول القسم ٢ — دقة المحاسبة وسلامة القيود (عملات، جرد كاش، شهادات خصم، فروق، فجوات ترقيم).</summary>
public partial class AppDbContext
{
    public DbSet<CurrencyRate> CurrencyRates => Set<CurrencyRate>();
    public DbSet<CashCount> CashCounts => Set<CashCount>();
    public DbSet<WhtCertificate> WhtCertificates => Set<WhtCertificate>();
    public DbSet<PriceChangeLog> PriceChangeLogs => Set<PriceChangeLog>();
    public DbSet<NumberGapLog> NumberGapLogs => Set<NumberGapLog>();
    public DbSet<RoundingEntry> RoundingEntries => Set<RoundingEntry>();
}
