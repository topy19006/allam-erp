using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// جدول متابعة إرسال الفاتورة الإلكترونية — واجهة لوحدها عشان ما نلمسش الواجهات المشتركة.
/// </summary>
public interface IEtaDocumentTrackingContext : IAppDbContext
{
    DbSet<EtaApiSubmission> EtaApiSubmissions { get; }
}
