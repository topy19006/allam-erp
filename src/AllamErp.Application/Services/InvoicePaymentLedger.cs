using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// «المدفوع على كل فاتورة لحد تاريخ» — المصدر الوحيد للحقيقة في التقارير اللي بتتحسب بتاريخ
/// (كشف الحساب، أعمار الديون، المستحق على العملاء).
/// <para>
/// التحصيل في البرنامج بيتسجل بطريقتين: <c>InvoicePayment</c> من شاشة الفاتورة، وسند قبض بـ
/// <c>VoucherAllocation</c> على الفاتورة. والاتنين ليهم تاريخ. <c>Invoice.PaidAmount</c> رقم جاري
/// بيتحدث لحظة التحصيل بغض النظر عن التاريخ، فمينفعش يتحسب بيه تقرير بتاريخ.
/// </para>
/// </summary>
public static class InvoicePaymentLedger
{
    /// <summary>
    /// نفس <see cref="ForInvoicesAsync(IAppDbContext, IReadOnlyCollection{int}, DateOnly, CancellationToken)"/>
    /// بس على استعلام فواتير بدل قايمة معرّفات: الاستعلام بيتنفّذ **مرتين بس** (سندات + دفعات)
    /// مهما كان عدد الفواتير. القايمة بالمعرّفات كانت بتتقسم ٥٠٠ معرّف لكل استعلام (سقف SQLite
    /// ٩٩٩ متغيّر)، فشاشة أعمار على ١٥٠ ألف فاتورة كانت بتعمل ٣٠٠ دفعة × ٢ = ٦٠٠ استعلام
    /// (اتقاس: ٦٠٣ استعلام و٢٦٠٦ مللي على قاعدة ٤٠٠ ميجا).
    /// </summary>
    public static async Task<(Dictionary<int, decimal> PaidAsOf, HashSet<int> HasPayments)> ForInvoicesAsync(
        IAppDbContext db, IQueryable<AllamErp.Domain.Entities.Invoice> invoiceQuery, DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        var voucherRows = await (from allocation in db.VoucherAllocations.AsNoTracking()
                                 join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                                 join invoice in invoiceQuery on allocation.TargetId equals invoice.Id
                                 where allocation.TargetType == "invoice" && voucher.Status != "cancelled"
                                 select new { allocation.TargetId, voucher.VoucherDate, allocation.Amount, voucher.FxRate })
            .ToListAsync(cancellationToken);

        var paymentRows = await (from payment in db.InvoicePayments.AsNoTracking()
                                 join invoice in invoiceQuery on payment.InvoiceId equals invoice.Id
                                 select new { payment.InvoiceId, payment.PaymentDate, payment.Amount, payment.FxRate, payment.BaseAmount })
            .ToListAsync(cancellationToken);

        var paid = new Dictionary<int, decimal>();
        var hasPayments = new HashSet<int>();

        foreach (var row in voucherRows)
        {
            hasPayments.Add(row.TargetId);
            if (row.VoucherDate > asOf) continue;
            paid[row.TargetId] = paid.GetValueOrDefault(row.TargetId) + ToBase(row.Amount, row.FxRate);
        }

        foreach (var row in paymentRows)
        {
            hasPayments.Add(row.InvoiceId);
            if (row.PaymentDate > asOf) continue;
            paid[row.InvoiceId] = paid.GetValueOrDefault(row.InvoiceId)
                + (row.BaseAmount > 0m ? row.BaseAmount : ToBase(row.Amount, row.FxRate));
        }

        return (paid, hasPayments);
    }

    /// <summary>مدفوع كل فاتورة لحد <paramref name="asOf"/>، وكمان الفواتير اللي ليها أي دفعة مسجّلة أصلًا.</summary>
    public static async Task<(Dictionary<int, decimal> PaidAsOf, HashSet<int> HasPayments)> ForInvoicesAsync(
        IAppDbContext db, IReadOnlyCollection<int> invoiceIds, DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        if (invoiceIds.Count == 0) return (new Dictionary<int, decimal>(), new HashSet<int>());

        // دُفعات بحد ٥٠٠ معرّف: SQLite بيقبل ٩٩٩ متغير في الاستعلام، وقاعدة فيها ١٥٠ ألف فاتورة
        // كانت بتكسر «لوحة المالك» بالكامل (too many SQL variables).
        const int batchSize = 500;
        var ids = invoiceIds as IReadOnlyList<int> ?? invoiceIds.ToList();
        var voucherRows = new List<(int TargetId, DateOnly VoucherDate, decimal Amount)>();
        var paymentRows = new List<(int InvoiceId, DateOnly PaymentDate, decimal Amount)>();
        for (var offset = 0; offset < ids.Count; offset += batchSize)
        {
            var slice = ids.Skip(offset).Take(batchSize).ToList();

            var vouchers = await (from allocation in db.VoucherAllocations.AsNoTracking()
                                  join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                                  where allocation.TargetType == "invoice" && slice.Contains(allocation.TargetId)
                                        && voucher.Status != "cancelled"
                                  select new { allocation.TargetId, voucher.VoucherDate, allocation.Amount, voucher.FxRate })
                .ToListAsync(cancellationToken);
            foreach (var row in vouchers)
                voucherRows.Add((row.TargetId, row.VoucherDate, ToBase(row.Amount, row.FxRate)));

            var payments = await db.InvoicePayments.AsNoTracking()
                .Where(p => slice.Contains(p.InvoiceId))
                .Select(p => new { p.InvoiceId, p.PaymentDate, p.Amount, p.FxRate, p.BaseAmount })
                .ToListAsync(cancellationToken);
            foreach (var row in payments)
                paymentRows.Add((row.InvoiceId, row.PaymentDate,
                    row.BaseAmount > 0m ? row.BaseAmount : ToBase(row.Amount, row.FxRate)));
        }

        var paid = new Dictionary<int, decimal>();
        var hasPayments = new HashSet<int>();

        foreach (var row in voucherRows)
        {
            hasPayments.Add(row.TargetId);
            if (row.VoucherDate > asOf) continue;
            paid[row.TargetId] = paid.GetValueOrDefault(row.TargetId) + row.Amount;
        }

        foreach (var row in paymentRows)
        {
            hasPayments.Add(row.InvoiceId);
            if (row.PaymentDate > asOf) continue;
            paid[row.InvoiceId] = paid.GetValueOrDefault(row.InvoiceId) + row.Amount;
        }

        return (paid, hasPayments);
    }

    /// <summary>سطر دفعة مؤرخة على فاتورة (من سند قبض أو من دفعة فاتورة).</summary>
    /// <summary>
    /// سطر دفعة مؤرخة: <paramref name="Amount"/> بعملة المستند، و<paramref name="BaseAmount"/>
    /// بالعملة الأساسية (بسعر صرف يوم التحصيل).
    /// </summary>
    public sealed record DatedPayment(int InvoiceId, DateOnly Date, decimal Amount, decimal BaseAmount = 0m);

    /// <summary>
    /// المبلغ بالعملة الأساسية. سعر صرف مش مسجّل (صفر أو أقل) معناه إن المبلغ أصلاً بالعملة الأساسية.
    /// القاعدة: المستحق بيتثبت بسعر **يوم الفاتورة**، والدفعة بسعر **يوم التحصيل**، والفرق بينهم
    /// فرق عملة على السند (بيتسجل في `FxDifference`) مش تعديل في الرصيد.
    /// </summary>
    public static decimal ToBase(decimal amount, decimal fxRate) => fxRate <= 0m ? amount : amount * fxRate;

    /// <summary>
    /// كل الدفعات المؤرخة على فواتير تاريخها ≤ <paramref name="invoiceDateUpTo"/>، مرة واحدة.
    /// التقرير اللي بيحتاج أكتر من تاريخ (لوحة المالك بتقارن النهاردة بنفس اليوم من الشهر اللي فات)
    /// بيقرا اللقطة دي مرة ويحسب منها التواريخ كلها في الذاكرة.
    /// </summary>
    public static async Task<IReadOnlyList<DatedPayment>> RowsUpToAsync(IAppDbContext db, DateOnly invoiceDateUpTo,
        CancellationToken cancellationToken = default, DateOnly? dueBefore = null)
    {
        var invoiceScope = db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= invoiceDateUpTo);
        // نفس فلتر «متأخر بس» اللي في OpenInvoicesAsync: من غيره بنقرا دفعات فواتير
        // مش داخلة في التقرير أصلًا.
        if (dueBefore is { } limit)
            invoiceScope = invoiceScope.Where(i => i.DueDate != null ? i.DueDate < limit : i.InvoiceDate < limit);

        var vouchers = await (from allocation in db.VoucherAllocations.AsNoTracking()
                              join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                              join invoice in invoiceScope on allocation.TargetId equals invoice.Id
                              where allocation.TargetType == "invoice" && voucher.Status != "cancelled"
                              select new DatedPayment(allocation.TargetId, voucher.VoucherDate, allocation.Amount,
                                  ToBase(allocation.Amount, voucher.FxRate)))
            .ToListAsync(cancellationToken);

        var payments = await (from payment in db.InvoicePayments.AsNoTracking()
                              join invoice in invoiceScope on payment.InvoiceId equals invoice.Id
                              select new DatedPayment(payment.InvoiceId, payment.PaymentDate, payment.Amount,
                                  payment.BaseAmount > 0m
                                      ? payment.BaseAmount
                                      : ToBase(payment.Amount, payment.FxRate)))
            .ToListAsync(cancellationToken);

        vouchers.AddRange(payments);
        return vouchers;
    }

    /// <summary>
    /// نفس نتيجة <see cref="ForInvoicesAsync"/> لكن بنطاق تواريخ بدل قائمة معرّفات: كل فاتورة
    /// تاريخها ≤ <paramref name="invoiceDateUpTo"/>. القائمة كانت بتتبعت في ٣٠٠ استعلام متتالي
    /// (حد ٥٠٠ معرّف) و«لوحة المالك» وصلت ٦ ثواني على قاعدة ١٥٠ ألف فاتورة.
    /// </summary>
    public static async Task<(Dictionary<int, decimal> PaidAsOf, HashSet<int> HasPayments)> ForInvoicesUpToAsync(
        IAppDbContext db, DateOnly invoiceDateUpTo, DateOnly asOf, CancellationToken cancellationToken = default)
    {
        var invoiceScope = db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= invoiceDateUpTo);

        var voucherRows = await (from allocation in db.VoucherAllocations.AsNoTracking()
                                 join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                                 join invoice in invoiceScope on allocation.TargetId equals invoice.Id
                                 where allocation.TargetType == "invoice" && voucher.Status != "cancelled"
                                 select new { allocation.TargetId, voucher.VoucherDate, allocation.Amount, voucher.FxRate })
            .ToListAsync(cancellationToken);

        var paymentRows = await (from payment in db.InvoicePayments.AsNoTracking()
                                 join invoice in invoiceScope on payment.InvoiceId equals invoice.Id
                                 select new { payment.InvoiceId, payment.PaymentDate, payment.Amount,
                                     payment.FxRate, payment.BaseAmount })
            .ToListAsync(cancellationToken);

        var paid = new Dictionary<int, decimal>();
        var hasPayments = new HashSet<int>();

        foreach (var row in voucherRows)
        {
            hasPayments.Add(row.TargetId);
            if (row.VoucherDate > asOf) continue;
            paid[row.TargetId] = paid.GetValueOrDefault(row.TargetId) + ToBase(row.Amount, row.FxRate);
        }

        foreach (var row in paymentRows)
        {
            hasPayments.Add(row.InvoiceId);
            if (row.PaymentDate > asOf) continue;
            paid[row.InvoiceId] = paid.GetValueOrDefault(row.InvoiceId)
                                  + (row.BaseAmount > 0m ? row.BaseAmount : ToBase(row.Amount, row.FxRate));
        }

        return (paid, hasPayments);
    }

    /// <summary>
    /// المدفوع لحد التاريخ. الفاتورة اللي مالهاش أي دفعة **بتاريخ** (بيانات مستوردة أو مدخلة يدوي
    /// بـPaidAmount بس) مش بتتخصم في تقرير بتاريخ: الكشف نفسه مبني على مستندات مؤرخة، فخصمها هنا
    /// كان بيخلّي «أعمار الديون» أقل من رصيد الكشف (كشف حقيقي: ٥٩٬٧٧٩٫٩٠ مقابل ٩٢٬٠١٩٫٩٠).
    /// الفرق ده بيظهر في فحص سلامة البيانات (PaidAmount ≠ مجموع الدفعات) عشان يتصلح من مصدره.
    /// </summary>
    public static decimal PaidFor(int invoiceId, Dictionary<int, decimal> paidAsOf) =>
        paidAsOf.GetValueOrDefault(invoiceId);

    /// <summary>فاتورة لسه عليها متبقي في تاريخ، بالمتبقي بعد الدفعات والإشعارات الدائنة.</summary>
    public sealed record OpenInvoice(int InvoiceId, string InvoiceNumber, int CustomerId,
        DateOnly InvoiceDate, DateOnly DueDate, decimal Remaining);

    /// <summary>
    /// كل الفواتير اللي لسه عليها متبقي في تاريخ واحد، بقاعدة واحدة:
    /// المتبقي = إجمالي الفاتورة − الدفعات المؤرخة لحد التاريخ (دفعة فاتورة أو سند قبض مرصود)
    /// − الإشعارات الدائنة الصادرة لحد التاريخ، ومش بينزل تحت الصفر.
    /// أعمار الديون ولوحة المالك و«أعلى متأخرات» في الرئيسية كلهم بيقروا من هنا —
    /// رقم واحد لنفس الاسم في كل الشاشات بدل تلات قواعد مختلفة.
    /// </summary>
    public static async Task<IReadOnlyList<OpenInvoice>> OpenInvoicesAsync(IAppDbContext db, DateOnly asOf,
        CancellationToken cancellationToken = default, DateOnly? dueBefore = null)
    {
        var (_, rows) = await ComputeOpenAsync(db, asOf, cancellationToken, dueBefore, countOnly: false);
        return rows;
    }

    /// <summary>
    /// عدد الفواتير المفتوحة في تاريخ — **نفس حساب <see cref="OpenInvoicesAsync"/> بالحرف**،
    /// بس من غير بناء صفوف. الرئيسية بتعرض عدد المتأخرات بس، وكانت بتبني ١٥٠ ألف كائن
    /// (٣٦٥ms من ٨٦٢ms على قاعدة ١٥٠ ألف فاتورة) عشان تعدّهم.
    /// </summary>
    public static async Task<int> CountOpenInvoicesAsync(IAppDbContext db, DateOnly asOf,
        CancellationToken cancellationToken = default, DateOnly? dueBefore = null)
    {
        var (count, _) = await ComputeOpenAsync(db, asOf, cancellationToken, dueBefore, countOnly: true);
        return count;
    }

    private static async Task<(int Count, IReadOnlyList<OpenInvoice> Rows)> ComputeOpenAsync(IAppDbContext db, DateOnly asOf,
        CancellationToken cancellationToken, DateOnly? dueBefore, bool countOnly)
    {
        var query = db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= asOf);

        // فلتر «متأخر بس» جوه القاعدة: الرئيسية بتعرض أعلى ٥ متأخرين، وكانت بتحمّل كل
        // الفواتير والدفعات عشان تطلع ٥ صفوف. لو تاريخ الاستحقاق متسجل بنقارن بيه،
        // ولو فاضي فالاستحقاق = تاريخ الفاتورة + شروط العميل (بعد أو يساوي تاريخ الفاتورة)،
        // فتاريخ الفاتورة الأقدم من الحد شرط كافٍ وآمن.
        if (dueBefore is { } limit)
            query = query.Where(i => i.DueDate != null ? i.DueDate < limit : i.InvoiceDate < limit);

        // ===== فلتر المرشّحين في القاعدة =====
        // قبل كده كنا بنحمّل **كل** فاتورة متأخرة (١٤٣ ألف على قاعدة مصنع) عشان نعرف مين لسه
        // مفتوح، والفلترة كانت في حلقة C#. هنا المتبقي التقريبي بيتحسب في SQL والفواتير
        // المسددة بتتشال قبل ما تتحمّل. الفلتر **متساهل** (أكبر من الصفر، مش أكبر من أو يساوي)
        // عشان يبقى مجموعة أكبر من اللازم مش أصغر: القرار النهائي لسه في C# بنفس القاعدة بالحرف.
        // ملاحظة: الفواتير المسددة بالكامل متبقيها صفر بالظبط، فـ«> -0.01» كان بيمرّرها كلها —
        // الشرط لازم يكون «> 0» (اتقاس: ١٤٣٬٦١٥ صف قبل، ٢١٬٥٧٣ بعده).
        var creditsPerInvoice = db.CreditNotes.AsNoTracking()
            .Where(c => c.Status != "cancelled" && c.IssueDate <= asOf)
            .GroupBy(c => c.InvoiceId)
            .Select(g => new { InvoiceId = g.Key, Total = g.Sum(x => x.Total) });

        query = query.Where(i =>
            (i.FxRate <= 0m ? i.Total : i.Total * i.FxRate / 1m)
            - (db.InvoicePayments.AsNoTracking()
                   .Where(p => p.InvoiceId == i.Id && p.PaymentDate <= asOf)
                   .Sum(p => (decimal?)(p.BaseAmount > 0m ? p.BaseAmount : p.Amount * p.FxRate / 1m)) ?? 0m)
            - (creditsPerInvoice.Where(c => c.InvoiceId == i.Id).Select(c => (decimal?)c.Total).FirstOrDefault() ?? 0m)
              * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m
            > 0m);

        var invoices = await query
            .Select(i => new { i.Id, i.InvoiceNumber, i.CustomerId, i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount, i.FxRate })
            .ToListAsync(cancellationToken);
        if (invoices.Count == 0) return (0, Array.Empty<OpenInvoice>());

        var terms = await db.Customers.AsNoTracking()
            .Select(c => new { c.Id, c.PaymentTermsDays })
            .ToDictionaryAsync(c => c.Id, c => c.PaymentTermsDays, cancellationToken);

        // ===== الدفعات مجمّعة في القاعدة =====
        // صف واحد لكل فاتورة بدل سطر لكل دفعة (١٢٧ ألف دفعة كانت بتتعمل لها كائنات وتتجمع
        // في الذاكرة — ٣٧٩ms من أصل ٩٧٢ms). نفس شرط التاريخ بالحرف، و`hasPayments` بيفضل
        // من **كل** الدفعات بأي تاريخ زي الأول عشان قاعدة `PaidAmount` للمستورد ما تتغيّرش.
        var paid = new Dictionary<int, decimal>();
        var hasPayments = new HashSet<int>();

        var paymentSums = await (
            from payment in db.InvoicePayments.AsNoTracking()
            join invoice in query on payment.InvoiceId equals invoice.Id
            group payment by payment.InvoiceId into g
            select new
            {
                InvoiceId = g.Key,
                PaidAsOf = g.Sum(x => x.PaymentDate <= asOf
                    ? (x.BaseAmount > 0m ? x.BaseAmount : x.Amount * x.FxRate / 1m)
                    : 0m)
            }).ToListAsync(cancellationToken);
        foreach (var row in paymentSums)
        {
            hasPayments.Add(row.InvoiceId);
            paid[row.InvoiceId] = row.PaidAsOf;
        }

        var voucherSums = await (
            from allocation in db.VoucherAllocations.AsNoTracking()
            join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
            join invoice in query on allocation.TargetId equals invoice.Id
            where allocation.TargetType == "invoice" && voucher.Status != "cancelled"
            select new { allocation.TargetId, voucher.VoucherDate, allocation.Amount, voucher.FxRate })
            .ToListAsync(cancellationToken);
        foreach (var row in voucherSums)
        {
            hasPayments.Add(row.TargetId);
            if (row.VoucherDate > asOf) continue;
            paid[row.TargetId] = paid.GetValueOrDefault(row.TargetId) + ToBase(row.Amount, row.FxRate);
        }

        var credits = await db.CreditNotes.AsNoTracking()
            .Where(c => c.Status != "cancelled" && c.IssueDate <= asOf)
            .GroupBy(c => c.InvoiceId)
            .Select(g => new { InvoiceId = g.Key, Total = g.Sum(x => x.Total) })
            .ToDictionaryAsync(x => x.InvoiceId, x => x.Total, cancellationToken);

        var rows = countOnly ? null : new List<OpenInvoice>(invoices.Count);
        var openCount = 0;
        foreach (var invoice in invoices)
        {
            // العملة الأساسية: الفاتورة بسعر صرف يوم الفاتورة، والدفعة بسعر يوم التحصيل،
            // والإشعار الدائن بسعر فاتورته. قبل كده كان `Total` بعملة المستند، فمستحق فاتورة
            // دولار كان بيتجمع مع الجنيه كأنهم نفس العملة.
            var fx = invoice.FxRate;
            var invoiceBase = ToBase(invoice.Total, fx);

            // نفس قاعدة التقارير القديمة: لو مفيش دفعة مسجّلة بتاريخ، بناخد الرقم الجاري على الفاتورة.
            var paidAmount = hasPayments.Contains(invoice.Id)
                ? paid.GetValueOrDefault(invoice.Id)
                : ToBase(invoice.PaidAmount, fx);
            var credited = ToBase(credits.GetValueOrDefault(invoice.Id), fx);
            var remaining = RoundingPolicy.Money(invoiceBase - paidAmount - credited);
            if (remaining <= 0m) continue;

            var dueDate = invoice.DueDate
                          ?? invoice.InvoiceDate.AddDays(terms.GetValueOrDefault(invoice.CustomerId));
            if (dueBefore is { } cutoff && dueDate >= cutoff) continue;
            openCount++;
            rows?.Add(new OpenInvoice(invoice.Id, invoice.InvoiceNumber, invoice.CustomerId,
                invoice.InvoiceDate, dueDate, remaining));
        }

        return (openCount, (IReadOnlyList<OpenInvoice>?)rows ?? Array.Empty<OpenInvoice>());
    }

    /// <summary>
    /// أرصدة افتتاحية غير مرتبطة بفواتير: أرصدة العملاء المخزّنة لعملاء ملهاش أي فاتورة لحد التاريخ.
    /// بتتعرض سطر منفصل معلّم ومش بتتجمع مع المتأخرات — قبل كده كانت بتدخل كأنها فاتورة،
    /// فكانت إما تختفي من المستحق على العملاء أو تتحسب مرتين.
    /// </summary>
    public static async Task<decimal> OpeningBalancesAsync(IAppDbContext db, DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        var customersWithInvoices = await db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= asOf)
            .Select(i => i.CustomerId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (customersWithInvoices.Count == 0)
        {
            return RoundingPolicy.Money(Math.Max(0m, await db.Customers.AsNoTracking()
                .Where(c => !c.IsDeleted)
                .SumAsync(c => (decimal?)c.Balance, cancellationToken) ?? 0m));
        }

        var linked = customersWithInvoices.ToHashSet();
        var balances = await db.Customers.AsNoTracking()
            .Where(c => !c.IsDeleted && c.Balance != 0m)
            .Select(c => new { c.Id, c.Balance })
            .ToListAsync(cancellationToken);

        return RoundingPolicy.Money(Math.Max(0m, balances.Where(c => !linked.Contains(c.Id)).Sum(c => c.Balance)));
    }

    /// <summary>
    /// «المحصّل في فترة» — كاش دخل في الفترة من كل المصادر اللي بيسجّل بيها البرنامج تحصيل:
    /// <list type="number">
    /// <item><c>InvoicePayments</c> — تحصيل فاتورة من شاشة الفاتورة أو تخصيص من شاشة التحصيل.</item>
    /// <item><c>VoucherAllocations</c> — تخصيص سند قبض على فاتورة (سند القبض بيكتب تخصيصات
    /// و<see cref="AllamErp.Domain.Entities.Invoice.PaidAmount"/>، ومش بيكتب <c>InvoicePayment</c>،
    /// فالمصدرين مش متكررين).</item>
    /// <item><c>PrintingOrderPayments</c> — دفعات أوامر الطباعة.</item>
    /// </list>
    /// أي تقرير بيجمع «المحصّل» من مصدر واحد بيطلع ناقص؛ الدالة دي هي التعريف الوحيد.
    /// الفلترة <b>بتاريخ الحركة نفسها</b> مش بتاريخ الفاتورة.
    /// </summary>
    public static async Task<decimal> CollectedAsync(IAppDbContext db, DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var invoicePayments = await db.InvoicePayments.AsNoTracking()
            .Where(p => p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .Select(p => p.BaseAmount > 0m ? p.BaseAmount : p.Amount * p.FxRate)
            .ToListAsync(cancellationToken);

        // التخصيصات بس (زي ما الشاشات بتعدّها)، والسند الملغي مستثنى.
        var voucherAllocations = await (from allocation in db.VoucherAllocations.AsNoTracking()
                                        join voucher in db.Vouchers.AsNoTracking() on allocation.VoucherId equals voucher.Id
                                        where voucher.Status != "cancelled"
                                              && voucher.VoucherDate >= fromDate && voucher.VoucherDate <= toDate
                                        // / 1m مقصودة — نفس سبب الضرب في السطر اللي تحت.
                                        select allocation.Amount * voucher.FxRate / 1m)
            .ToListAsync(cancellationToken);

        var jobPayments = await db.PrintingOrderPayments.AsNoTracking()
            .Where(p => p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .Select(p => p.Amount)
            .ToListAsync(cancellationToken);

        // فاتورة مسددة **من غير أي صف دفع** (استيراد قديم، أو ترحيل يدوي بيزوّد PaidAmount بس):
        // مفيش تاريخ دفعة نتعلّق بيه، فبنحسبها بتاريخ الفاتورة. نفس قاعدة
        // ForInvoicesAsync: PaidAmount هو الرقم الجاري اللي بيتاخد لما مفيش دفعات مسجّلة.
        // من غير السطر ده التحصيل بيرجع صفر على قاعدة كلها فواتير مسددة من غير دفعات.
        var paidWithoutRows = await db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.PaidAmount > 0m
                        && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate
                        && !db.InvoicePayments.Any(p => p.InvoiceId == i.Id)
                        && !db.VoucherAllocations.Any(a => a.TargetType == "invoice" && a.TargetId == i.Id))
            // / 1m مقصودة: على SQLite ضرب عمودين عشريين بيطلع ×١٠^٤ (شوف ModelConventions.SqliteScale).
            .Select(i => i.PaidAmount * (i.FxRate <= 0m ? 1m : i.FxRate) / 1m)
            .ToListAsync(cancellationToken);

        return RoundingPolicy.Money(invoicePayments.Sum() + voucherAllocations.Sum() + jobPayments.Sum()
                                    + paidWithoutRows.Sum());
    }
}
