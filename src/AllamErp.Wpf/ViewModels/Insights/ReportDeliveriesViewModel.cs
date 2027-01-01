using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels.Insights;

public sealed record DeliveryRow(int Id, string Title, string Frequency, string Channel, string Recipient, string Format,
    string NextRun, string LastRun, string Status);

/// <summary>
/// بند ١٦٧: التقارير المجدولة — إرسال PDF/إكسل على واتساب أو إيميل أو فولدر في يوم محدد،
/// مع سجل إرسال وحالة نجاح/فشل لكل محاولة.
/// </summary>
public sealed partial class ReportDeliveriesViewModel : InsightTableViewModel
{
    private readonly ReportDeliveryService _service;
    private readonly AppDbContext _db;
    private readonly ReportsInsightsService _insights;
    private readonly IClock _clock;

    [ObservableProperty] private string newReportKey = "owner";
    [ObservableProperty] private string newFrequency = "monthly";
    [ObservableProperty] private string newChannel = "email";
    [ObservableProperty] private string newRecipient = string.Empty;
    [ObservableProperty] private string newFormat = "pdf";

    public ReportDeliveriesViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _db = db;
        _clock = clock;
        _service = new ReportDeliveryService(db, new OutboundMessagingService(db,
            new IntegrationSettingsService(db), clock, user), clock, user);
        _insights = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "deliveries";

    public override string ReportTitle => "التقارير المجدولة";

    public override bool ShowPeriod => false;

    public System.Collections.ObjectModel.ObservableCollection<DeliveryRow> Rows { get; } = new();

    // القوايم دي كانت بتتعرض مفاتيح خام في الواجهة (monthly / email / pdf / owner)
    // لأن ItemsSource كان strings والكونفرتر مالوش المفاتيح دي. بقت أزواج (مفتاح، ليبل عربي).
    public IReadOnlyList<ReportPickOption> ReportOptions { get; } = new[]
            { "owner", "cash", "supplierAging", "onTime", "departments", "topItems", "dailyOps" }
        .Select(key => new ReportPickOption(key, ReportFavoritesService.TitleFor(key))).ToList();

    public IReadOnlyList<ReportPickOption> FrequencyOptions { get; } = new[]
    {
        new ReportPickOption("daily", "كل يوم"),
        new ReportPickOption("weekly", "كل أسبوع"),
        new ReportPickOption("monthly", "كل شهر")
    };

    public IReadOnlyList<ReportPickOption> ChannelOptions { get; } = new[]
    {
        new ReportPickOption("email", "إيميل"),
        new ReportPickOption("whatsapp", "واتساب"),
        new ReportPickOption("folder", "فولدر")
    };

    public IReadOnlyList<ReportPickOption> FormatOptions { get; } = new[]
    {
        new ReportPickOption("pdf", "PDF"),
        new ReportPickOption("xlsx", "Excel")
    };

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        var rows = await _service.ListAsync();
        Rows.Clear();
        foreach (var row in rows)
            Rows.Add(new DeliveryRow(row.Id, row.Title, FrequencyLabel(row.Frequency), ChannelLabel(row.Channel),
                row.Recipient, row.Format.ToUpperInvariant(),
                row.NextRunAt.ToLocalTime().ToString("dd/MM/yyyy"),
                row.LastRunAt?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "لم يعمل بعد",
                StatusLabel(row.LastStatus)));
        return (new[] { "التقرير", "التكرار", "القناة", "المستقبِل", "الصيغة", "الموعد الجاي", "آخر إرسال", "الحالة" },
            Rows.Select(r => new[] { r.Title, r.Frequency, r.Channel, r.Recipient, r.Format, r.NextRun, r.LastRun, r.Status }).ToList());
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        var rows = await _db.ReportDeliveries.ToListAsync();
        return new[]
        {
            new KpiCard("تسليمات مسجّلة", Number(rows.Count)),
            new KpiCard("مفعّلة", Number(rows.Count(r => r.IsActive)), "good"),
            new KpiCard("آخر محاولة فشلت", Number(rows.Count(r => r.LastStatus == "failed")), "danger"),
            new KpiCard("محتاجة إعداد", Number(rows.Count(r => r.LastStatus == "needs-config")), "warning")
        };
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (string.IsNullOrWhiteSpace(NewRecipient))
        {
            SetStatus("اكتب مستقبِل التقرير (إيميل أو رقم واتساب أو مسار فولدر).");
            return;
        }

        await _service.SaveAsync(null, NewReportKey, ReportFavoritesService.TitleFor(NewReportKey), NewFrequency,
            NewChannel, NewRecipient.Trim(), NewFormat, true);
        SetStatus("التسليم اتضاف — أول موعد حسب التكرار المختار.");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteAsync(DeliveryRow? row)
    {
        if (row is null) return;
        await _service.DeleteAsync(row.Id);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RunDueAsync()
    {
        var results = await _service.RunDueAsync(GenerateAsync);
        SetStatus(results.Count == 0
            ? "مفيش تسليمات مستحقة دلوقتي."
            : string.Join(" · ", results.Select(r => $"{r.Title}: {r.Message}")));
        await LoadAsync();
    }

    /// <summary>بيولّد ملف التقرير المطلوب من نفس بيانات الشاشات — مفيش مسار طباعة تاني.</summary>
    private async Task<string?> GenerateAsync(ReportDelivery delivery)
    {
        var today = _clock.Today;
        var from = delivery.Frequency == "monthly" ? new DateOnly(today.Year, today.Month, 1).AddMonths(-1)
            : delivery.Frequency == "weekly" ? today.AddDays(-7)
            : today;
        var to = delivery.Frequency == "monthly" ? new DateOnly(today.Year, today.Month, 1).AddDays(-1) : today;

        var sections = await SectionsAsync(delivery.ReportKey, from, to);
        if (sections.Count == 0) return null;
        var header = await BuildHeaderAsync();
        var subtitle = $"{from:dd/MM/yyyy} — {to:dd/MM/yyyy}";
        return delivery.Format == "xlsx"
            ? ReportExporter.Excel(delivery.Title, subtitle, sections, header)
            : ReportExporter.Pdf(delivery.Title, subtitle, sections, header);
    }

    private async Task<IReadOnlyList<ExportSection>> SectionsAsync(string key, DateOnly from, DateOnly to)
    {
        var header = await BuildHeaderAsync();
        switch (key)
        {
            case "owner":
            {
                var dashboard = await _insights.OwnerDashboardAsync();
                return new[]
                {
                    new ExportSection("أرقام الشهر",
                        new[] { new ExportColumn("البند", 2f), new ExportColumn("القيمة", 1f, true) },
                        dashboard.Numbers.Select(n => new[] { n.Title, n.Value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture) }).ToList(),
                        Array.Empty<string>())
                };
            }
            case "cash":
            {
                var forecast = await _insights.CashForecastAsync();
                return new[]
                {
                    new ExportSection("توقع الكاش",
                        new[]
                        {
                            new ExportColumn("الأسبوع", 1.2f), new ExportColumn("تحصيل", 1f, true),
                            new ExportColumn("موردين", 1f, true), new ExportColumn("رواتب", 1f, true),
                            new ExportColumn("الصافي", 1f, true)
                        },
                        forecast.Weeks.Select(w => new[]
                        {
                            w.Label, w.ReceivablesIn.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), w.PayablesOut.ToString("N2", System.Globalization.CultureInfo.InvariantCulture),
                            w.PayrollOut.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), w.Net.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)
                        }).ToList(), Array.Empty<string>())
                };
            }
            case "supplierAging":
            {
                var aging = await _insights.SupplierAgingAsync();
                return new[]
                {
                    new ExportSection("أعمار ديون الموردين",
                        new[] { new ExportColumn("المورد", 2f), new ExportColumn("الإجمالي", 1f, true),
                            new ExportColumn("متأخر", 1f, true) },
                        aging.Rows.Select(r => new[] { r.Supplier, r.Total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), r.Late.ToString("N2", System.Globalization.CultureInfo.InvariantCulture) }).ToList(),
                        Array.Empty<string>())
                };
            }
            case "onTime":
            {
                var onTime = await _insights.OnTimeDeliveryAsync(from, to);
                return new[]
                {
                    new ExportSection("الالتزام بالتسليم",
                        new[] { new ExportColumn("القسم", 1.5f), new ExportColumn("مسلَّم", .8f, true),
                            new ExportColumn("في الوقت", .8f, true), new ExportColumn("النسبة", .8f, true) },
                        onTime.Departments.Select(d => new[]
                        {
                            d.Department, d.Delivered.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), d.OnTime.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), d.OnTimePct.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        }).ToList(), new[] { $"الإجمالي {onTime.OnTimePct:0.0}٪" })
                };
            }
            case "departments":
            {
                var departments = await _insights.DepartmentsAsync(from, to);
                return new[]
                {
                    new ExportSection("أداء الأقسام",
                        new[] { new ExportColumn("القسم", 1.5f), new ExportColumn("تكلفة القطعة", 1f, true),
                            new ExportColumn("الهالك", .8f, true), new ExportColumn("الكفاءة", .8f, true) },
                        departments.Rows.Select(r => new[]
                        {
                            r.DepartmentTitle, r.CostPerPiece.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), r.WastePct.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                            r.EfficiencyPct.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                        }).ToList(), Array.Empty<string>())
                };
            }
            case "topItems":
            {
                var items = await _insights.TopItemsAsync(from, to);
                return new[]
                {
                    new ExportSection("الأصناف الأكثر ربحًا",
                        new[] { new ExportColumn("الصنف", 2f), new ExportColumn("الربح", 1f, true),
                            new ExportColumn("الهامش", .8f, true) },
                        items.Rows.Select(r => new[] { r.Name, r.Profit.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), r.MarginPct.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) })
                            .ToList(), Array.Empty<string>())
                };
            }
            default:
            {
                var snapshot = await _insights.DailyOpsAsync();
                return new[]
                {
                    new ExportSection("مؤشرات الورشة",
                        new[] { new ExportColumn("البند", 2f), new ExportColumn("القيمة", 1f, true) },
                        new[]
                        {
                            new[] { "قطع دخلت", snapshot.EnteredPieces.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) },
                            new[] { "قطع خرجت", snapshot.ExitedPieces.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) },
                            new[] { "عمال حاضرين", snapshot.PresentWorkers.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) },
                            new[] { "أوامر متأخرة", snapshot.LateOrders.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) }
                        }, Array.Empty<string>())
                };
            }
        }
    }

    private static string FrequencyLabel(string frequency) => frequency switch
    {
        "daily" => "كل يوم",
        "weekly" => "كل أسبوع",
        _ => "كل شهر"
    };

    private static string ChannelLabel(string channel) => channel switch
    {
        "whatsapp" => "واتساب",
        "folder" => "فولدر",
        _ => "إيميل"
    };

    private static string StatusLabel(string? status) => status switch
    {
        "ok" => "اتبعت",
        "failed" => "فشل",
        "needs-config" => "محتاج إعداد",
        _ => "لسه ماشتغلش"
    };
}
