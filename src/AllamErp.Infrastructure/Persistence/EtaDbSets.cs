using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جدول متابعة إرسال الفاتورة الإلكترونية (ETA) — partial لوحده، مش بيلمس أي ملف مشترك.</summary>
public partial class AppDbContext : IEtaDocumentTrackingContext
{
    public DbSet<EtaApiSubmission> EtaApiSubmissions => Set<EtaApiSubmission>();
}
