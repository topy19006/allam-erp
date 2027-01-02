using AllamErp.Application.Services.Insights;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// التقارير التحليلية (القسم ٩) اللي كانت موجودة كشاشات ومش موجودة في فهرس التقارير خالص:
/// لوحة المالك، توقع الكاش، أعمار ديون الموردين، التكلفة الفعلية للقطعة، الالتزام بالتسليم،
/// استهلاك الخامات، الخطط مقابل التنفيذ، أداء الأقسام، الأصناف الأكثر ربحًا، فقد المبيعات،
/// الشراء مقابل الاستهلاك، سنة بسنة، ومؤشرات الورشة اليومية.
/// كلها بتقرأ من نفس الخدمة اللي الشاشة بتقرأ منها، فالأرقام في التصدير = الأرقام على الشاشة.
/// </summary>
public sealed partial class ReportBuilder
{
    private ReportsInsightsService Insights => new(_db, _clock);

    private async Task<IReadOnlyList<ExportSection>> OwnerAsync(CancellationToken ct)
    {
        var report = await Insights.OwnerDashboardAsync(ct);
        var numbers = report.Numbers.Select(n => (IReadOnlyList<string>)new[]
        {
            n.Title, Money(n.Value), Money(n.Previous), n.DeltaLabel
        }).ToList();
        var late = report.LateOrderList.Select(o => (IReadOnlyList<string>)new[]
        {
            o.OrderNumber, o.Customer, Count(o.Qty), Date(o.DueDate), o.DaysLate.ToString("N0", Culture)
        }).ToList();
        var alerts = report.Alerts.Select(a => (IReadOnlyList<string>)new[] { a.Kind, a.Title, a.Detail }).ToList();

        return new[]
        {
            Section("أرقام الشهر مقابل الشهر اللي فات",
                new[] { ("البند", 2.2f, false), ("الشهر", 1.3f, true), ("السابق", 1.3f, true), ("التغيير", 1.2f, false) },
                numbers, report.MonthLabel + " مقابل " + report.PreviousMonthLabel),
            Section("أوامر متأخرة",
                new[] { ("الأمر", 1.3f, false), ("العميل", 2f, false), ("الكمية", 0.9f, true), ("الاستحقاق", 1.1f, false), ("أيام تأخير", 1f, true) },
                OrEmpty(late, 5, "مفيش أوامر متأخرة")),
            Section("تنبيهات",
                new[] { ("النوع", 1f, false), ("التنبيه", 2.4f, false), ("التفصيل", 3f, false) },
                OrEmpty(alerts, 3, "مفيش تنبيهات"))
        };
    }

    private async Task<IReadOnlyList<ExportSection>> CashAsync(CancellationToken ct)
    {
        var report = await Insights.CashForecastAsync(null, 4, ct);
        var rows = report.Weeks.Select(w => (IReadOnlyList<string>)new[]
        {
            w.Label, Date(w.From), Date(w.To), Money(w.ReceivablesIn), Money(w.PayablesOut), Money(w.PayrollOut),
            Money(w.RentOut), Money(w.TaxesOut), Money(w.TotalOut), Money(w.Net)
        }).ToList();

        return new[]
        {
            Section("توقع الكاش لأربع أسابيع",
                new[] { ("الأسبوع", 1.2f, false), ("من", 1f, false), ("إلى", 1f, false), ("تحصيلات", 1.2f, true), ("موردين", 1.2f, true), ("أجور", 1.1f, true), ("إيجار", 1f, true), ("ضرائب", 1f, true), ("إجمالي خارج", 1.2f, true), ("الصافي", 1.2f, true) },
                rows,
                $"الرصيد الافتتاحي {Money(report.OpeningBalance)}",
                $"داخل {Money(report.TotalIn)} — خارج {Money(report.TotalOut)}",
                $"الرصيد المتوقع {Money(report.ClosingBalance)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> SupplierAgingAsync(CancellationToken ct)
    {
        var report = await Insights.SupplierAgingAsync(null, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Supplier, string.IsNullOrWhiteSpace(r.Phone) ? "—" : r.Phone!, Money(r.Current), Money(r.DueSoon),
            Money(r.Late), Money(r.Older), Money(r.Undocumented), Money(r.Total), Money(r.SuggestedWeekly),
            r.OldestDays?.ToString("N0", Culture) ?? "—", r.Plan
        }).ToList();

        return new[]
        {
            Section("أعمار ديون الموردين",
                new[] { ("المورد", 2.2f, false), ("الهاتف", 1.1f, false), ("غير مستحق", 1f, true), ("متأخر 1–30", 1f, true), ("متأخر 31–90", 1f, true), ("أقدم من 90", 1f, true), ("بدون مستند", 1.1f, true), ("الإجمالي", 1.2f, true), ("سداد أسبوعي", 1.2f, true), ("أقدم فاتورة مفتوحة", 1.1f, true), ("الخطة", 1.6f, false) },
                OrEmpty(rows, 11),
                $"الإجمالي {Money(report.Total)}", $"المتأخر {Money(report.TotalLate)}",
                $"متأخر 1–30 {Money(report.TotalDueSoon)}",
                $"بدون مستند {Money(report.UndocumentedTotal)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> OrderCostAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await Insights.OrderActualCostAsync(from, to, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.OrderNumber, r.Customer, string.IsNullOrWhiteSpace(r.Product) ? "—" : r.Product!, Count(r.Qty),
            Count(r.DeliveredQty), Money(r.MaterialCost), Money(r.LabourCost), Money(r.PrintingCost), Money(r.WasteCost),
            Money(r.ActualTotal), Money(r.ActualPerPiece), Money(r.EstimatedPerPiece), Money(r.SalePerPiece),
            Pct(r.MarginPct), Pct(r.VariancePct)
        }).ToList();

        return new[]
        {
            Section("التكلفة الفعلية للقطعة لكل أمر",
                new[] { ("الأمر", 1.1f, false), ("العميل", 1.6f, false), ("الصنف", 1.4f, false), ("الكمية", 0.8f, true), ("مسلّم", 0.8f, true), ("خامات", 1f, true), ("عمالة", 1f, true), ("طباعة", 1f, true), ("هالك", 0.9f, true), ("التكلفة", 1.1f, true), ("تكلفة القطعة (على المطلوب)", 1.1f, true), ("المقدّر", 1f, true), ("سعر البيع", 1f, true), ("الهامش", 0.8f, true), ("الفرق", 0.8f, true) },
                rows,
                $"إجمالي التكلفة {Money(report.TotalActual)}",
                $"متوسط تكلفة القطعة {Money(report.AvgPerPiece)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> OnTimeAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await Insights.OnTimeDeliveryAsync(from, to, ct);
        var months = report.Months.Select(m => (IReadOnlyList<string>)new[]
        {
            m.MonthLabel, Count(m.Delivered), Count(m.OnTime), Pct(m.OnTimePct), m.AvgDelayDays.ToString("0.0", Culture)
        }).ToList();
        var departments = report.Departments.Select(d => (IReadOnlyList<string>)new[]
        {
            d.Department, Count(d.Delivered), Count(d.OnTime), Pct(d.OnTimePct), d.AvgDelayDays.ToString("0.0", Culture)
        }).ToList();
        var reasons = report.Reasons.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Reason, Count(r.Count), Count(r.Days)
        }).ToList();

        return new[]
        {
            Section("الالتزام بالتسليم شهر بشهر",
                new[] { ("الشهر", 1.2f, false), ("مسلّم", 0.9f, true), ("في الوقت", 1f, true), ("النسبة", 1f, true), ("متوسط التأخير", 1.2f, true) },
                months,
                $"{Count(report.Delivered)} أمر مسلّم", $"في الوقت {Pct(report.OnTimePct)}",
                $"متوسط التأخير {report.AvgDelayDays:0.0} يوم — أسوأ تأخير {Count(report.WorstDelayDays)} يوم"),
            Section("الالتزام لكل قسم",
                new[] { ("القسم", 1.6f, false), ("مسلّم", 0.9f, true), ("في الوقت", 1f, true), ("النسبة", 1f, true), ("متوسط التأخير", 1.2f, true) },
                OrEmpty(departments, 5)),
            Section("أسباب التأخير",
                new[] { ("السبب", 2.4f, false), ("مرات", 0.9f, true), ("أيام", 0.9f, true) },
                OrEmpty(reasons, 3))
        };
    }

    private async Task<IReadOnlyList<ExportSection>> MaterialUseAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await Insights.MaterialConsumptionAsync(from, to, ct);
        var orders = report.Orders.Select(o => (IReadOnlyList<string>)new[]
        {
            o.OrderNumber, o.Customer, Count(o.Qty), Qty(o.PrintedM2), Money(o.IssuedValue), Money(o.ValuePerPiece)
        }).ToList();
        var totals = report.Totals.Select(t => (IReadOnlyList<string>)new[]
        {
            t.ItemName, string.IsNullOrWhiteSpace(t.Unit) ? "—" : t.Unit!, Qty(t.IssuedQty), Money(t.IssuedValue),
            t.EstimatedQty is { } estimate ? Qty(estimate) : "—", Qty(t.PrintedM2),
            t.PerM2 is { } perM2 ? Qty(perM2) : "—"
        }).ToList();

        return new[]
        {
            Section("استهلاك الخامات لكل أمر",
                new[] { ("الأمر", 1.2f, false), ("العميل", 2f, false), ("الكمية", 0.9f, true), ("متر مطبوع", 1.1f, true), ("قيمة الصرف", 1.2f, true), ("قيمة القطعة", 1.1f, true) },
                orders, $"إجمالي قيمة الخامات {Money(report.TotalValue)}"),
            Section("إجمالي الاستهلاك لكل خامة",
                new[] { ("الخامة", 2.2f, false), ("الوحدة", 0.9f, false), ("مصروف", 1f, true), ("القيمة", 1.2f, true), ("المقدّر", 1f, true), ("متر مطبوع", 1.1f, true), ("لكل متر", 1f, true) },
                OrEmpty(totals, 7))
        };
    }

    private async Task<IReadOnlyList<ExportSection>> PlanAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await Insights.PlanVsActualAsync(from, to, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Stage, Count(r.PlannedQty), Count(r.ActualQty), Count(r.Orders), Pct(r.AdherencePct)
        }).ToList();

        return new[]
        {
            Section("الخطط مقابل التنفيذ",
                new[] { ("المرحلة", 2f, false), ("المخطط", 1f, true), ("الفعلي", 1f, true), ("أوامر", 0.9f, true), ("الالتزام", 1f, true) },
                OrEmpty(rows, 5),
                $"الالتزام العام {Pct(report.OverallAdherencePct)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> DepartmentsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await Insights.DepartmentsAsync(from, to, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.DepartmentTitle, Count(r.Orders), Count(r.Qty), Money(r.CostPerPiece), Pct(r.WastePct),
            Pct(r.EfficiencyPct), Count(r.LateOrders), Money(r.Revenue), Pct(r.MarginPct)
        }).ToList();

        return new[]
        {
            Section("أداء الأقسام جنب بعض",
                new[] { ("القسم", 1.6f, false), ("أوامر", 0.8f, true), ("كمية", 0.9f, true), ("تكلفة القطعة (على المطلوب)", 1.1f, true), ("هالك", 0.8f, true), ("كفاءة", 0.8f, true), ("متأخر", 0.8f, true), ("إيراد", 1.2f, true), ("هامش", 0.8f, true) },
                OrEmpty(rows, 9))
        };
    }

    private async Task<IReadOnlyList<ExportSection>> TopItemsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await Insights.TopItemsAsync(from, to, 50, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Sku, r.Name, Qty(r.Qty), Money(r.Revenue), Money(r.Cost), Money(r.Profit), Pct(r.MarginPct),
            r.SellsWellLowMargin ? "بيتباع كتير وهامشه ضعيف" : "طبيعي"
        }).ToList();

        return new[]
        {
            Section("الأصناف الأكثر ربحًا",
                new[] { ("الكود", 1f, false), ("الصنف", 2.2f, false), ("كمية", 0.9f, true), ("إيراد", 1.2f, true), ("تكلفة", 1.2f, true), ("ربح", 1.2f, true), ("الهامش", 0.8f, true), ("ملاحظة", 1.6f, false) },
                OrEmpty(rows, 8),
                $"الإيراد {Money(report.TotalRevenue)}", $"الربح {Money(report.TotalProfit)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> LostSalesAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await Insights.LostSalesAsync(from, to, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Kind, r.Reference, r.Party, r.Reason, Money(r.Value), Date(r.Date)
        }).ToList();
        var kinds = report.ByKind.Select(pair => (IReadOnlyList<string>)new[] { pair.Key, Money(pair.Value) }).ToList();

        return new[]
        {
            Section("فقد المبيعات",
                new[] { ("النوع", 1.2f, false), ("المستند", 1.3f, false), ("الطرف", 1.8f, false), ("السبب", 2f, false), ("القيمة", 1.2f, true), ("التاريخ", 1f, false) },
                OrEmpty(rows, 6), $"إجمالي الفقد {Money(report.TotalValue)}"),
            Section("الفقد حسب النوع",
                new[] { ("النوع", 2f, false), ("القيمة", 1.3f, true) },
                OrEmpty(kinds, 2))
        };
    }

    private async Task<IReadOnlyList<ExportSection>> PurchaseUseAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var report = await Insights.PurchaseVsConsumptionAsync(from, to, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Sku, r.Item, string.IsNullOrWhiteSpace(r.Unit) ? "—" : r.Unit!, Qty(r.Purchased), Qty(r.Consumed),
            Qty(r.Difference), Pct(r.DifferencePct), Money(r.Value), r.IsLeak ? "تسريب محتمل" : "طبيعي"
        }).ToList();

        return new[]
        {
            Section("الشراء مقابل الاستهلاك",
                new[] { ("الكود", 1f, false), ("الصنف", 2.2f, false), ("الوحدة", 0.9f, false), ("مشتريات", 1f, true), ("مستهلك", 1f, true), ("الفرق", 1f, true), ("النسبة", 0.9f, true), ("القيمة", 1.2f, true), ("ملاحظة", 1.4f, false) },
                OrEmpty(rows, 9),
                $"مشتريات {Money(report.TotalPurchasedValue)} — مستهلك {Money(report.TotalConsumedValue)}")
        };
    }

    private async Task<IReadOnlyList<ExportSection>> YearOverYearAsync(CancellationToken ct)
    {
        var report = await Insights.YearOverYearAsync(null, null, ct);
        var rows = report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Label, Money(r.ThisYear), Money(r.LastYear), Money(r.Diff),
            r.NewBaseline ? "جديد" : Pct(r.DiffPct)
        }).ToList();
        var trend = report.Trend.Select(t => (IReadOnlyList<string>)new[]
        {
            t.MonthLabel, Money(t.ThisYear), Money(t.LastYear)
        }).ToList();

        return new[]
        {
            Section($"{report.MonthName} {report.Year} مقابل {report.PreviousYear}",
                new[] { ("البند", 2.2f, false), ("السنة", 1.3f, true), ("السابقة", 1.3f, true), ("الفرق", 1.2f, true), ("النسبة", 1f, true) },
                OrEmpty(rows, 5)),
            Section("الاتجاه الشهري",
                new[] { ("الشهر", 1.4f, false), ("السنة", 1.3f, true), ("السابقة", 1.3f, true) },
                OrEmpty(trend, 3))
        };
    }

    private async Task<IReadOnlyList<ExportSection>> DailyOpsAsync(CancellationToken ct)
    {
        var report = await Insights.DailyOpsAsync(null, ct);
        var stages = report.Stages.Select(s => (IReadOnlyList<string>)new[]
        {
            s.Stage, Count(s.InQty), Count(s.OutQty), s.AvgMinutesPerPiece.ToString("0.0", Culture), Count(s.Workers)
        }).ToList();
        var numbers = new List<IReadOnlyList<string>>
        {
            new[] { "قطع داخلة النهاردة", Count(report.EnteredPieces) },
            new[] { "قطع خارجة النهاردة", Count(report.ExitedPieces) },
            new[] { "متوسط دقايق المرحلة", report.AvgStageMinutes.ToString("0.0", Culture) },
            new[] { "عمال حاضرين", $"{Count(report.PresentWorkers)} من {Count(report.TotalWorkers)}" },
            new[] { "أوامر متأخرة", Count(report.LateOrders) },
            new[] { "أوامر مستحقة النهاردة", Count(report.OrdersDueToday) },
            new[] { "مبيعات النهاردة", Money(report.TodaySales) },
            new[] { "تحصيلات النهاردة", Money(report.TodayCollections) }
        };

        return new[]
        {
            Section($"مؤشرات {Date(report.Today)}",
                new[] { ("المؤشر", 2.4f, false), ("القيمة", 1.6f, true) },
                numbers),
            Section("حركة المراحل النهاردة",
                new[] { ("المرحلة", 1.8f, false), ("داخل", 0.9f, true), ("خارج", 0.9f, true), ("دقيقة/قطعة", 1.1f, true), ("عمال", 0.8f, true) },
                OrEmpty(stages, 5))
        };
    }
}
