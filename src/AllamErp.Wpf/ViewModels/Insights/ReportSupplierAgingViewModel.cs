using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٥٧: أعمار ديون الموردين وخطة السداد — زي أعمار ديون العملاء بالظبط.</summary>
public sealed class ReportSupplierAgingViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportSupplierAgingViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "supplierAging";

    public override string ReportTitle => "أعمار ديون الموردين";

    public override bool ShowPeriod => false;

    private SupplierAgingReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.SupplierAgingAsync();
        var rows = _data.Rows.Select(r => new[]
        {
            r.Supplier, r.Phone ?? "—", Money(r.Current), Money(r.DueSoon), Money(r.Late), Money(r.Older),
            Money(r.Undocumented), Money(r.Total), r.OldestDays is int days ? Number(days) : "—",
            Money(r.SuggestedWeekly), r.Plan
        }).ToList();
        return (new[]
        {
            // «مستحق قريب» كانت تسمية غلط لخانة Days1To30 — دي أيام فاتت من الاستحقاق مش أيام جاية.
            // «بدون مستند» = رصيد المورد المخزّن ناقص مستنداته، عشان التقرير يقفل على الأستاذ.
            "المورد", "الهاتف", "غير مستحق", "متأخر 1–30", "متأخر 31–90", "متأخر أكتر من 90", "بدون مستند",
            "الإجمالي", "أقدم فاتورة مفتوحة (يوم)", "سداد أسبوعي مقترح", "خطة السداد"
        }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.SupplierAgingAsync();
        // الخانات لازم تقفل على الإجمالي: غير مستحق + قريب + متأخر + أقدم من ٩٠ = الإجمالي.
        // قبل كده كان في كروت للمتأخر والقريب بس، فمورد برصيد افتتاحي (كله في خانة «غير مستحق»)
        // كان الإجمالي بتاعه يبان كأنه مش في أي خانة.
        // اللي لسه مااستحقش = الإجمالي ناقص المتأخر كله ناقص «بدون مستند» (اللي مالوش تاريخ).
        // قبل كده كان بيضم خانة ١–٣٠ يوم (متأخرة فعلًا) للكارت ده، والمتأخر الحقيقي كان بيطلع صفر.
        var notYetDue = _data.Total - _data.TotalLate - _data.UndocumentedTotal;
        var openingNote = _data.OpeningOnlyTotal > 0m
            ? $"منه {Money(_data.OpeningOnlyTotal)} رصيد افتتاحي غير مرتبط بفواتير"
            : null;
        var cards = new List<KpiCard>
        {
            new KpiCard("إجمالي المستحق للموردين", Money(_data.Total), "danger"),
            new KpiCard("منه متأخر", Money(_data.TotalLate), "danger"),
            new KpiCard("غير مستحق بعد — حالي + قريب", Money(notYetDue), "good", openingNote),
            new KpiCard("عدد الموردين", Number(_data.Rows.Count))
        };
        // رصيد المورد اللي مش وراه مستند (استلام بلا فاتورة أو فرق سعر أو سداد مش مسجّل):
        // بيتعرض لوحده عشان إجمالي التقرير يساوي رصيد الموردين في الأستاذ.
        if (_data.UndocumentedTotal != 0m)
            cards.Add(new KpiCard("بدون مستند (استلام/حركة بلا فاتورة)", Money(_data.UndocumentedTotal), "warn"));
        return cards;
    }
}
