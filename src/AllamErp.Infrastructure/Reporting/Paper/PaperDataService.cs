using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// باني الورق من البيانات الحقيقية: كل مستند بيتجمّع من سجلات قاعدة البيانات ومفاتيح الإعدادات
/// (company.* و doc.*)، والقوالب نفسها اللي البوابة بتقيسها — يعني الورق اللي بيطلع من الشاشة
/// هو نفسه اللي اتقيس عليه الحبر والصفحة.
/// </summary>
public sealed class PaperDataService
{
    private readonly IAppDbContext _db;
    private readonly PaperSettings _settings;

    public PaperDataService(IAppDbContext db, PaperSettings settings)
    {
        _db = db;
        _settings = settings;
    }

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string D(DateOnly? date) => date is { } value ? D(value) : "—";
    private static string M(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
    private static string Q(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static string P(decimal pct) => pct.ToString("0.#", CultureInfo.InvariantCulture) + "%";

    private static PaperTable Table(PaperColumn[] columns, params string[][] rows) =>
        new(columns, rows.Select(r => (IReadOnlyList<string>)r).ToList());

    private static PaperTable Table(PaperColumn[] columns, IEnumerable<string[]> rows) =>
        new(columns, rows.Select(r => (IReadOnlyList<string>)r).ToList());

    private static string StatusLabel(string status) => status switch
    {
        "draft" => "مسودة",
        "posted" => "مرحّل",
        "new" => "جديد",
        "in_progress" => "شغّال",
        "inprogress" => "شغّال",
        "done" or "completed" => "خلص",
        "pending" => "مستني",
        "cancelled" or "canceled" => "ملغي",
        "prep" => "تحضير",
        "printing" => "طباعة",
        "closed" => "مقفول",
        _ => status
    };

    // ===== ٠١ — الفاتورة الضريبية =====

    public async Task<InvoicePaperModel?> InvoiceAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .Include(i => i.Payments)
            .FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return null;

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);

        string? orderNo = null;
        DateOnly? deliveryDate = null;
        if (invoice.ProductionOrderId is { } orderId)
        {
            var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
            orderNo = order?.OrderNumber;
            deliveryDate = order?.DeliveryDate ?? order?.DueDate;
        }
        else if (invoice.PrintingJobId is { } jobId)
        {
            orderNo = await _db.PrintingJobs.AsNoTracking().Where(j => j.Id == jobId)
                .Select(j => j.JobNumber).FirstOrDefaultAsync(cancellationToken);
        }

        var lines = invoice.Lines
            .OrderBy(l => l.LineNo)
            .Select(l => new PaperLine(string.IsNullOrWhiteSpace(l.Description) ? "—" : l.Description!, l.Qty, l.UnitPrice, l.Total))
            .ToList();

        var paid = invoice.Payments.Count > 0 ? invoice.Payments.Sum(p => p.Amount) : invoice.PaidAmount;

        // سجل الحركات: كل دفعة (دائن) والرصيد بعدها.
        var paymentRows = new List<InvoicePaymentRow>();
        var running = invoice.Total;
        foreach (var payment in invoice.Payments.OrderBy(p => p.PaymentDate).ThenBy(p => p.Id))
        {
            running -= payment.Amount;
            var statement = payment.Method switch
            {
                "cash" => "دفعة — نقدي",
                "bank" => "دفعة — تحويل بنكي",
                "cheque" => "دفعة — شيك",
                _ => $"دفعة — {payment.Method}"
            };
            paymentRows.Add(new InvoicePaymentRow(payment.PaymentDate, statement, payment.Reference,
                0m, payment.Amount, running));
        }

        return new InvoicePaperModel(
            await _settings.CompanyAsync(cancellationToken),
            invoice.InvoiceNumber,
            invoice.InvoiceDate,
            invoice.DueDate,
            customer?.Name ?? "—",
            customer?.TaxRegNo,
            customer?.Phone,
            customer?.Address,
            orderNo,
            lines,
            invoice.Subtotal,
            invoice.VatRatePct,
            invoice.VatAmount,
            invoice.Total,
            paid,
            Tafqeet.Amount(invoice.Total),
            await _settings.TextAsync("doc.invoice.texts.terms", cancellationToken),
            await _settings.SignaturesAsync("invoice", cancellationToken),
            await _settings.FooterAsync(cancellationToken),
            CustomerCode: customer?.Code,
            QtyTotal: (int)Math.Round(invoice.Lines.Sum(l => l.Qty)),
            Note: invoice.Status == "posted" ? "من تسجيل الفاتورة — معلم مكتملة وفي انتظار التحصيل" : "مسودة — لم تُرحّل بعد",
            DeliveryPlace: customer?.DeliveryAddress ?? customer?.Address,
            DeliveryDate: deliveryDate,
            Cartons: null,
            DeliveryRep: customer?.DeliveryContactName,
            Payments: paymentRows,
            IssuedBy: null);
    }

    // ===== ٠٢ — أمر الشغل =====

    public async Task<WorkOrderPaperModel?> WorkOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == order.CustomerId, cancellationToken);

        var stages = await _db.OrderStageProgress.AsNoTracking()
            .Where(p => p.ProductionOrderId == orderId)
            .Include(p => p.Stage)
            .OrderBy(p => p.Stage!.SortOrder)
            .ToListAsync(cancellationToken);

        var current = stages.LastOrDefault(s => s.QtyCompleted > 0);
        var next = stages.FirstOrDefault(s => s.Status is not ("done" or "completed"));
        var done = stages.Count(s => s.Status is "done" or "completed");

        var costLines = await _db.OrderCostLines.AsNoTracking()
            .Where(c => c.ProductionOrderId == orderId && c.ItemId != null)
            .ToListAsync(cancellationToken);
        var itemIds = costLines.Select(c => c.ItemId!.Value).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.Name, cancellationToken);

        var operations = Table(new[]
        {
            new PaperColumn("#", 26, true),
            new PaperColumn("العملية", 150),
            new PaperColumn("مكتمل", 60, true),
            new PaperColumn("الحالة", 70),
            new PaperColumn("من", 70, true),
            new PaperColumn("إلى", 70, true)
        }, stages.Select((s, index) => new[]
        {
            (index + 1).ToString(CultureInfo.InvariantCulture),
            s.Stage?.Name ?? "—",
            Q(s.QtyCompleted),
            StatusLabel(s.Status),
            D(s.StartDate),
            D(s.EndDate)
        }));

        var materials = Table(new[]
        {
            new PaperColumn("الخامة", 200),
            new PaperColumn("الكمية", 70, true),
            new PaperColumn("التقديري", 80, true)
        }, costLines.Select(c => new[]
        {
            items.TryGetValue(c.ItemId!.Value, out var itemName) ? itemName : "—",
            Q(c.Qty),
            M(c.Estimated)
        }));

        var facts = Table(new[]
        {
            new PaperColumn("البند", 120),
            new PaperColumn("التفاصيل", 380)
        },
            new[] { "العميل", customer?.Name ?? "—" },
            new[] { "المنتج", order.ProductName ?? "—" },
            new[] { "طريقة الإنتاج", order.ProductionMode == "cmt" ? "خياطة لحساب الغير (CMT)" : order.ProductionMode },
            new[] { "الكمية", Q(order.Qty) },
            new[] { "سعر البيع", M(order.SalePrice) },
            new[] { "تاريخ الأمر", D(order.OrderDate) },
            new[] { "التسليم", D(order.DeliveryDate ?? order.DueDate) });

        return new WorkOrderPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            order.OrderNumber,
            order.OrderDate,
            order.DeliveryDate ?? order.DueDate,
            customer?.Name ?? "—",
            order.ProductName,
            new PaperStrip(new (string, string)[]
            {
                ("الكمية", Q(order.Qty) + " قطعة"),
                ("المرحلة", current?.Stage?.Name ?? StatusLabel(order.Status)),
                ("المسؤول", next?.Stage?.Name ?? "—"),
                ("المراحل المكتملة", $"{done} من {stages.Count}")
            }),
            facts,
            operations,
            materials,
            order.PaymentTermsNote,
            await _settings.SignaturesAsync("workorder", cancellationToken),
            await _settings.FooterAsync(cancellationToken));
    }

    // ===== ٠٣أ — كارت سلك سكرين =====

    public async Task<DepartmentCardPaperModel?> SilkCardAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking()
            .Include(j => j.Colors)
            .Include(j => j.Sizes)
            .Include(j => j.FabricColors)
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return null;

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == job.CustomerId, cancellationToken);

        var design = job.DesignId is { } designId
            ? await _db.Designs.AsNoTracking().FirstOrDefaultAsync(d => d.Id == designId, cancellationToken)
            : null;

        // الكارت بيطبع الرسمة نفسها: الصورة بتتقري دايمًا، والفيلم بيطلع منها بالحجم الحقيقي ١:١.
        // إعداد «doc.silk.show_art» بقى مش لازم — الصورة هي أصل الشغل مش زينة.
        var designImage = design is null ? null : TryReadImage(design.FilePath);

        // مقاس ورق الفيلم: A3 صفحة واحدة (الافتراضي) أو A4 × 2 — والمقياس ١٠٠٪ في الحالتين.
        var film = FilmSettings.Parse(
            await _settings.TextAsync("doc.silk.film_paper", "A3", cancellationToken));

        var designPaper = design is null
            ? null
            : new CardDesignPaper(
                designImage,
                design.Name, design.Code, design.Version,
                design.ApprovedAt is { } approved ? D(approved) : null,
                $"{design.WidthCm:0.#} × {design.HeightCm:0.#} سم",
                design.ColorCount, design.Placement, LineArtOnly: designImage is null,
                (float)design.WidthCm * 10f, (float)design.HeightCm * 10f);

        // قاعدة المصنع: الأسود آخر لون — والترتيب بيتحسب هنا كمان عشان الكارت يطلع صح
        // حتى لو الألوان اتسجلت بترتيب قديم. الإعداد بيقفل القاعدة لو الشغلانة عايزة غير كده.
        var blackLast = await _settings.BoolAsync(SettingKeys.SilkBlackLast, true, cancellationToken);
        var orderedColors = blackLast
            ? AllamErp.Domain.Common.SilkPressOrder.Apply(job.Colors, c => c.ColorName, c => c.PrintOrder)
            : job.Colors.OrderBy(c => c.PrintOrder).ToList();

        var colorRows = orderedColors.Select((c, index) => new[]
        {
            c.ColorName,
            (blackLast ? index + 1 : c.PrintOrder).ToString(CultureInfo.InvariantCulture),
            string.IsNullOrWhiteSpace(c.InkType) ? (job.InkType ?? "—") : c.InkType!,
            string.IsNullOrWhiteSpace(c.ScreenNo) ? "—" : c.ScreenNo!
        }).ToList();

        var colors = Table(new[]
        {
            new PaperColumn("اللون المطبوع", 160),
            new PaperColumn("الترتيب", 60, true),
            new PaperColumn("نوع الحبر", 110),
            new PaperColumn("الشبلونة", 90, true)
        }, colorRows);

        var fabricRows = job.FabricColors.OrderBy(f => f.PrintOrder).Select(f => new[]
        {
            f.FabricColorName,
            f.PrintOrder.ToString(CultureInfo.InvariantCulture),
            string.IsNullOrWhiteSpace(f.Notes) ? "—" : f.Notes!
        }).ToList();
        if (fabricRows.Count == 0) fabricRows.Add(new[] { "—", "—", "—" });

        var fabrics = Table(new[]
        {
            new PaperColumn("لون الخام", 200),
            new PaperColumn("الترتيب", 60, true),
            new PaperColumn("ملاحظة", 160)
        }, fabricRows);

        var sizes = Table(new[]
        {
            new PaperColumn("المقاس", 90),
            new PaperColumn("مطلوب", 70, true),
            new PaperColumn("مطبوع", 70, true),
            new PaperColumn("تالف", 70, true),
            new PaperColumn("توقيع", 120)
        }, job.Sizes.OrderBy(s => s.SizeName).Select(s => new[]
        {
            s.SizeName, Q(s.QtyRequired), Q(s.QtyPrinted), Q(s.DefectQty), ""
        }));

        var machine = Table(new[]
        {
            new PaperColumn("الإعداد", 150),
            new PaperColumn("القيمة", 300)
        },
            new[] { "نوع الحبر", job.InkType ?? "—" },
            new[] { "عدد الشبلونات", job.ScreensCount.ToString(CultureInfo.InvariantCulture) },
            new[] { "عدد الألوان", job.ColorsCount.ToString(CultureInfo.InvariantCulture) },
            new[] { "درجة الشبكة", job.MeshCount?.ToString(CultureInfo.InvariantCulture) ?? "—" },
            new[] { "حرارة التجفيف", job.DryerTemp is { } temp ? temp.ToString(CultureInfo.InvariantCulture) + "°" : "—" },
            new[] { "مكان الطباعة", job.PrintLocation ?? "—" },
            new[] { "الأفلام جاهزة", job.FilmReady ? "أيوه" : "لأ" },
            new[] { "الشبلونات جاهزة", job.ScreensReady ? "أيوه" : "لأ" });

        var runs = Table(new[]
        {
            new PaperColumn("التاريخ", 80, true),
            new PaperColumn("المشوار", 130),
            new PaperColumn("داخل", 60, true),
            new PaperColumn("سليم", 60, true),
            new PaperColumn("تالف", 60, true),
            new PaperColumn("توقيع", 110)
        }, (await _db.PrintingStageLogs.AsNoTracking()
                .Where(l => l.JobId == jobId)
                .OrderBy(l => l.WorkDate)
                .Take(8)
                .ToListAsync(cancellationToken))
            .Select(l => new[]
            {
                D(l.WorkDate), l.Stage, l.QtyIn.ToString(CultureInfo.InvariantCulture),
                l.QtyOut.ToString(CultureInfo.InvariantCulture), l.QtyDefect.ToString(CultureInfo.InvariantCulture), ""
            }));

        var checks = await ChecksTableAsync("doc.silk.checks",
            new[] { "السلك", "اللون", "التثبيت", "العدد", "التالف" }, cancellationToken);

        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(job.Notes)) notes.Add(job.Notes!);
        if (job.ProductionOrderId is { } relatedOrderId)
        {
            var related = await _db.ProductionOrders.AsNoTracking().Where(o => o.Id == relatedOrderId)
                .Select(o => o.OrderNumber).FirstOrDefaultAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(related)) notes.Add($"أمر مرتبط: {related}");
        }

        if (customer is not null) notes.Add($"العميل: {customer.Name}");

        return new DepartmentCardPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            await _settings.TextAsync("doc.silk.dept_name", "سلك سكرين", cancellationToken) ?? "سلك سكرين",
            "SS",
            job.JobNumber,
            job.CreatedAt == default ? DateOnly.FromDateTime(DateTime.Today) : DateOnly.FromDateTime(job.CreatedAt.ToLocalTime()),
            new PaperStrip(new (string, string)[]
            {
                ("المطلوب", Q(job.QtyRequired) + " قطعة"),
                ("المطبوع", Q(job.QtyPrinted)),
                ("التالف", Q(job.DefectQty)),
                ("الحالة", StatusLabel(job.Status))
            }),
            designPaper,
            new[] { colors, fabrics, sizes, machine, runs },
            checks,
            notes.Count == 0 ? null : string.Join(" · ", notes),
            await _settings.SignaturesAsync("silk", cancellationToken),
            await _settings.FooterAsync(cancellationToken),
            BlockTitles: new[] { "لون الخام والألوان المطبوعة", "الألوان والخامات", "المقاسات", "إعداد الماكينة", "سجل المشاوير" },
            FilmColors: orderedColors.Select(c => c.ColorName).ToList(),
            Film: film,
            FilmMesh: job.MeshCount?.ToString(CultureInfo.InvariantCulture));
    }

    // ===== ٠٣ب — كارت خياطة =====

    public async Task<DepartmentCardPaperModel?> SewingCardAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == order.CustomerId, cancellationToken);

        var stages = await _db.OrderStageProgress.AsNoTracking()
            .Where(p => p.ProductionOrderId == orderId)
            .Include(p => p.Stage)
            .OrderBy(p => p.Stage!.SortOrder)
            .ToListAsync(cancellationToken);

        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId)
            .OrderByDescending(l => l.WorkDate)
            .Take(8)
            .ToListAsync(cancellationToken);
        var stageNames = await _db.ProductionStages.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        var steps = Table(new[]
        {
            new PaperColumn("المرحلة", 150),
            new PaperColumn("مكتمل", 60, true),
            new PaperColumn("الحالة", 70),
            new PaperColumn("من", 70, true),
            new PaperColumn("إلى", 70, true)
        }, stages.Select(s => new[]
        {
            s.Stage?.Name ?? "—", Q(s.QtyCompleted), StatusLabel(s.Status), D(s.StartDate), D(s.EndDate)
        }));

        var pieces = Table(new[]
        {
            new PaperColumn("التاريخ", 80, true),
            new PaperColumn("المرحلة", 130),
            new PaperColumn("سليم", 60, true),
            new PaperColumn("تالف", 60, true),
            new PaperColumn("الأجر", 70, true),
            new PaperColumn("توقيع", 90)
        }, logs.Select(l => new[]
        {
            D(l.WorkDate),
            l.StageId is { } stageId && stageNames.TryGetValue(stageId, out var name) ? name : "—",
            Q(l.QtyGood), Q(l.QtyDefect), M(l.Wage), ""
        }));

        var spec = Table(new[]
        {
            new PaperColumn("المواصفة", 150),
            new PaperColumn("القيمة", 300)
        },
            new[] { "العميل", customer?.Name ?? "—" },
            new[] { "المنتج", order.ProductName ?? "—" },
            new[] { "طريقة الإنتاج", order.ProductionMode == "cmt" ? "خياطة لحساب الغير (CMT)" : order.ProductionMode },
            new[] { "الكمية", Q(order.Qty) },
            new[] { "المسلّم", Q(order.DeliveredQty) },
            new[] { "التسليم", D(order.DeliveryDate ?? order.DueDate) });

        var checks = await ChecksTableAsync("doc.sewing.checks",
            new[] { "المقاس", "الحياكة", "اللون", "النظافة", "الليبل" }, cancellationToken);

        var wage = logs.Sum(l => l.Wage);

        return new DepartmentCardPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            await _settings.TextAsync("doc.sewing.dept_name", "خياطة", cancellationToken) ?? "خياطة",
            "SW",
            order.OrderNumber,
            order.OrderDate,
            new PaperStrip(new (string, string)[]
            {
                ("الكمية", Q(order.Qty) + " قطعة"),
                ("المسلّم", Q(order.DeliveredQty)),
                ("أجر مسجل", M(wage)),
                ("الحالة", StatusLabel(order.Status))
            }),
            null,
            new[] { spec, steps, pieces },
            checks,
            order.PaymentTermsNote,
            await _settings.SignaturesAsync("sewing", cancellationToken),
            await _settings.FooterAsync(cancellationToken));
    }

    // ===== ٠٤ — ورقة التكلفة =====

    public async Task<CostSheetPaperModel?> CostSheetAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return null;

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == order.CustomerId, cancellationToken);

        var costLines = await _db.OrderCostLines.AsNoTracking()
            .Where(c => c.ProductionOrderId == orderId)
            .ToListAsync(cancellationToken);

        var totalCost = costLines.Sum(c => c.Actual > 0 ? c.Actual : c.Estimated);
        var qty = order.Qty <= 0 ? 1 : order.Qty;
        var perPiece = totalCost / qty;
        var revenue = order.SalePrice;
        var profit = revenue - perPiece;
        var margin = revenue <= 0 ? 0m : profit / revenue * 100m;

        var lines = Table(new[]
        {
            new PaperColumn("البند", 170),
            new PaperColumn("الأساس", 90),
            new PaperColumn("الكمية", 60, true),
            new PaperColumn("التقديري", 75, true),
            new PaperColumn("الفعلي", 75, true),
            new PaperColumn("للقطعة", 75, true)
        }, costLines.Select(c =>
        {
            var amount = c.Actual > 0 ? c.Actual : c.Estimated;
            return new[]
            {
                string.IsNullOrWhiteSpace(c.Description) ? c.Category : c.Description!,
                c.Qty > 0 ? "كمية × سعر" : "مبلغ ثابت",
                Q(c.Qty), M(c.Estimated), M(c.Actual), M(amount / qty)
            };
        }));

        var variable = costLines.Where(c => c.Qty > 0).Sum(c => c.Actual > 0 ? c.Actual : c.Estimated) / qty;
        var fixedCost = totalCost - variable * qty;
        var breakEven = revenue - variable > 0 ? fixedCost / (revenue - variable) : 0m;

        var scenarios = Table(new[]
        {
            new PaperColumn("السيناريو", 170),
            new PaperColumn("تكلفة القطعة", 90, true),
            new PaperColumn("الهامش", 80, true),
            new PaperColumn("الفرق", 90, true)
        },
            new[] { "الوضع الحالي", M(perPiece), P(margin), "—" },
            new[] { "لو الخام زاد ١٠٪", M(perPiece * 1.10m), P(Margin(revenue, perPiece * 1.10m)), M(perPiece * 0.10m) },
            new[] { "لو الكمية نزلت ٢٠٪", M(totalCost / (qty * 0.8m)), P(Margin(revenue, totalCost / (qty * 0.8m))), M(totalCost / (qty * 0.8m) - perPiece) },
            new[] { "لو السعر نزل ٥٪", M(perPiece), P(Margin(revenue * 0.95m, perPiece)), M(revenue * 0.05m) });

        return new CostSheetPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            order.OrderNumber,
            order.OrderDate,
            customer?.Name ?? "—",
            order.ProductName ?? "—",
            new PaperStrip(new (string, string)[]
            {
                ("تكلفة القطعة", M(perPiece)),
                ("سعر البيع", M(revenue)),
                ("الربح", M(profit)),
                ("الهامش", P(margin))
            }),
            lines,
            scenarios,
            breakEven > 0 ? $"نقطة التعادل: {Q(Math.Round(breakEven))} قطعة" : null,
            await _settings.SignaturesAsync("costsheet", cancellationToken),
            await _settings.FooterAsync(cancellationToken),
            perPiece);
    }

    private static decimal Margin(decimal revenue, decimal perPiece) =>
        revenue <= 0 ? 0m : (revenue - perPiece) / revenue * 100m;

    // ===== ٠٥ — إذن صرف المخزن =====

    public async Task<WarehouseIssuePaperModel?> WarehouseIssueAsync(int issueId, CancellationToken cancellationToken = default)
    {
        var issue = await _db.MaterialIssues.AsNoTracking()
            .Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == issueId, cancellationToken);
        if (issue is null) return null;

        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == issue.ProductionOrderId, cancellationToken);

        var warehouse = issue.WarehouseId is { } warehouseId
            ? await _db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken)
            : null;

        var itemIds = issue.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i, cancellationToken);

        var balances = issue.WarehouseId is { } wid
            ? await _db.StockBalances.AsNoTracking()
                .Where(b => b.WarehouseId == wid && itemIds.Contains(b.ItemId))
                .ToDictionaryAsync(b => b.ItemId, b => b.Qty, cancellationToken)
            : new Dictionary<int, decimal>();

        var rows = issue.Lines.Select(l =>
        {
            items.TryGetValue(l.ItemId, out var item);
            var after = balances.TryGetValue(l.ItemId, out var balance) ? balance : (decimal?)null;
            var reorder = item?.MinQty ?? 0m;
            return new[]
            {
                item?.Name ?? "—",
                item?.BaseUnit ?? "—",
                Q(l.Qty),
                M(l.UnitCost),
                M(l.TotalCost),
                after is { } qty ? Q(qty) + (reorder > 0 && qty < reorder ? " (تحت الحد)" : "") : "—"
            };
        }).ToList();

        var blankRows = await _settings.IntAsync("doc.store.blank_rows", 3, cancellationToken);
        for (var i = 1; i <= blankRows; i++)
            rows.Add(new[] { $"({i})", "", "", "", "", "" });

        var total = issue.Lines.Sum(l => l.TotalCost);

        return new WarehouseIssuePaperModel(
            await _settings.CompanyAsync(cancellationToken),
            issue.IssueNumber,
            issue.IssueDate,
            warehouse?.NameAr ?? "—",
            order?.OrderNumber,
            await _settings.TextAsync("doc.store.requested_by", "—", cancellationToken) ?? "—",
            await _settings.TextAsync("doc.store.keeper", "أمين المخزن", cancellationToken) ?? "أمين المخزن",
            new PaperStrip(new (string, string)[]
            {
                ("القيمة", M(total)),
                ("أمر الشغل", order?.OrderNumber ?? "—"),
                ("النوع", "صرف"),
                ("التاريخ", D(issue.IssueDate))
            }),
            Table(new[]
            {
                new PaperColumn("الصنف", 190),
                new PaperColumn("الوحدة", 60),
                new PaperColumn("المصروف", 65, true),
                new PaperColumn("سعر الوحدة", 75, true),
                new PaperColumn("الإجمالي", 75, true),
                new PaperColumn("الرصيد بعد", 80, true)
            }, rows),
            issue.CancelReason,
            await _settings.SignaturesAsync("store", cancellationToken),
            await _settings.FooterAsync(cancellationToken),
            total);
    }

    // ===== ٠٦ / ٠٦ب — قسيمة قبض ودفع =====

    public async Task<VoucherPaperModel?> VoucherAsync(int voucherId, CancellationToken cancellationToken = default)
    {
        var voucher = await _db.Vouchers.AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == voucherId, cancellationToken);
        if (voucher is null) return null;

        var cashBox = await _db.CashBoxes.AsNoTracking()
            .Where(b => b.Id == voucher.CashBoxId).Select(b => b.Name)
            .FirstOrDefaultAsync(cancellationToken);

        string partyName = "—";
        if (voucher.PartyId is { } partyId)
        {
            partyName = voucher.PartyType == "supplier"
                ? await _db.Suppliers.AsNoTracking().Where(s => s.Id == partyId).Select(s => s.Name)
                    .FirstOrDefaultAsync(cancellationToken) ?? "—"
                : await _db.Customers.AsNoTracking().Where(c => c.Id == partyId).Select(c => c.Name)
                    .FirstOrDefaultAsync(cancellationToken) ?? "—";
        }

        var isReceipt = voucher.VoucherType != "payment";
        var method = voucher.PaymentMethod switch
        {
            "cash" => "نقدي",
            "bank" => "تحويل بنكي",
            "cheque" => "شيك",
            _ => voucher.PaymentMethod
        };

        return new VoucherPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            isReceipt ? "قسيمة قبض" : "قسيمة دفع",
            voucher.VoucherNumber,
            voucher.VoucherDate,
            partyName,
            voucher.Amount,
            Tafqeet.Amount(voucher.Amount),
            method,
            cashBox ?? "—",
            voucher.Notes,
            await _settings.SignaturesAsync("voucher", cancellationToken),
            await _settings.FooterAsync(cancellationToken));
    }

    // ===== ٠٨ — إذن التسليم =====

    public async Task<DeliveryPaperModel?> DeliveryAsync(int deliveryId, CancellationToken cancellationToken = default)
    {
        var delivery = await _db.DeliveryNotes.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == deliveryId, cancellationToken);
        if (delivery is null) return null;

        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == delivery.ProductionOrderId, cancellationToken);
        var customer = order is null
            ? null
            : await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == order.CustomerId, cancellationToken);

        var piecesPerCarton = await _settings.IntAsync("doc.delivery.pieces_per_carton", 0, cancellationToken);
        var cartons = piecesPerCarton > 0
            ? (int)Math.Ceiling((double)delivery.Qty / piecesPerCarton)
            : 0;

        var lines = Table(new[]
        {
            new PaperColumn("البند", 200),
            new PaperColumn("الكمية", 70, true),
            new PaperColumn("الكراتين", 70, true),
            new PaperColumn("ملاحظة", 140)
        }, new[]
        {
            new[]
            {
                order?.ProductName ?? order?.OrderNumber ?? "—",
                Q(delivery.Qty),
                cartons > 0 ? cartons.ToString(CultureInfo.InvariantCulture) : "—",
                delivery.Notes ?? ""
            }
        });

        var documents = await _settings.ListAsync("doc.delivery.docs",
            new[] { "فاتورة ضريبية", "أمر شغل", "شهادة جودة" }, cancellationToken);

        return new DeliveryPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            delivery.DeliveryNumber,
            delivery.DeliveryDate,
            customer?.Name ?? "—",
            customer?.DeliveryAddress ?? customer?.Address,
            customer?.DeliveryContactPhone ?? customer?.Phone,
            order?.OrderNumber,
            await _settings.TextAsync("doc.delivery.carrier", cancellationToken),
            new PaperStrip(new (string, string)[]
            {
                ("الكمية", Q(delivery.Qty) + " قطعة"),
                ("الكراتين", cartons > 0 ? cartons.ToString(CultureInfo.InvariantCulture) : "—"),
                ("التاريخ", D(delivery.DeliveryDate)),
                ("أمر الشغل", order?.OrderNumber ?? "—")
            }),
            lines,
            documents,
            await _settings.TextAsync("doc.delivery.receive_text",
                "استلمت البضاعة سليمة وبالعدد المذكور أعلاه.", cancellationToken)
                ?? "استلمت البضاعة سليمة وبالعدد المذكور أعلاه.",
            await _settings.TextAsync("doc.delivery.terms_text",
                "أي نقص أو عيب لازم يتبلغ عنه خلال ٤٨ ساعة من التسليم.", cancellationToken),
            await _settings.SignaturesAsync("delivery", cancellationToken),
            await _settings.FooterAsync(cancellationToken));
    }

    // ===== ٠٧ — تقرير المبيعات والإنتاج =====

    public async Task<ReportPaperModel> ReportAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .ToListAsync(cancellationToken);

        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to)
            .ToListAsync(cancellationToken);

        var revenue = invoices.Sum(i => i.Total);
        var paid = invoices.Sum(i => i.PaidAmount);
        var cost = orders.Sum(o => o.ActualCost > 0 ? o.ActualCost : o.EstimatedCost);
        var margin = revenue <= 0 ? 0m : (revenue - cost) / revenue * 100m;

        var orderRows = invoices
            .OrderByDescending(i => i.InvoiceDate)
            .Take(12)
            .Select(i => new[]
            {
                i.InvoiceNumber, D(i.InvoiceDate), M(i.Total), M(i.PaidAmount), M(i.Total - i.PaidAmount), StatusLabel(i.Status)
            });

        var departments = orders
            .GroupBy(o => o.Department)
            .Select(g => new
            {
                Name = g.Key == "printing" ? "الطباعة" : "الخياطة",
                Revenue = g.Sum(o => o.SalePrice * o.Qty),
                Cost = g.Sum(o => o.ActualCost > 0 ? o.ActualCost : o.EstimatedCost),
                Orders = g.Count()
            })
            .Select(d => new[]
            {
                d.Name,
                d.Orders.ToString(CultureInfo.InvariantCulture),
                M(d.Revenue),
                M(d.Cost),
                M(d.Revenue - d.Cost),
                d.Revenue <= 0 ? "—" : P((d.Revenue - d.Cost) / d.Revenue * 100m)
            })
            .ToList();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var open = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Total > i.PaidAmount)
            .Select(i => new { i.Total, i.PaidAmount, i.DueDate })
            .ToListAsync(cancellationToken);

        int Bucket(DateOnly? due)
        {
            if (due is not { } date) return 0;
            var days = today.DayNumber - date.DayNumber;
            return days <= 0 ? 0 : days <= 30 ? 1 : days <= 60 ? 2 : 3;
        }

        var aging = open
            .GroupBy(i => Bucket(i.DueDate))
            .OrderBy(g => g.Key)
            .Select(g => new[]
            {
                g.Key switch { 0 => "جاري", 1 => "١–٣٠ يوم", 2 => "٣١–٦٠ يوم", _ => "أكتر من ٦٠" },
                g.Count().ToString(CultureInfo.InvariantCulture),
                M(g.Sum(i => i.Total - i.PaidAmount))
            })
            .ToList();

        return new ReportPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            "تقرير المبيعات والإنتاج",
            from,
            to,
            new PaperStrip(new (string, string)[]
            {
                ("الإيراد", M(revenue)),
                ("المحصّل", M(paid)),
                ("أوامر", orders.Count.ToString(CultureInfo.InvariantCulture)),
                ("الهامش", P(margin))
            }),
            Table(new[]
            {
                new PaperColumn("الفاتورة", 110),
                new PaperColumn("التاريخ", 80, true),
                new PaperColumn("الإجمالي", 80, true),
                new PaperColumn("المدفوع", 80, true),
                new PaperColumn("المتبقي", 80, true),
                new PaperColumn("الحالة", 70)
            }, orderRows),
            Table(new[]
            {
                new PaperColumn("القسم", 110),
                new PaperColumn("أوامر", 55, true),
                new PaperColumn("إيراد", 85, true),
                new PaperColumn("تكلفة", 85, true),
                new PaperColumn("ربح", 85, true),
                new PaperColumn("هامش", 65, true)
            }, departments),
            Table(new[]
            {
                new PaperColumn("الفترة", 150),
                new PaperColumn("فواتير", 70, true),
                new PaperColumn("متبقي", 110, true)
            }, aging),
            await _settings.TextAsync("doc.report.note", cancellationToken),
            await _settings.FooterAsync(cancellationToken));
    }

    private async Task<PaperTable> ChecksTableAsync(string key, string[] fallback, CancellationToken cancellationToken)
    {
        var items = await _settings.ListAsync(key, fallback, cancellationToken);
        return Table(new[]
        {
            new PaperColumn("بند الفحص", 180),
            new PaperColumn("سليم", 60),
            new PaperColumn("ملاحظة", 180),
            new PaperColumn("توقيع", 100)
        }, items.Select(item => new[] { item, "", "", "" }));
    }

    /// <summary>صورة الرسمة للكارت — بس لو الملف موجود وصورته معروفة ومش كبيرة.</summary>
    private static byte[]? TryReadImage(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".png" or ".jpg" or ".jpeg" or ".bmp")) return null;
            var info = new FileInfo(path);
            return info.Length is > 0 and <= 4_000_000 ? File.ReadAllBytes(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
