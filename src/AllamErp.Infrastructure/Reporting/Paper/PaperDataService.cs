using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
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
    private readonly IClock _clock;

    // الساعة محقونة: التقرير بيقسم المستحق «جاري» و«متأخر» على تاريخ اليوم. لما كان بيقرا
    // DateTime.Today كانت الخانات بتتغيّر لوحدها مع الوقت، وأي تيست بتاريخ ثابت يفشل في يوم
    // معيّن من غير ما حد يلمس حاجة.
    public PaperDataService(IAppDbContext db, PaperSettings settings, IClock? clock = null)
    {
        _db = db;
        _settings = settings;
        _clock = clock ?? new SystemClock();
    }

    // نفس عزل ReportBuilder: الورق المطبوع بيحط الرقم والتاريخ جوه سطر عربي،
    // فالمعزّل لازم يكون موجود في المصدر مش في القالب.
    internal static string D(DateOnly date) => AllamPaper.Ltr(date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
    internal static string D(DateOnly? date) => date is { } value ? D(value) : "—";
    internal static string M(decimal value) => AllamPaper.Ltr(value.ToString("N2", CultureInfo.InvariantCulture));
    internal static string Q(decimal value) => AllamPaper.Ltr(value.ToString("0.###", CultureInfo.InvariantCulture));
    internal static string P(decimal pct) => AllamPaper.Ltr(pct.ToString("0.#", CultureInfo.InvariantCulture) + "٪");

    /// <summary>نسبة ممكن تكون مش معروفة (هامش تكلفته مش مسجّلة) — بتتطبع «—» مش ٠٪.</summary>
    internal static string P(decimal? pct) => pct is { } value ? P(value) : "—";

    private static PaperTable Table(PaperColumn[] columns, params string[][] rows) =>
        new(columns, rows.Select(r => (IReadOnlyList<string>)r).ToList());

    private static PaperTable Table(PaperColumn[] columns, IEnumerable<string[]> rows) =>
        new(columns, rows.Select(r => (IReadOnlyList<string>)r).ToList());

    /// <summary>
    /// ملاحظة الفاتورة المطبوعة: بتتبع حالة الترحيل **وحالة السداد**.
    /// «مسودة» للفاتورة المسودة بس (الفواتير بتتسجل بـ<c>issued</c> مش <c>posted</c>)،
    /// وبعد الترحيل الكلمة بتوصف السداد الفعلي — عشان ورقة المتبقي فيها ٠٫٠٠
    /// ما تقولش «في انتظار التحصيل» قدام العميل.
    /// </summary>
    private static string InvoiceNote(AllamErp.Domain.Entities.Invoice invoice, decimal paid, decimal credited)
    {
        if (invoice.Status == AllamErp.Domain.Entities.InvoiceStatus.Draft) return "مسودة — لم تُرحّل بعد";
        if (invoice.Status == AllamErp.Domain.Entities.InvoiceStatus.Cancelled) return "فاتورة ملغاة — غير صالحة للمحاسبة";

        var remaining = invoice.Total - paid - credited;
        if (remaining <= 0m) return "معلم مكتملة ومسددة بالكامل";
        if (paid > 0m) return "معلم مكتملة ومحصلة جزئيًا";
        return "معلم مكتملة وفي انتظار التحصيل";
    }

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
            .Select(l => new PaperLine(string.IsNullOrWhiteSpace(l.Description) ? "—" : l.Description!,
                l.Qty, l.UnitPrice, l.Total, Discount: l.Discount, Net: l.Net, Vat: l.Vat))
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

        // خصم الفاتورة شامل الضريبة: بنسبة الضريبة الفعلية على الفاتورة (ضريبة ÷ صافي)،
        // فبيشتغل مع بنود بنسب مختلفة، وبيطلع صفر لفاتورة من غير خصم.
        // نسبة الضريبة على الفاتورة: النسبة المخزّنة أولًا. الحساب القديم (ضريبة ÷ صافي)
        // كان بيخلط ضريبة الإضافات في النسبة، فخصم فاتورة على فاتورة فيها إضافة كان
        // بيتحوّل لمبلغ شامل ضريبة أكبر من حقيقته، و«قبل الخصم» على الورق بيطلع
        // صافي مش مطابق لمجموع البنود بفارق قروش.
        var invoiceVatRate = invoice.VatRatePct > 0m
            ? invoice.VatRatePct / 100m
            : invoice.Subtotal > 0m ? invoice.VatAmount / invoice.Subtotal : 0m;
        var discountWithVat = invoice.DiscountAmount > 0m
            ? RoundingPolicy.Money(invoice.DiscountAmount * (1m + invoiceVatRate))
            : 0m;

        // الإشعارات الدائنة غير الملغاة: نفس قاعدة InvoiceDetail.Remaining بالحرف،
        // عشان المتبقي المطبوع على الورق يساوي المتبقي على الشاشة لنفس الفاتورة.
        var credited = RoundingPolicy.Money(await _db.CreditNotes.AsNoTracking()
            .Where(c => c.InvoiceId == invoiceId && c.Status != "cancelled")
            .SumAsync(c => (decimal?)c.Total, cancellationToken) ?? 0m);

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
            Note: InvoiceNote(invoice, paid, credited),
            DeliveryPlace: customer?.DeliveryAddress ?? customer?.Address,
            DeliveryDate: deliveryDate,
            Cartons: null,
            DeliveryRep: customer?.DeliveryContactName,
            Payments: paymentRows,
            Kind: AllamErp.Domain.Entities.InvoiceKinds.Of(invoice, invoice.Lines),
            IssuedBy: null,
            DiscountWithVat: discountWithVat,
            Credited: credited,
            AdditionAmount: invoice.AdditionAmount);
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
            await _settings.FooterAsync(cancellationToken),
            order.Qty,
            order.SalePrice);
    }

    // ===== ٠٩أ — أمر شراء كمستند مورد رسمي =====

    public async Task<PurchaseOrderPaperModel?> PurchaseOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.PurchaseOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return null;

        var supplier = await _db.Suppliers.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == order.SupplierId, cancellationToken);

        var lines = await _db.PurchaseOrderLines.AsNoTracking()
            .Where(l => l.PoId == orderId)
            .Join(_db.Items.AsNoTracking(), l => l.ItemId, i => i.Id, (l, i) => new { Line = l, Item = i })
            .OrderBy(x => x.Line.Id)
            .ToListAsync(cancellationToken);

        // الإجماليات بتتحسب من البنود نفسها — قبل الضريبة والضريبة والإجمالي كلهم من مصدر واحد،
        // فمستحيل الورق يطلع رقمين مختلفين لنفس الأمر.
        var subtotal = RoundingPolicy.Money(lines.Sum(x => x.Line.Qty * x.Line.UnitPrice));
        var vat = RoundingPolicy.Money(lines.Sum(x => x.Line.Qty * x.Line.UnitPrice * x.Line.VatRatePct / 100m));

        var table = Table(new[]
        {
            new PaperColumn("الكود", 80),
            new PaperColumn("الصنف", 230),
            new PaperColumn("الكمية", 65, true),
            new PaperColumn("السعر", 65, true),
            new PaperColumn("الضريبة %", 60, true),
            new PaperColumn("الإجمالي", 80, true)
        }, lines.Select(x => new[]
        {
            x.Item.Sku,
            x.Item.Name,
            Q(x.Line.Qty),
            M(x.Line.UnitPrice),
            x.Line.VatRatePct == 0m ? "—" : M(x.Line.VatRatePct),
            M(RoundingPolicy.Money(x.Line.Qty * x.Line.UnitPrice))
        }));

        return new PurchaseOrderPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            order.PoNumber,
            order.OrderDate,
            order.ExpectedDate,
            supplier?.Name ?? "—",
            supplier?.CommRegNo,
            supplier?.TaxRegNo,
            supplier?.Address,
            supplier?.Phone,
            table,
            subtotal,
            vat,
            RoundingPolicy.Money(subtotal + vat),
            (string?)null,
            await _settings.SignaturesAsync("purchaseorder", cancellationToken),
            await _settings.FooterAsync(cancellationToken));
    }

    // ===== ٠٩ب — إذن استلام =====

    public async Task<GoodsReceiptPaperModel?> GoodsReceiptAsync(int receiptId, CancellationToken cancellationToken = default)
    {
        var receipt = await _db.GoodsReceipts.AsNoTracking()
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == receiptId, cancellationToken);
        if (receipt is null) return null;

        var supplier = await _db.Suppliers.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == receipt.SupplierId, cancellationToken);
        var po = receipt.PoId is { } poId
            ? await _db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == poId, cancellationToken)
            : null;

        var itemIds = receipt.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => new { i.Sku, i.Name }, cancellationToken);

        var table = Table(new[]
        {
            new PaperColumn("الكود", 65),
            new PaperColumn("الصنف", 170),
            new PaperColumn("المستلم", 50, true),
            new PaperColumn("المقبول", 50, true),
            new PaperColumn("المرفوض", 50, true),
            new PaperColumn("السعر", 55, true),
            new PaperColumn("القيمة", 65, true)
        }, receipt.Lines.OrderBy(l => l.Id).Select(l =>
        {
            var item = items.TryGetValue(l.ItemId, out var found) ? found : null;
            return new[]
            {
                item?.Sku ?? "—",
                item?.Name ?? "—",
                Q(l.ReceivedQty),
                Q(l.AcceptedQty),
                Q(l.RejectedQty),
                M(l.UnitPrice),
                M(RoundingPolicy.Money(l.AcceptedQty * l.UnitPrice))
            };
        }));

        return new GoodsReceiptPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            receipt.ReceiptNumber,
            receipt.ReceiptDate,
            supplier?.Name ?? "—",
            supplier?.CommRegNo,
            supplier?.TaxRegNo,
            supplier?.Address,
            supplier?.Phone,
            po?.PoNumber,
            null,
            string.Empty,
            string.Empty,
            table,
            RoundingPolicy.Money(receipt.Lines.Sum(l => l.AcceptedQty * l.UnitPrice)),
            receipt.LandedCostTotal > 0m
                ? $"تكلفة إضافية محمّلة على الاستلام: {M(receipt.LandedCostTotal)} ج.م"
                : null,
            await _settings.SignaturesAsync("receipt", cancellationToken),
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

        // المشاوير من سجلات أمر الإنتاج المربوط — نفس المصدر اللي المسير والتكلفة بيقروا منه.
        // الأرقام زي ما كانت بالحرف: داخل = سليم + تالف، سليم = المنجز، تالف = الهالك.
        var silkRuns = new List<(DateOnly WorkDate, string Stage, int QtyIn, int QtyOut, int QtyDefect)>();
        if (job.ProductionOrderId is int runsOrderId)
        {
            silkRuns = (await (from log in _db.ProductionLogs.AsNoTracking()
                               join stage in _db.ProductionStages.AsNoTracking() on log.StageId equals (int?)stage.Id
                               where log.ProductionOrderId == runsOrderId
                               orderby log.WorkDate
                               select new { log.WorkDate, stage.Name, log.QtyGood, log.QtyDefect })
                    .Take(8)
                    .ToListAsync(cancellationToken))
                .Select(x => (x.WorkDate, x.Name, x.QtyGood + x.QtyDefect, x.QtyGood, x.QtyDefect))
                .ToList();
        }

        var runs = Table(new[]
        {
            new PaperColumn("التاريخ", 80, true),
            new PaperColumn("المشوار", 130),
            new PaperColumn("داخل", 60, true),
            new PaperColumn("سليم", 60, true),
            new PaperColumn("تالف", 60, true),
            new PaperColumn("توقيع", 110)
        }, silkRuns.Select(r => new[]
            {
                D(r.WorkDate), r.Stage, r.QtyIn.ToString(CultureInfo.InvariantCulture),
                r.QtyOut.ToString(CultureInfo.InvariantCulture), r.QtyDefect.ToString(CultureInfo.InvariantCulture), ""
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
            job.CreatedAt == default ? _clock.Today : DateOnly.FromDateTime(job.CreatedAt.ToLocalTime()),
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

    /// <summary>
    /// ملاحظة الورقة: تنبيه التقديري + نقطة التعادل. التنبيه الأول عشان اللي بيقرأ الورقة
    /// يعرف إن التكلفة والهامش مبنيين على تقديرات مش على صرف فعلي.
    /// </summary>
    private static string? CostSheetNote(int estimatedLines, int totalLines, decimal breakEven)
    {
        var parts = new List<string>();
        if (estimatedLines > 0)
            parts.Add($"تنبيه: {estimatedLines} بند من {totalLines} بالتقديري (مفيش صرف فعلي مسجّل) — التكلفة والهامش مش نهائيين.");
        if (breakEven > 0) parts.Add($"نقطة التعادل: {Q(Math.Round(breakEven))} قطعة");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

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

        // البنود اللي ملهاش تكلفة فعلية بتتحسب بالتقديري — الورقة لازم تقول كده صريح،
        // وإلا الهامش المطبوع بيبان نهائي وهو مبني على تقديرات.
        var estimatedLines = costLines.Count(c => c.Actual <= 0m);

        var totalCost = costLines.Sum(c => c.Actual > 0 ? c.Actual : c.Estimated);
        var qty = order.Qty <= 0 ? 1 : order.Qty;
        var perPiece = totalCost / qty;
        var revenue = order.SalePrice;
        var profit = revenue - perPiece;
        // تكلفة مش مسجّلة = هامش مش معروف («—»)، مش ١٠٠٪.
        var margin = MarginMath.MarginPct(revenue, perPiece, costRecorded: totalCost > 0m);

        var lines = Table(new[]
        {
            new PaperColumn("البند", 170),
            new PaperColumn("الأساس", 90),
            new PaperColumn("الكمية", 60, true),
            new PaperColumn("التقديري", 75, true),
            new PaperColumn("الفعلي", 75, true),
            new PaperColumn("للقطعة", 75, true)
        }, CostRows());

        IEnumerable<string[]> CostRows()
        {
            // عمود «للقطعة» لازم يجمّع للرقم الكبير بالظبط: تقريب كل سطر لوحده كان بيخلي
            // مجموع العمود 4.71 والإجمالي 4.70، والقارئ بيجمع بنفسه ويلاقي فرق.
            var chosen = costLines.Select(c => c.Actual > 0 ? c.Actual : c.Estimated).ToList();
            var perPieceEach = chosen
                .Select(a => Math.Round(a / qty, 2, MidpointRounding.AwayFromZero)).ToList();
            var target = Math.Round(perPiece, 2, MidpointRounding.AwayFromZero);
            var drift = target - perPieceEach.Sum();
            if (perPieceEach.Count > 0 && drift != 0m)
            {
                // الفرق كله على أكبر بند: أصغر تأثير نسبي، ومحدش بيقارن قرش في بند كبير.
                var biggest = 0;
                for (var i = 1; i < perPieceEach.Count; i++)
                {
                    if (perPieceEach[i] > perPieceEach[biggest]) biggest = i;
                }
                perPieceEach[biggest] += drift;
            }

            for (var i = 0; i < costLines.Count; i++)
            {
                var c = costLines[i];
                yield return new[]
                {
                    string.IsNullOrWhiteSpace(c.Description) ? c.Category : c.Description!,
                    c.Qty > 0 ? "كمية × سعر" : "مبلغ ثابت",
                    Q(c.Qty), M(c.Estimated), M(c.Actual), M(perPieceEach[i])
                };
            }

            // صف المجموع: ورقة تكلفة مفيهاش مجموع بتجبر القارئ يجمع بنفسه — وده بالظبط اللي بيعمل أخطاء.
            // الرقم بيتكتب في العمود اللي بيوصفه: تقديري لو كل البنود تقديرية، وإلا فعلي.
            var allEstimated = estimatedLines == costLines.Count;
            yield return new[]
            {
                allEstimated ? "إجمالي تكلفة الدفعة (تقديري)" : "إجمالي تكلفة الدفعة",
                string.Empty,
                Q(qty),
                allEstimated ? M(totalCost) : string.Empty,
                allEstimated ? string.Empty : M(totalCost),
                M(perPiece)
            };
        }

        var variable = costLines.Where(c => c.Qty > 0).Sum(c => c.Actual > 0 ? c.Actual : c.Estimated) / qty;
        var fixedCost = totalCost - variable * qty;
        var breakEven = CostSheetScenarios.BreakEvenPieces(fixedCost, revenue, variable);

        // السيناريوهات بتحسب في Domain: زيادة الخام بتحرّك المتغير بس، ونزول الكمية بيوزّع الثابت على كمية أقل.
        var scenarios = Table(new[]
        {
            new PaperColumn("السيناريو", 170),
            new PaperColumn("تكلفة القطعة", 90, true),
            new PaperColumn("الهامش", 80, true),
            new PaperColumn("الفرق", 90, true)
        }, CostSheetScenarios.Build(totalCost, qty, variable, revenue)
            .Select(s => new[] { s.Label, M(s.PerPiece), P(s.MarginPercent), s.Difference == 0m ? "—" : M(s.Difference) }));

        return new CostSheetPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            order.OrderNumber,
            order.OrderDate,
            customer?.Name ?? "—",
            order.ProductName ?? "—",
            new PaperStrip(new (string, string)[]
            {
                (estimatedLines > 0 ? "تكلفة القطعة (تقديرية)" : "تكلفة القطعة", M(perPiece)),
                ("سعر البيع", M(revenue)),
                ("الربح", M(profit)),
                ("الهامش", P(margin))
            }),
            lines,
            scenarios,
            CostSheetNote(estimatedLines, costLines.Count, breakEven),
            await _settings.SignaturesAsync("costsheet", cancellationToken),
            await _settings.FooterAsync(cancellationToken),
            perPiece);
    }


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

    // ===== ٠٧ب — الإشعار الدائن =====

    /// <summary>
    /// إشعار دائن من البيانات الحقيقية. بيرفض الطباعة لو الإشعار مش صادر (ملغي أو مسودة)،
    /// ولو مش مربوط بفاتورة أصلية — إشعار من غير فاتورة مش مستند ضريبي سليم.
    /// </summary>
    public async Task<CreditNotePaperModel?> CreditNoteAsync(int creditNoteId,
        CancellationToken cancellationToken = default)
    {
        var note = await _db.CreditNotes.AsNoTracking()
            .Include(n => n.Lines)
            .FirstOrDefaultAsync(n => n.Id == creditNoteId, cancellationToken);
        if (note is null) return null;

        if (!string.Equals(note.Status, "issued", StringComparison.OrdinalIgnoreCase))
            throw new AllamErp.Domain.Common.DomainException(
                $"الإشعار {note.NoteNumber} حالته «{note.Status}» — الإشعار الملغي أو غير الصادر مايتطبعش");

        if (note.InvoiceId <= 0)
            throw new AllamErp.Domain.Common.DomainException(
                $"الإشعار {note.NoteNumber} مش مربوط بفاتورة أصلية — مستند ضريبي ناقص");

        var invoice = await _db.Invoices.AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == note.InvoiceId, cancellationToken);
        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == note.CustomerId, cancellationToken);

        var rate = note.Subtotal > 0m ? Math.Round(note.VatAmount / note.Subtotal * 100m, 2) : 0m;

        return new CreditNotePaperModel(
            await _settings.CompanyAsync(cancellationToken),
            note.NoteNumber,
            note.IssueDate,
            customer?.Name ?? "—",
            customer?.Code,
            invoice?.InvoiceNumber ?? "—",
            invoice?.InvoiceDate ?? note.IssueDate,
            invoice?.Total ?? 0m,
            note.Total,
            note.Reason,
            note.Lines
                .OrderBy(l => l.Id)
                .Select(l => new CreditNoteLinePaper(
                    string.IsNullOrWhiteSpace(l.Description) ? "—" : l.Description!,
                    l.Qty,
                    l.Amount,
                    l.ReturnAction switch
                    {
                        "scrap" => "تالف",
                        "rework" => "إعادة تشغيل",
                        _ => "يرجع للمخزن"
                    }))
                .ToList(),
            note.Subtotal,
            note.VatAmount,
            rate,
            note.Total,
            Tafqeet.Amount(note.Total),
            await _settings.SignaturesAsync("invoice", cancellationToken),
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
                "أي نقص أو عيب لازم يتبلغ عنه خلال 48 ساعة من التسليم.", cancellationToken),
            await _settings.SignaturesAsync("delivery", cancellationToken),
            await _settings.FooterAsync(cancellationToken));
    }

    // ===== ٠٧ — تقرير المبيعات والإنتاج =====

    /// <summary>صافي المستند بالعملة الأساسية: (الأساس + الإضافات) × سعر الصرف.</summary>
    private static decimal BaseNet(decimal net, decimal addition, decimal fxRate) =>
        (net + addition) * (fxRate <= 0m ? 1m : fxRate);

    /// <summary>أسماء الشهور بالعربي للرسمة بس — الجداول بتكتب التواريخ DD/MM/YYYY.</summary>
    private static readonly string[] MonthNames =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    /// <summary>
    /// تقرير المبيعات والإنتاج من البيانات الحقيقية: أرقام الفترة، إيراد ١٢ شهرًا للرسمة،
    /// أوامر الشهر، المستحقات (جاري/متأخر)، وأفضل العملاء. كل رقم بيتحسب هنا — مفيش رقم مكتوب في القالب.
    /// </summary>
    public async Task<SalesReportPaperModel> ReportAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        if (to < from) (from, to) = (to, from);

        // الرسمة بتحتاج ١٢ شهرًا للخلف، والفترة نفسها ممكن تكون أطول — استعلام واحد للاتنين.
        var chartStart = new DateOnly(to.Year, to.Month, 1).AddMonths(-11);
        var queryFrom = from < chartStart ? from : chartStart;

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.InvoiceDate >= queryFrom && i.InvoiceDate <= to)
            .Select(i => new
            {
                i.InvoiceNumber, i.CustomerId, i.InvoiceDate, i.Total, i.PaidAmount, i.ProductionOrderId,
                i.Subtotal, i.AdditionAmount, i.FxRate
            })
            .ToListAsync(cancellationToken);

        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= from && o.OrderDate <= to)
            .Select(o => new { o.Id, o.OrderNumber, o.CustomerId, o.OrderDate, o.Qty, o.SalePrice, o.ActualCost, o.EstimatedCost })
            .ToListAsync(cancellationToken);

        var names = await _db.Customers.AsNoTracking()
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var periodInvoices = invoices.Where(i => i.InvoiceDate >= from).ToList();

        // الإيراد والمحصّل بالعملة الأساسية وبدون ضريبة — نفس أساس الدفتر ولوحة المالك.
        // قبل كده كان `Total` بعملة المستند، ففاتورة دولار كانت بتتحسب بعملتها.
        var revenue = RoundingPolicy.Money(periodInvoices.Sum(i => BaseNet(i.Subtotal, i.AdditionAmount, i.FxRate)));
        var collected = RoundingPolicy.Money(periodInvoices.Sum(i => BaseNet(i.PaidAmount, 0m, i.FxRate)));
        var estimatedOrders = orders.Count(o => o.ActualCost <= 0m && o.EstimatedCost > 0m);
        var cost = orders.Sum(o => o.ActualCost > 0 ? o.ActualCost : o.EstimatedCost);
        // تكلفة مش مسجّلة = هامش مش معروف («—»)، مش ١٠٠٪.
        var margin = MarginMath.MarginPct(revenue, cost, costRecorded: cost > 0m);
        var pieces = orders.Sum(o => o.Qty);

        // ===== الإيراد الشهري: ١٢ شهرًا تنتهي بالشهر اللي فيه نهاية الفترة =====
        var buckets = new decimal[12];
        foreach (var invoice in invoices)
        {
            var index = (invoice.InvoiceDate.Year - chartStart.Year) * 12 + invoice.InvoiceDate.Month - chartStart.Month;
            if (index is >= 0 and < 12)
                buckets[index] += BaseNet(invoice.Subtotal, invoice.AdditionAmount, invoice.FxRate);
        }

        var months = Enumerable.Range(0, 12)
            .Select(offset =>
            {
                var month = chartStart.AddMonths(offset);
                return new ReportMonth(MonthNames[month.Month - 1], buckets[offset]);
            })
            .ToList();

        var inThousands = months.Max(m => m.Revenue) >= 1000m;

        // ===== أوامر الشهر: الأحدث أولًا، والعدد المعروض معلن عنه في عنوان القسم =====
        const int shownOrders = 8;
        var paidByOrder = periodInvoices
            .Where(i => i.ProductionOrderId is not null)
            .GroupBy(i => i.ProductionOrderId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.PaidAmount));

        var orderRows = orders
            .OrderByDescending(o => o.OrderDate)
            .ThenByDescending(o => o.Id)
            .Take(shownOrders)
            .Select(o =>
            {
                var value = o.SalePrice * o.Qty;
                var orderCost = o.ActualCost > 0 ? o.ActualCost : o.EstimatedCost;
                return new ReportOrderRow(
                    o.OrderNumber,
                    CustomerName(names, o.CustomerId),
                    Q(o.Qty),
                    M(value),
                    paidByOrder.TryGetValue(o.Id, out var paid) && paid > 0 ? M(paid) : "—",
                    value <= 0 ? "—" : Percent((value - orderCost) / value * 100m));
            })
            .ToList();

        // ===== المستحقات: كل الفواتير المفتوحة (مش الفترة) — جاري مقابل متأخر =====
        var today = _clock.Today;

        // المستحقات بنفس مصدر الأعمار والرئيسية وكشف الحساب: المتبقي بعد دفعات الفواتير
        // وسندات القبض والإشعارات الدائنة. قبل كده كانت `Total − PaidAmount`، ففاتورة مسددة
        // بسند قبض كانت بتظهر متأخرة في الورقة المطبوعة.
        var open = await InvoicePaymentLedger.OpenInvoicesAsync(_db, today, cancellationToken);

        var current = open.Where(i => i.DueDate >= today).ToList();
        var overdue = open.Where(i => i.DueDate < today).ToList();
        var dueCurrent = RoundingPolicy.Money(current.Sum(i => i.Remaining));
        var dueOverdue = RoundingPolicy.Money(overdue.Sum(i => i.Remaining));

        // ===== أفضل العملاء: بالإيراد خلال الفترة =====
        const int shownCustomers = 5;
        var orderCountByCustomer = orders.GroupBy(o => o.CustomerId).ToDictionary(g => g.Key, g => g.Count());
        var qtyByCustomer = orders.GroupBy(o => o.CustomerId).ToDictionary(g => g.Key, g => g.Sum(o => o.Qty));

        var customers = periodInvoices
            .GroupBy(i => i.CustomerId)
            .Select(g => new
            {
                Name = CustomerName(names, g.Key),
                Orders = orderCountByCustomer.TryGetValue(g.Key, out var count) ? count : 0,
                Qty = qtyByCustomer.TryGetValue(g.Key, out var qty) ? qty : 0,
                Revenue = g.Sum(i => BaseNet(i.Subtotal, i.AdditionAmount, i.FxRate))
            })
            .OrderByDescending(c => c.Revenue)
            .Take(shownCustomers)
            .Select(c => new ReportCustomerRow(
                c.Name,
                c.Orders.ToString(CultureInfo.InvariantCulture),
                Q(c.Qty),
                M(c.Revenue),
                revenue <= 0 ? "—" : Percent(c.Revenue / revenue * 100m)))
            .ToList();

        // الملاحظة: من الإعدادات، ولو مش متسجلة بتتكتب حقيقة محسوبة من أعمار المستحقات.
        var note = await _settings.TextAsync("doc.report.note", cancellationToken);
        // تكلفة مبنية على تقدير: الورقة لازم تقول كده، وإلا الهامش المطبوع يبان نهائي.
        if (estimatedOrders > 0)
        {
            var warning = $"تنبيه: تكلفة {estimatedOrders} أمر من {orders.Count} بالتقديري (مفيش تكلفة فعلية مسجّلة) — الهامش مش نهائي.";
            note = string.IsNullOrWhiteSpace(note) ? warning : warning + " " + note;
        }

        if (string.IsNullOrWhiteSpace(note) && overdue.Count > 0)
        {
            var oldest = overdue.Min(i => i.DueDate);
            note = $"المتأخر {M(dueOverdue)} على {overdue.Count} فاتورة — أقدم استحقاق " +
                   $"{oldest.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}.";
        }

        return new SalesReportPaperModel(
            await _settings.CompanyAsync(cancellationToken),
            $"RPT-{to.Year.ToString(CultureInfo.InvariantCulture)}-{to.Month.ToString("00", CultureInfo.InvariantCulture)}",
            PeriodLabel(from, to),
            "EGP",
            revenue, collected, cost,
            orders.Count, pieces, margin,
            months,
            inThousands,
            inThousands ? "12 شهرًا — بالألف جنيه" : "12 شهرًا — بالجنيه",
            orderRows.Count == orders.Count ? $"{orders.Count} أمر" : $"{orderRows.Count} من {orders.Count} أمر",
            orderRows,
            dueCurrent, dueOverdue,
            current.Count, overdue.Count,
            $"أعمار الديون · {current.Count} جارية و{overdue.Count} متأخرة",
            customers,
            $"أعلى {shownCustomers} عملاء بالإيراد",
            string.IsNullOrWhiteSpace(note) ? null : note,
            await _settings.SignaturesAsync("report", cancellationToken));
    }

    private static string CustomerName(IReadOnlyDictionary<int, string> names, int id) =>
        names.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name) ? name : "—";

    private static string PeriodLabel(DateOnly from, DateOnly to) =>
        from.Year == to.Year && from.Month == to.Month
            ? $"{from.ToString("dd", CultureInfo.InvariantCulture)}–{to.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}"
            : $"{from.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} – {to.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";

    /// <summary>نسبة بمنزلة عشرية واحدة — زي التصميم (36.4%).</summary>
    private static string Percent(decimal value) => value.ToString("0.0", CultureInfo.InvariantCulture) + "٪";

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
