using System.Globalization;
using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// نتيجة فحص واحد: نوع المشكلة، عدد الحالات الحقيقي (مش عيّنة)، أثرها المالي،
/// أمثلة للمراجعة، ومفتاح الإصلاح لو فيه إصلاح آمن.
/// </summary>
public sealed record IntegrityFinding(string Code, string Severity, string Title, string What,
    int Count, decimal Impact, IReadOnlyList<string> Samples, string? FixKey = null)
{
    public bool HasFix => !string.IsNullOrWhiteSpace(FixKey);
    public bool Passed => Count == 0;
}

/// <summary>تقرير فحص كامل: كل النتائج + إجمالي الحالات + إجمالي الأثر المالي.</summary>
public sealed record IntegrityReport(string Scope, DateTime At, IReadOnlyList<IntegrityFinding> Findings)
{
    public int TotalCases => Findings.Sum(f => f.Count);
    public decimal TotalImpact => Findings.Sum(f => f.Impact);
    public int FailedChecks => Findings.Count(f => f.Count > 0);
    public bool Clean => FailedChecks == 0;
}

/// <summary>
/// الفحص الشامل لتكامل بيانات المشروع — اللي بيتشغّل على قاعدة عميل قديمة قبل ما نبيعله البرنامج.
/// كل فحص بيرجع **عدد الحالات كامل** (مش أول ٥٠ زي فحص الشاشة) و**أثر مالي** بالجنيه،
/// وأمثلة قليلة للمراجعة. الفحوصات هنا بتقرا بس — مفيش أي كتابة.
/// </summary>
public sealed partial class DataIntegrityService
{
    private const int SampleSize = 5;

    // الأرقام بتتطبع لاتيني دايمًا: الثقافة الافتراضية على ويندوز عربي بتطلع أرقام هندية،
    // والتقرير بيتقارن بأرقام الشاشات والفواتير.
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
    private static string Quantity(decimal value) => value.ToString("N3", CultureInfo.InvariantCulture);

    public async Task<IntegrityReport> FullAuditAsync(string scope = "current",
        CancellationToken cancellationToken = default)
    {
        var findings = new List<IntegrityFinding>
        {
            await JournalUnbalancedAsync(cancellationToken),
            await JournalEmptyAsync(cancellationToken),
            await InvoiceTotalVsComponentsAsync(cancellationToken),
            await InvoiceHeaderVsLinesAsync(cancellationToken),
            await InvoiceSubtotalVsLinesAsync(cancellationToken),
            await InvoiceNoEntryAsync(cancellationToken),
            await StockNegativeAsync(cancellationToken),
            await StockBalanceVsMovementsAsync(cancellationToken),
            await StockMovementWithoutItemAsync(cancellationToken),
            await MissingWarehouseReferenceAsync(cancellationToken),
            await NegativeInvoiceAmountAsync(cancellationToken),
            await FractionalAmountAsync(cancellationToken),
            await OrphanLineAsync(cancellationToken),
            await DocumentWithoutPartyAsync(cancellationToken),
            await PurchaseSubtotalVsLinesAsync(cancellationToken),
            await PurchaseTotalVsComponentsAsync(cancellationToken),
            await ReturnSubtotalVsLinesAsync(cancellationToken),
            await ReturnTotalVsComponentsAsync(cancellationToken),
            await PayrollHeaderVsLinesAsync(cancellationToken),
            await FxMissingAsync(cancellationToken),
            await ForeignKeyOrphansAsync(cancellationToken)
        };

        return new IntegrityReport(scope, _clock.UtcNow, findings);
    }

    /// <summary>
    /// مستند بعملة غير الجنيه وسعر صرفه مش مسجّل (صفر). المبلغ بيتجمّع زي ما هو في التقارير،
    /// فالرقم مش محوّل — لازم يبان ويتعدّ بدل ما يعدّي كأنه صح.
    /// </summary>
    private async Task<IntegrityFinding> FxMissingAsync(CancellationToken cancellationToken)
    {
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted)
            .Select(i => new { i.InvoiceNumber, i.CurrencyCode, i.FxRate, i.Total })
            .ToListAsync(cancellationToken);
        var vouchers = await _db.Vouchers.AsNoTracking()
            .Select(v => new { v.VoucherNumber, v.CurrencyCode, v.FxRate, v.Amount })
            .ToListAsync(cancellationToken);
        var bills = await _db.SupplierBills.AsNoTracking()
            .Select(b => new { b.BillNumber, b.CurrencyCode, b.FxRate, b.Total })
            .ToListAsync(cancellationToken);

        var samples = new List<string>();
        var count = 0;

        void Check(string label, string number, string? currency, decimal fxRate, decimal amount)
        {
            if (!AllamErp.Domain.Calculators.MoneySums.IsFxMissing(currency, fxRate)) return;
            count++;
            if (samples.Count < SampleSize) samples.Add($"{label} {number}: {Money(amount)} {currency} بدون سعر صرف");
        }

        foreach (var row in invoices) Check("فاتورة", row.InvoiceNumber, row.CurrencyCode, row.FxRate, row.Total);
        foreach (var row in vouchers) Check("سند", row.VoucherNumber, row.CurrencyCode, row.FxRate, row.Amount);
        foreach (var row in bills) Check("فاتورة مورد", row.BillNumber, row.CurrencyCode, row.FxRate, row.Total);

        // الأثر المالي صفر عن قصد: المبالغ بعملات مختلفة ومفيش سعر صرف نحول بيه —
        // جمعها في خانة «ج.م» كان هيبقى نفس الغلط اللي الفحص بيحذر منه.
        return new IntegrityFinding("money.fxMissing", "warn", "مستند بعملة أجنبية بدون سعر صرف",
            "المبلغ بيتجمّع بعملته زي ما هو (مش بيتصفّر)، لكنه مش محوّل للجنيه — " +
            "فكل رقم بيشمله في التقارير والأرصدة مش بالجنيه. الأثر المالي مش محسوب لنفس السبب.",
            count, 0m, samples);
    }

    // ١) قيود غير متوازنة — الأثر = مجموع فرق المدين عن الدائن.
    private async Task<IntegrityFinding> JournalUnbalancedAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from entry in _db.JournalEntries.AsNoTracking()
            where entry.IsPosted
            let debit = entry.Lines.Sum(l => l.Debit)
            let credit = entry.Lines.Sum(l => l.Credit)
            where debit != credit
            select new { entry.EntryNumber, Debit = debit, Credit = credit }).ToListAsync(cancellationToken);

        return new IntegrityFinding("journal.unbalanced", "danger", "قيود غير متوازنة",
            "المدين مش مساوي للدائن — أي تقرير مالي بيقرا القيد ده هيطلع غلط",
            rows.Count, rows.Sum(r => Math.Abs(r.Debit - r.Credit)),
            rows.Take(SampleSize).Select(r => $"{r.EntryNumber}: مدين {Money(r.Debit)} / دائن {Money(r.Credit)}").ToList());
    }

    // ٢) قيود بدون سطور.
    private async Task<IntegrityFinding> JournalEmptyAsync(CancellationToken cancellationToken)
    {
        var numbers = await _db.JournalEntries.AsNoTracking()
            .Where(e => !e.Lines.Any()).Select(e => e.EntryNumber).ToListAsync(cancellationToken);
        return new IntegrityFinding("journal.empty", "danger", "قيود بدون سطور",
            "قيد مرحّل مالوش أي طرف — مش بيأثر على الأرصدة بس بيوسّخ الدفاتر",
            numbers.Count, 0m, numbers.Take(SampleSize).ToList());
    }

    // ٣) إجمالي الفاتورة ≠ (الصافي + الإضافات + الضريبة).
    private async Task<IntegrityFinding> InvoiceTotalVsComponentsAsync(CancellationToken cancellationToken)
    {
        var rows = await _db.Invoices.AsNoTracking()
            .Where(i => i.Total != i.Subtotal + i.AdditionAmount + i.VatAmount)
            .Select(i => new { i.InvoiceNumber, i.Total, Sum = i.Subtotal + i.AdditionAmount + i.VatAmount })
            .ToListAsync(cancellationToken);
        return new IntegrityFinding("invoice.totalVsComponents", "danger", "إجمالي فاتورة مش مطابق لمكوّناته",
            "الإجمالي ≠ الصافي + الإضافات + الضريبة — العميل بيدفع رقم غير اللي في السطور",
            rows.Count, rows.Sum(r => Math.Abs(r.Total - r.Sum)),
            rows.Take(SampleSize).Select(r => $"{r.InvoiceNumber}: {Money(r.Total)} ≠ {Money(r.Sum)}").ToList(),
            FixKeys.InvoiceTotal);
    }

    // ٤) إجمالي الفاتورة ≠ مجموع سطورها (أهم فحص للتكامل).
    private async Task<IntegrityFinding> InvoiceHeaderVsLinesAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from invoice in _db.Invoices.AsNoTracking()
            let linesTotal = invoice.Lines.Sum(l => l.Total)
            let expected = linesTotal + invoice.AdditionAmount
            let diff = invoice.Total - expected
            where invoice.Lines.Any() && (diff > 0.009m || diff < -0.009m)
            select new { invoice.InvoiceNumber, invoice.Total, Expected = expected }).ToListAsync(cancellationToken);
        return new IntegrityFinding("invoice.headerVsLines", "danger", "إجمالي الفاتورة ≠ مجموع سطورها",
            "الترويسة بتقول رقم والسطور بتقول رقم تاني — ده اللي بيطلع في الشكاوى من العملاء",
            rows.Count, rows.Sum(r => Math.Abs(r.Total - r.Expected)),
            rows.Take(SampleSize).Select(r => $"{r.InvoiceNumber}: ترويسة {Money(r.Total)} / سطور {Money(r.Expected)}").ToList());
    }

    // ٥) صافي الفاتورة ≠ مجموع صافي سطورها.
    private async Task<IntegrityFinding> InvoiceSubtotalVsLinesAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from invoice in _db.Invoices.AsNoTracking()
            let net = invoice.Lines.Sum(l => l.Net)
            let diff = invoice.Subtotal - net
            where invoice.Lines.Any() && (diff > 0.009m || diff < -0.009m)
            select new { invoice.InvoiceNumber, invoice.Subtotal, Net = net }).ToListAsync(cancellationToken);
        return new IntegrityFinding("invoice.subtotalVsLines", "warn", "صافي الفاتورة ≠ مجموع صافي السطور",
            "الضريبة بتتحسب على الصافي، ففرق هنا معناه ضريبة غلط",
            rows.Count, rows.Sum(r => Math.Abs(r.Subtotal - r.Net)),
            rows.Take(SampleSize).Select(r => $"{r.InvoiceNumber}: صافي {Money(r.Subtotal)} / سطور {Money(r.Net)}").ToList());
    }

    // ٦) فواتير مصدرة من غير قيد محاسبي.
    private async Task<IntegrityFinding> InvoiceNoEntryAsync(CancellationToken cancellationToken)
    {
        var rows = await _db.Invoices.AsNoTracking()
            .Where(i => i.Status != "draft" && i.JournalEntryId == null)
            .Select(i => new { i.InvoiceNumber, i.Total }).ToListAsync(cancellationToken);
        return new IntegrityFinding("invoice.noEntry", "danger", "فاتورة من غير قيد محاسبي",
            "فاتورة مصدرة ومش مرحّلة على الدفاتر — الإيراد ناقص في الميزانية",
            rows.Count, rows.Sum(r => r.Total),
            rows.Take(SampleSize).Select(r => $"{r.InvoiceNumber}: {Money(r.Total)}").ToList());
    }

    // ٧) أرصدة مخزون سالبة.
    private async Task<IntegrityFinding> StockNegativeAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from balance in _db.StockBalances.AsNoTracking()
            join item in _db.Items.AsNoTracking() on balance.ItemId equals item.Id
            where balance.Qty < 0m
            select new { item.Sku, balance.Qty, balance.AvgCost }).ToListAsync(cancellationToken);
        return new IntegrityFinding("stock.negative", "danger", "أرصدة مخزون سالبة",
            "رصيد بالسالب معناه صرف أكتر من اللي دخل — تكلفة الصنف وقيمة المخزن غلط",
            rows.Count, rows.Sum(r => Math.Abs(r.Qty) * (r.AvgCost ?? 0m)),
            rows.Take(SampleSize).Select(r => $"{r.Sku}: {Quantity(r.Qty)}").ToList());
    }

    // ٨) رصيد المخزن ≠ مجموع حركاته (لكل صنف في كل مخزن).
    private async Task<IntegrityFinding> StockBalanceVsMovementsAsync(CancellationToken cancellationToken)
    {
        var movements = await _db.StockMovements.AsNoTracking()
            .GroupBy(m => new { m.ItemId, m.WarehouseId })
            .Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Qty = g.Sum(m => m.Qty) })
            .ToListAsync(cancellationToken);
        var movementMap = movements.ToDictionary(m => (m.ItemId, m.WarehouseId), m => m.Qty);

        var balances = await _db.StockBalances.AsNoTracking()
            .Select(b => new { b.ItemId, b.WarehouseId, b.Qty, b.AvgCost }).ToListAsync(cancellationToken);

        var mismatches = new List<(string Label, decimal Diff, decimal Value)>();
        var skus = await _db.Items.AsNoTracking().Select(i => new { i.Id, i.Sku }).ToDictionaryAsync(i => i.Id, i => i.Sku,
            cancellationToken);
        foreach (var balance in balances)
        {
            var moved = movementMap.GetValueOrDefault((balance.ItemId, balance.WarehouseId), 0m);
            if (Math.Abs(balance.Qty - moved) <= 0.0005m) continue;
            var sku = skus.GetValueOrDefault(balance.ItemId, $"#{balance.ItemId}");
            mismatches.Add(($"{sku} (مخزن {balance.WarehouseId}): رصيد {Quantity(balance.Qty)} / حركات {Quantity(moved)}",
                balance.Qty - moved, Math.Abs(balance.Qty - moved) * (balance.AvgCost ?? 0m)));
        }

        // حركات على أصناف/مخازن ليها رصيد مسجل بس — نفس الفحص من الناحية التانية.
        foreach (var movement in movements.Where(m => !balances.Any(b => b.ItemId == m.ItemId && b.WarehouseId == m.WarehouseId)))
        {
            var sku = skus.GetValueOrDefault(movement.ItemId, $"#{movement.ItemId}");
            mismatches.Add(($"{sku} (مخزن {movement.WarehouseId}): مفيش سطر رصيد، حركات {Quantity(movement.Qty)}",
                -movement.Qty, 0m));
        }

        return new IntegrityFinding("stock.balanceVsMovements", "danger", "رصيد المخزن ≠ مجموع حركاته",
            "الرصيد اللي الشاشة بتعرضه مش ناتج من الحركات المسجلة — جرد فعلي هيكشف فرق",
            mismatches.Count, mismatches.Sum(m => m.Value),
            mismatches.Take(SampleSize).Select(m => m.Label).ToList());
    }

    // ٩) حركات مخزون على أصناف مش موجودة.
    private async Task<IntegrityFinding> StockMovementWithoutItemAsync(CancellationToken cancellationToken)
    {
        var count = await _db.StockMovements.AsNoTracking()
            .Where(m => !_db.Items.IgnoreQueryFilters().Any(i => i.Id == m.ItemId))
            .CountAsync(cancellationToken);
        var samples = await _db.StockMovements.AsNoTracking()
            .Where(m => !_db.Items.IgnoreQueryFilters().Any(i => i.Id == m.ItemId))
            .Take(SampleSize).Select(m => $"حركة #{m.Id}: صنف #{m.ItemId}").ToListAsync(cancellationToken);
        return new IntegrityFinding("stock.movementWithoutItem", "danger", "حركة مخزون على صنف مش موجود",
            "حركة يتيمة — بتتحسب في التقارير ومش مربوطة بصنف", count, 0m, samples);
    }

    // ١٠) أرصدة أو حركات على مخزن مش موجود.
    private async Task<IntegrityFinding> MissingWarehouseReferenceAsync(CancellationToken cancellationToken)
    {
        var balanceCount = await _db.StockBalances.AsNoTracking()
            .Where(b => !_db.Warehouses.IgnoreQueryFilters().Any(w => w.Id == b.WarehouseId))
            .CountAsync(cancellationToken);
        var movementCount = await _db.StockMovements.AsNoTracking()
            .Where(m => !_db.Warehouses.IgnoreQueryFilters().Any(w => w.Id == m.WarehouseId))
            .CountAsync(cancellationToken);
        var samples = await _db.StockBalances.AsNoTracking()
            .Where(b => !_db.Warehouses.IgnoreQueryFilters().Any(w => w.Id == b.WarehouseId))
            .Take(SampleSize).Select(b => $"رصيد: مخزن #{b.WarehouseId}").ToListAsync(cancellationToken);
        return new IntegrityFinding("reference.missingWarehouse", "danger", "مراجع مخازن مكسورة",
            "أرصدة أو حركات على مخزن اتشال — الشجرة والتقييم مش هيشوفوها",
            balanceCount + movementCount, 0m, samples);
    }

    // ١١) مبالغ سالبة في فواتير (المفروض المرتجع هو اللي بالسالب).
    private async Task<IntegrityFinding> NegativeInvoiceAmountAsync(CancellationToken cancellationToken)
    {
        // المقارنة على عمود decimal جوّه SQL بتقارن نص بنص على SQLite («٩» > «١٠»)،
        // فبنستثني الأنواع في القاعدة وبنقارن المبلغ في الذاكرة.
        var all = await _db.Invoices.AsNoTracking()
            .Where(i => i.Kind != "return" && i.Kind != "credit")
            .Select(i => new { i.InvoiceNumber, i.Total, i.Kind }).ToListAsync(cancellationToken);
        var rows = all.Where(i => i.Total < 0m).ToList();
        return new IntegrityFinding("amount.negativeInvoice", "warn", "فاتورة بمبلغ سالب",
            "فاتورة بيع/ضريبة بإجمالي سالب — غالبًا تعديل اتسجل كفاتورة",
            rows.Count, rows.Sum(r => Math.Abs(r.Total)),
            rows.Take(SampleSize).Select(r => $"{r.InvoiceNumber}: {Money(r.Total)} ({r.Kind})").ToList());
    }

    // ١٢) كسور قرش: مبالغ بأكتر من منزلتين عشريتين.
    private async Task<IntegrityFinding> FractionalAmountAsync(CancellationToken cancellationToken)
    {
        // Math.Round مش بتترجم على SQLite — بنسحب الإجماليات (رقمين لكل فاتورة) ونفحص في الذاكرة.
        var all = await _db.Invoices.AsNoTracking()
            .Select(i => new { i.InvoiceNumber, i.Total }).ToListAsync(cancellationToken);
        var rows = all.Where(i => i.Total != Math.Round(i.Total, 2)).ToList();
        return new IntegrityFinding("amount.fraction", "warn", "مبالغ بكسور قرش",
            "أكتر من منزلتين عشريتين — بتتراكم فروق في التقارير والتحصيل",
            rows.Count, rows.Sum(r => Math.Abs(r.Total - Math.Round(r.Total, 2))),
            rows.Take(SampleSize).Select(r => $"{r.InvoiceNumber}: {r.Total}").ToList());
    }

    // ١٣) سطور مستندات يتيمة (سطر بلا ترويسة) في الفواتير والقيود.
    private async Task<IntegrityFinding> OrphanLineAsync(CancellationToken cancellationToken)
    {
        var invoiceLines = await _db.InvoiceLines.AsNoTracking()
            .Where(l => !_db.Invoices.IgnoreQueryFilters().Any(i => i.Id == l.InvoiceId))
            .CountAsync(cancellationToken);
        var journalLines = await _db.JournalLines.AsNoTracking()
            .Where(l => !_db.JournalEntries.IgnoreQueryFilters().Any(e => e.Id == l.JournalEntryId))
            .CountAsync(cancellationToken);
        return new IntegrityFinding("line.orphan", "danger", "سطور بلا مستند",
            "سطر فاتورة أو بند قيد مالوش ترويسة — مش بيظهر في أي شاشة بس بيفضل في القاعدة",
            invoiceLines + journalLines, 0m, Array.Empty<string>());
    }

    // ١٤) مستند بلا طرف (عميل/مورد مش موجود).
    private async Task<IntegrityFinding> DocumentWithoutPartyAsync(CancellationToken cancellationToken)
    {
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !_db.Customers.IgnoreQueryFilters().Any(c => c.Id == i.CustomerId))
            .CountAsync(cancellationToken);
        return new IntegrityFinding("document.withoutParty", "danger", "مستندات بلا طرف",
            "فاتورة على عميل مش موجود — كشف الحساب وأعمار الديون مش هيلاقوها",
            invoices, 0m, Array.Empty<string>());
    }

    // ١٥) أمر شراء: الصافي ≠ مجموع سطوره.
    private async Task<IntegrityFinding> PurchaseSubtotalVsLinesAsync(CancellationToken cancellationToken)
    {
        var orders = await _db.PurchaseOrders.AsNoTracking()
            .Select(o => new
            {
                o.PoNumber,
                o.Subtotal,
                Lines = o.Lines.Select(l => new { l.Qty, l.UnitPrice }).ToList()
            })
            .ToListAsync(cancellationToken);

        // وقت الحفظ كل سطر بيتقرّب لوحده (RoundingPolicy.Money) — بنعمل نفس الحساب في الذاكرة.
        var rows = orders
            .Select(o => new
            {
                o.PoNumber,
                o.Subtotal,
                Lines = o.Lines.Sum(l => Math.Round(l.Qty * l.UnitPrice, 2, MidpointRounding.AwayFromZero))
            })
            .Where(o => o.Lines > 0m && Math.Abs(o.Subtotal - o.Lines) > 0.009m)
            .ToList();

        return new IntegrityFinding("purchase.subtotalVsLines", "danger", "صافي أمر شراء ≠ مجموع سطوره",
            "أمر الشراء بيقول رقم والسطور بتقول رقم تاني — استلام البضاعة والمطابقة مع المورد بيختلفوا",
            rows.Count, rows.Sum(r => Math.Abs(r.Subtotal - r.Lines)),
            rows.Take(SampleSize).Select(r => $"{r.PoNumber}: صافي {Money(r.Subtotal)} / سطور {Money(r.Lines)}").ToList());
    }

    // ١٦) أمر شراء: الإجمالي ≠ الصافي + الضريبة.
    private async Task<IntegrityFinding> PurchaseTotalVsComponentsAsync(CancellationToken cancellationToken)
    {
        var rows = await _db.PurchaseOrders.AsNoTracking()
            .Where(o => o.Total != o.Subtotal + o.VatAmount)
            .Select(o => new { o.PoNumber, o.Total, Sum = o.Subtotal + o.VatAmount })
            .ToListAsync(cancellationToken);
        return new IntegrityFinding("purchase.totalVsComponents", "danger", "إجمالي أمر شراء مش مطابق لمكوّناته",
            "الإجمالي ≠ الصافي + الضريبة — المورد هيفوتر برقم غير اللي في الأمر",
            rows.Count, rows.Sum(r => Math.Abs(r.Total - r.Sum)),
            rows.Take(SampleSize).Select(r => $"{r.PoNumber}: {Money(r.Total)} ≠ {Money(r.Sum)}").ToList());
    }

    // ١٧) إشعار دائن (مرتجع): الصافي ≠ مجموع سطوره.
    private async Task<IntegrityFinding> ReturnSubtotalVsLinesAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from note in _db.CreditNotes.AsNoTracking()
            let lines = note.Lines.Sum(l => l.Amount)
            let diff = note.Subtotal - lines
            where note.Lines.Any() && (diff > 0.009m || diff < -0.009m)
            select new { note.NoteNumber, note.Subtotal, Lines = lines }).ToListAsync(cancellationToken);
        return new IntegrityFinding("return.subtotalVsLines", "danger", "صافي إشعار دائن ≠ مجموع سطوره",
            "المرتجع بيخصم رقم من العميل غير اللي في سطوره — رصيد العميل والمخزون بيختلفوا",
            rows.Count, rows.Sum(r => Math.Abs(r.Subtotal - r.Lines)),
            rows.Take(SampleSize).Select(r => $"{r.NoteNumber}: صافي {Money(r.Subtotal)} / سطور {Money(r.Lines)}").ToList());
    }

    // ١٨) إشعار دائن: الإجمالي ≠ الصافي + الضريبة.
    private async Task<IntegrityFinding> ReturnTotalVsComponentsAsync(CancellationToken cancellationToken)
    {
        var rows = await _db.CreditNotes.AsNoTracking()
            .Where(n => n.Total != n.Subtotal + n.VatAmount)
            .Select(n => new { n.NoteNumber, n.Total, Sum = n.Subtotal + n.VatAmount })
            .ToListAsync(cancellationToken);
        return new IntegrityFinding("return.totalVsComponents", "danger", "إجمالي إشعار دائن مش مطابق لمكوّناته",
            "الإجمالي ≠ الصافي + الضريبة — الخصم من العميل والضريبة المرتجعة بيطلعوا غلط",
            rows.Count, rows.Sum(r => Math.Abs(r.Total - r.Sum)),
            rows.Take(SampleSize).Select(r => $"{r.NoteNumber}: {Money(r.Total)} ≠ {Money(r.Sum)}").ToList());
    }

    // ١٩) مسير رواتب: إجمالي/صافي المسير ≠ مجموع سطور الموظفين.
    private async Task<IntegrityFinding> PayrollHeaderVsLinesAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from run in _db.PayrollRuns.AsNoTracking()
            let gross = run.Lines.Sum(l => l.GrossAmount)
            let net = run.Lines.Sum(l => l.NetPay)
            let grossDiff = run.TotalGross - gross
            let netDiff = run.TotalNet - net
            where run.Lines.Any() && (grossDiff > 0.009m || grossDiff < -0.009m || netDiff > 0.009m || netDiff < -0.009m)
            select new { run.Month, run.TotalGross, Gross = gross, run.TotalNet, Net = net }).ToListAsync(cancellationToken);
        return new IntegrityFinding("payroll.headerVsLines", "danger", "إجمالي المسير ≠ مجموع سطور الموظفين",
            "المسير بيقول رقم والسطور بتقول رقم تاني — الرواتب اللي بتتصرف غير اللي اتحسب",
            rows.Count, rows.Sum(r => Math.Abs(r.TotalGross - r.Gross) + Math.Abs(r.TotalNet - r.Net)),
            rows.Take(SampleSize).Select(r =>
                $"{r.Month}: إجمالي {Money(r.TotalGross)}/{Money(r.Gross)} · صافي {Money(r.TotalNet)}/{Money(r.Net)}").ToList());
    }

    // ٢٠) مراجع يتيمة في الأعمدة اللي من غير قيد مفتاح خارجي.
    //
    // الفحص بيدور على الصفوف اللي بتشاور على سجل مش موجود في ١٧ عمود شبه-مفتاح (٦ جداول).
    // ليه فحص لوحده؟ لأن الوضع اللي بيضيع فيه الربط (استيراد قاعدة قديمة) بيوصل NULL مش رقم
    // مكسور: الصف بيتكتب بلا مرجع، فـ foreign_key_check بيطلع نضيف والبيانات ناقصة. القاعدة اللي
    // اتثبتت على الاستيراد: «صفر يتيم» مش دليل نضافة لو القيمة اللي بتوصل NULL، والعمود اللي
    // مفيش فيه ولا صف «مش مقيس» مش «آمن».
    //
    // قراءة فقط. Count = صفر يعني الفحص ناجح، والـdanger مش بيتفعّل غير لما فيه يتيم فعلًا.
    // الأب بيتقرأ بـ IgnoreQueryFilters: السجل المحذوف ناعمًا لسه موجود في القاعدة، فالصف اللي
    // بيشاور عليه مش يتيم. الطفل بيتقرأ بالفلتر العادي: مستند محذوف مش محتاج مرجع سليم.
    // PRAGMA foreign_key_check مش هنا لأن IAppDbContext مش بيعرض الاتصال، وقيود المفاتيح
    // المعرّفة في الموديل مفعّلة على كل كتابة من البرنامج — الناقص هنا هو الأعمدة اللي مفيهاش قيد.
    private async Task<IntegrityFinding> ForeignKeyOrphansAsync(CancellationToken cancellationToken)
    {
        var columns = await OrphanCountsAsync(cancellationToken);

        var total = columns.Sum(c => c.Orphans);
        return new IntegrityFinding("reference.fkOrphans", "danger", "مراجع يتيمة في أعمدة من غير مفتاح خارجي",
            "صفوف بتشاور على سجل مش موجود — الربط ضاع في استيراد قديم أو القاعدة اتعدلت من بره البرنامج. " +
            "المرجع المفقود بيوصل NULL مش رقم مكسور، فـ«صفر يتيم» في فحص المفاتيح مش دليل إن البيانات كاملة",
            total, 0m,
            columns.Where(c => c.Orphans > 0).OrderByDescending(c => c.Orphans).Take(SampleSize)
                .Select(c => $"{c.Column}: {c.Orphans}").ToList());
    }

    /// <summary>
    /// عدّ اليتيم في الأعمدة السبعتاشر شبه-المفتاح (٦ جداول) — مصدر واحد للفحص الشامل (فحص ٢٠)
    /// ولشاشة «حالة النظام»، عشان أي عمود جديد يتضاف في مكان واحد.
    /// </summary>
    private async Task<List<(string Column, int Orphans)>> OrphanCountsAsync(CancellationToken cancellationToken)
    {
        return new List<(string Column, int Orphans)>
        {
            ("Invoices.ProductionOrderId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.ProductionOrderId != null
                    && !_db.ProductionOrders.IgnoreQueryFilters().Any(p => p.Id == i.ProductionOrderId), cancellationToken)),
            ("Invoices.PrintingJobId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.PrintingJobId != null
                    && !_db.PrintingJobs.IgnoreQueryFilters().Any(p => p.Id == i.PrintingJobId), cancellationToken)),
            ("Invoices.SublimationOrderId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.SublimationOrderId != null
                    && !_db.SublimationOrders.IgnoreQueryFilters().Any(p => p.Id == i.SublimationOrderId), cancellationToken)),
            ("Invoices.DtfOrderId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.DtfOrderId != null
                    && !_db.DtfOrders.IgnoreQueryFilters().Any(p => p.Id == i.DtfOrderId), cancellationToken)),
            ("Invoices.SourceQuoteId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.SourceQuoteId != null
                    && !_db.Quotes.IgnoreQueryFilters().Any(p => p.Id == i.SourceQuoteId), cancellationToken)),
            ("Invoices.JournalEntryId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.JournalEntryId != null
                    && !_db.JournalEntries.Any(p => p.Id == i.JournalEntryId), cancellationToken)),
            ("Invoices.CogsJournalEntryId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.CogsJournalEntryId != null
                    && !_db.JournalEntries.Any(p => p.Id == i.CogsJournalEntryId), cancellationToken)),
            // الأب الحقيقي للأعمدة التلاتة دي ApprovalRecords مش ApprovalRequests — الربط الغلط
            // مش بيبان في أي تست لأن الجدولين فاضيين في القواعد المتولدة.
            ("Invoices.DiscountApprovalId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.DiscountApprovalId != null
                    && !_db.ApprovalRecords.Any(p => p.Id == i.DiscountApprovalId), cancellationToken)),
            ("Invoices.CreditLimitApprovalId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.CreditLimitApprovalId != null
                    && !_db.ApprovalRecords.Any(p => p.Id == i.CreditLimitApprovalId), cancellationToken)),
            ("Invoices.CreditHoldApprovalId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.CreditHoldApprovalId != null
                    && !_db.ApprovalRecords.Any(p => p.Id == i.CreditHoldApprovalId), cancellationToken)),
            ("Invoices.ApprovalRequestId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.ApprovalRequestId != null
                    && !_db.ApprovalRequests.Any(p => p.Id == i.ApprovalRequestId), cancellationToken)),
            ("Invoices.SalesRepId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.SalesRepId != null
                    && !_db.SalesRepresentatives.Any(p => p.Id == i.SalesRepId), cancellationToken)),
            ("Invoices.CreatedByUserId", await _db.Invoices.AsNoTracking()
                .CountAsync(i => i.CreatedByUserId != null
                    && !_db.Users.IgnoreQueryFilters().Any(p => p.Id == i.CreatedByUserId), cancellationToken)),
            ("InvoiceLines.PrintingJobId", await _db.InvoiceLines.AsNoTracking()
                .CountAsync(l => l.PrintingJobId != null
                    && !_db.PrintingJobs.IgnoreQueryFilters().Any(p => p.Id == l.PrintingJobId), cancellationToken)),
            ("InvoiceLines.ProductionOrderId", await _db.InvoiceLines.AsNoTracking()
                .CountAsync(l => l.ProductionOrderId != null
                    && !_db.ProductionOrders.IgnoreQueryFilters().Any(p => p.Id == l.ProductionOrderId), cancellationToken)),
            ("Quotes.ConvertedOrderId", await _db.Quotes.AsNoTracking()
                .CountAsync(q => q.ConvertedOrderId != null
                    && !_db.ProductionOrders.IgnoreQueryFilters().Any(p => p.Id == q.ConvertedOrderId), cancellationToken)),
            ("Quotes.CreatedByUserId", await _db.Quotes.AsNoTracking()
                .CountAsync(q => q.CreatedByUserId != null
                    && !_db.Users.IgnoreQueryFilters().Any(p => p.Id == q.CreatedByUserId), cancellationToken))
        };
    }
}
