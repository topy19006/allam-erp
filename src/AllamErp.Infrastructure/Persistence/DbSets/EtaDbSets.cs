using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// جداول الفاتورة الإلكترونية (ETA) — partial لوحده، مش بيلمس أي ملف مشترك،
/// ومفيش أي migration مع الباتش ده: الترحيل بيتولّد وقت الدمج عند المهندس الرئيسي.
/// </summary>
public partial class AppDbContext : IEtaDbContext
{
    public DbSet<EtaDocumentRecord> EtaDocuments => Set<EtaDocumentRecord>();
    public DbSet<EtaSubmissionAttempt> EtaSubmissionAttempts => Set<EtaSubmissionAttempt>();
    public DbSet<EtaItemCode> EtaItemCodes => Set<EtaItemCode>();
}
