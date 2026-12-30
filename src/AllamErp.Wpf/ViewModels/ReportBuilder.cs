using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// الغلاف اللي الشاشات بتستخدمه. المنطق الفعلي بقى في <see cref="Infrastructure.Reporting.ReportBuilder"/>
/// عشان يتقاس ويتختبر من غير واجهة (tools/Allam.ReportsBench + اختبارات التطبيق)، والاسم هنا زي ما هو
/// عشان الشاشات والتصدير والجدولة مايتغيروش.
/// </summary>
public sealed class ReportBuilder
{
    private readonly Infrastructure.Reporting.ReportBuilder _inner;

    public ReportBuilder(AppDbContext db, IClock clock) => _inner = new Infrastructure.Reporting.ReportBuilder(db, clock);

    public Task<IReadOnlyList<ExportSection>> BuildAsync(string reportKey, DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default) =>
        _inner.BuildAsync(reportKey, from, to, cancellationToken);
}
