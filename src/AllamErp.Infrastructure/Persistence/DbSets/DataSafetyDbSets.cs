using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>جداول سلامة البيانات والنسخ الاحتياطي (القسم ٣ من قائمة التحسينات).</summary>
public partial class AppDbContext
{
    public DbSet<IntegrityCheckRun> IntegrityCheckRuns => Set<IntegrityCheckRun>();
    public DbSet<IntegrityCheckIssue> IntegrityCheckIssues => Set<IntegrityCheckIssue>();
    public DbSet<RestoreTestRun> RestoreTestRuns => Set<RestoreTestRun>();
}
