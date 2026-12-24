using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// جداول الفاتورة الإلكترونية المصرية (ETA) — واجهة لوحدها مش بتلمس IIntegrationDbContext،
/// فالشغل على باقي أقسام التكامل مابيتعارضش معاها.
/// </summary>
public interface IEtaDbContext : IAppDbContext
{
    DbSet<EtaDocumentRecord> EtaDocuments { get; }
    DbSet<EtaSubmissionAttempt> EtaSubmissionAttempts { get; }
    DbSet<EtaItemCode> EtaItemCodes { get; }
}
