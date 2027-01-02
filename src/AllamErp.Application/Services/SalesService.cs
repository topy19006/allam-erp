using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record SalesLineRequest(int LineNo, int? ItemId, string? Description, decimal Qty,
    decimal UnitPrice, decimal Discount, decimal VatRatePct, int? PrintingJobId = null,
    int? ProductionOrderId = null);

public sealed record InvoiceListRow(int Id, string Number, DateOnly Date, string CustomerName, decimal Total,
    decimal Paid, string Status, int ItemsCount = 0, decimal Remaining = 0m, DateOnly? DueDate = null,
    bool Overdue = false);

public sealed record InvoiceLineRow(int LineNo, string Description, decimal Qty, decimal UnitPrice, decimal Total,
    decimal VatRatePct = 0m, decimal Discount = 0m, decimal Net = 0m);

public sealed record InvoiceDetail(int Id, string Number, string Customer, string CustomerCode, string? Phone,
    string? Address, DateOnly Date, DateOnly? DueDate, string Status, decimal Subtotal, decimal Discount,
    decimal Net, decimal Vat, decimal Total, decimal Paid, IReadOnlyList<InvoiceLineRow> Lines,
    decimal Credited = 0m)
{
    /// <summary>
    /// المتبقي الحقيقي على الفاتورة = الإجمالي − المدفوع − الإشعارات الدائنة غير الملغاة.
    /// قبل كده كان الإشعار الدائن مش داخل الحساب، ففاتورة اتعمل عليها مرتجع كانت الشاشة
    /// بتقول إن عليها ١٣٬٩٤٩٫٣٢ والمطلوب فعلاً ١١٬٨٠٣٫٢٧.
    /// </summary>
    public decimal Remaining => Total - Paid - Credited;
}

/// <summary>
/// ملخص قائمة المبيعات. <paramref name="Total"/> شامل الضريبة (اللي بيتحصّل من العميل)،
/// و<paramref name="Net"/> صافي المبيعات قبل الضريبة، و<paramref name="Tax"/> الضريبة نفسها.
/// التعريف هنا مرة واحدة عشان أي شاشة تعرضهم تستخدم نفس الأرقام ونفس الأسماء.
/// </summary>
public sealed record SalesSummary(decimal Total, decimal Collected, decimal Outstanding, decimal Overdue,
    int InvoiceCount, int OpenCount, int OverdueCount, decimal Net = 0m, decimal Tax = 0m);

public sealed record SalesPage(IReadOnlyList<InvoiceListRow> Rows, int TotalCount, SalesSummary Summary);

public sealed record QuoteListRow(int Id, string Number, DateOnly Date, string CustomerName, decimal Total,
    string Status, DateOnly? ValidUntil = null);

public sealed record QuoteRequest(int CustomerId, DateOnly QuoteDate, DateOnly? ValidUntil,
    IReadOnlyList<SalesLineRequest> Lines, DiscountKind DiscountKind, decimal DiscountValue,
    decimal AdditionAmount, string? AdditionNote);

public sealed record InvoiceRequest(int CustomerId, DateOnly InvoiceDate, DateOnly? DueDate,
    IReadOnlyList<SalesLineRequest> Lines, DiscountKind DiscountKind, decimal DiscountValue,
    decimal AdditionAmount, string? AdditionNote, int? SourceQuoteId = null,
    int? ProductionOrderId = null, int? PrintingJobId = null, int? SublimationOrderId = null, int? DiscountApprovalId = null,
    int? CreditLimitApprovalId = null, int? CreditHoldApprovalId = null, int? ApprovalRequestId = null,
    string? MinValueExceptionReason = null, int? SalesRepId = null,
    string? CurrencyCode = null, decimal? FxRate = null, string? Kind = null, int? DtfOrderId = null);

/// <summary>
/// Quotes, invoices, invoice payments and credit notes. A quote keeps the price, discount and tax
/// it was issued with; converting it to an invoice never re-prices it. There is no separate sales order.
/// </summary>
public sealed partial class SalesService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IDocumentSequenceService _numbers;
    private readonly SettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly InvoiceCostingService? _costing;

    public SalesService(IAppDbContext db, JournalPostingService posting, IDocumentSequenceService numbers,
        SettingsService settings, IAuditWriter audit, ICurrentUser currentUser, IClock clock,
        InvoiceCostingService? costing = null)
    {
        _db = db;
        _posting = posting;
        _numbers = numbers;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
        _costing = costing;
    }

    /// <summary>سعر صرف العملة في تاريخ الفاتورة — المستند بيثبّت السعر ومابيتأثرش بتغيّره بعد كده.</summary>
    private async Task<decimal> ResolveFxRateAsync(string? currencyCode, DateOnly date, decimal? requested,
        CancellationToken cancellationToken)
    {
        if (CurrencyCodes.IsBase(currencyCode)) return 1m;
        if (requested is > 0m) return requested.Value;

        var code = currencyCode!.Trim().ToUpperInvariant();
        var rate = await _db.CurrencyRates.AsNoTracking()
            .Where(r => r.Code == code && r.IsActive && r.EffectiveDate <= date)
            .OrderByDescending(r => r.EffectiveDate).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return rate?.Rate ?? 0m;
    }

    private static IReadOnlyList<InvoiceLineInput> ToInputs(IReadOnlyList<SalesLineRequest> lines) =>
        lines.Select(l => new InvoiceLineInput(l.LineNo, l.Qty, l.UnitPrice, l.Discount, l.VatRatePct, l.Description))
            .ToList();

    public async Task<Result<Quote>> CreateQuoteAsync(QuoteRequest request, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<Quote>(new Error("sales.permission", "لا تملك صلاحية إنشاء عرض سعر"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (customer is null) return Result.Failure<Quote>(new Error("sales.customer", "العميل غير موجود"));

        var defaultVat = await _settings.DefaultVatRateAsync(cancellationToken);

        InvoiceResult totals;
        try
        {
            totals = InvoiceCalculator.Calculate(ToInputs(request.Lines), request.DiscountKind,
                request.DiscountValue, request.AdditionAmount, defaultVat, defaultVat);
        }
        catch (DomainException ex)
        {
            return Result.Failure<Quote>(new Error("sales.invalid", ex.Message));
        }

        var number = await _numbers.NextAsync(DocumentNumber.Quote, request.QuoteDate.Year, cancellationToken);
        var quote = new Quote
        {
            QuoteNumber = number,
            CustomerId = request.CustomerId,
            QuoteDate = request.QuoteDate,
            ValidUntil = request.ValidUntil,
            Status = "issued",
            Subtotal = totals.Subtotal,
            DiscountKind = request.DiscountKind.ToString().ToLowerInvariant(),
            DiscountValue = RoundingPolicy.Money(request.DiscountValue),
            DiscountAmount = totals.InvoiceDiscountAmount,
            AdditionAmount = totals.AdditionAmount,
            AdditionNote = request.AdditionNote,
            VatAmount = totals.VatAmount,
            VatRatePct = defaultVat,
            Total = totals.Total,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        foreach (var line in totals.Lines)
        {
            quote.Lines.Add(new QuoteLine
            {
                LineNo = line.LineNo,
                ItemId = request.Lines.First(l => l.LineNo == line.LineNo).ItemId,
                Description = request.Lines.First(l => l.LineNo == line.LineNo).Description,
                Qty = line.Qty,
                UnitPrice = line.UnitPrice,
                Discount = line.LineDiscount,
                Net = line.Net,
                VatRatePct = line.VatRatePct,
                Vat = line.Vat,
                Total = line.Total
            });
        }

        _db.Quotes.Add(quote);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(quote);
    }

    /// <summary>
    /// سطور سعرها الصافي أقل من تكلفة الصنف. بترجع وصف مختصر لكل سطر (لرسالة الرفض والسجل)،
    /// وبتتخطى الأصناف اللي تكلفتها مش معروفة (صفر) عشان ماتبقاش كل فاتورة مرفوضة.
    /// </summary>
    private async Task<List<string>> BelowCostLinesAsync(IReadOnlyList<SalesLineRequest> lines,
        CancellationToken cancellationToken)
    {
        var itemIds = lines.Where(l => l.ItemId is > 0).Select(l => l.ItemId!.Value).Distinct().ToList();
        if (itemIds.Count == 0) return new List<string>();

        var items = await _db.Items.AsNoTracking()
            .Where(i => itemIds.Contains(i.Id) && !i.IsDeleted)
            .Select(i => new { i.Id, i.Name, i.AvgCost })
            .ToListAsync(cancellationToken);

        var below = new List<string>();
        foreach (var line in lines.Where(l => l.ItemId is > 0))
        {
            var item = items.FirstOrDefault(i => i.Id == line.ItemId);
            if (item is null || item.AvgCost <= 0m) continue;

            var net = RoundingPolicy.Money(line.UnitPrice - line.Discount);
            if (net > 0m && net < RoundingPolicy.Money(item.AvgCost))
                below.Add($"{item.Name} {net.ToString("N2", CultureInfo.InvariantCulture)} مقابل تكلفة {RoundingPolicy.Money(item.AvgCost).ToString("N2", CultureInfo.InvariantCulture)}");
        }

        return below;
    }

    /// <summary>Issues an invoice. When a quote is the source, its stored prices, discount and tax are used as-is.</summary>
    public async Task<Result<Invoice>> CreateInvoiceAsync(InvoiceRequest request, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<Invoice>(new Error("sales.permission", "لا تملك صلاحية إنشاء فاتورة"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (customer is null) return Result.Failure<Invoice>(new Error("sales.customer", "العميل غير موجود"));

        var defaultVat = await _settings.DefaultVatRateAsync(cancellationToken);
        // النوع اللي المستخدم اختاره بيحكم الضريبة: العادية والمعفاة نسبة صفر، والضريبية نسبة الإعدادات.
        var invoiceKind = InvoiceKinds.Normalize(request.Kind);
        if (invoiceKind != InvoiceKinds.Tax) defaultVat = 0m;
        var lines = request.Lines;
        var discountKind = request.DiscountKind;
        var discountValue = request.DiscountValue;
        var addition = request.AdditionAmount;
        Quote? sourceQuote = null;

        if (request.SourceQuoteId is int quoteId)
        {
            sourceQuote = await _db.Quotes.Include(q => q.Lines)
                .FirstOrDefaultAsync(q => q.Id == quoteId, cancellationToken);
            if (sourceQuote is null) return Result.Failure<Invoice>(new Error("sales.quote", "عرض السعر غير موجود"));
            if (sourceQuote.Status == "invoiced")
                return Result.Failure<Invoice>(new Error("sales.quoteUsed", "تم تحويل عرض السعر إلى فاتورة بالفعل"));
            if (sourceQuote.ConvertedOrderId is not null)
                return Result.Failure<Invoice>(new Error("sales.quoteOrdered",
                    "عرض السعر اتحول لأمر تشغيل — اعمل الفاتورة من الأمر"));

            lines = sourceQuote.Lines
                .OrderBy(l => l.LineNo)
                .Select(l => new SalesLineRequest(l.LineNo, l.ItemId, l.Description, l.Qty, l.UnitPrice,
                    l.Discount, l.VatRatePct))
                .ToList();
            discountKind = sourceQuote.DiscountKind switch
            {
                "percent" => DiscountKind.Percent,
                "amount" => DiscountKind.Amount,
                _ => DiscountKind.None
            };
            discountValue = sourceQuote.DiscountValue;
            addition = sourceQuote.AdditionAmount;
        }

        InvoiceResult totals;
        try
        {
            totals = InvoiceCalculator.Calculate(ToInputs(lines), discountKind, discountValue, addition,
                defaultVat, defaultVat);
        }
        catch (DomainException ex)
        {
            return Result.Failure<Invoice>(new Error("sales.invalid", ex.Message));
        }

        // تحقق مزدوج على المبلغ: حد أقصى للمستند وتأكيد للمبالغ الكبيرة من الإعدادات.
        var maxDocument = await _settings.GetDecimalAsync(AdminSettingKeys.MaxDocumentAmount, 0m, cancellationToken);
        var confirmThreshold = await _settings.GetDecimalAsync(AdminSettingKeys.LargeAmountConfirmThreshold, 0m, cancellationToken);
        // خصم ١٠٠٪ بيصفّر الفاتورة: مسموح — الشاشة بتحذّر وتطلب تأكيد، ومش بتمنع (قرار ٢٧ ديسمبر).
        // الفاتورة الفاضية من غير أي مبلغ لسه مرفوضة لأن الخصم مش هو اللي صفّرها.
        var zeroFromDiscount = totals.Total == 0m && totals.InvoiceDiscountAmount > 0m;
        var amountErrors = AmountPolicy.Validate(totals.Total, maxDocument, confirmThreshold, false,
            allowZero: zeroFromDiscount);
        if (amountErrors.Count > 0)
            return Result.Failure<Invoice>(new Error("sales.amount", string.Join(" | ", amountErrors)));

        var currencyCode = string.IsNullOrWhiteSpace(request.CurrencyCode)
            ? CurrencyCodes.Base
            : request.CurrencyCode.Trim().ToUpperInvariant();
        var fxRate = await ResolveFxRateAsync(currencyCode, request.InvoiceDate, request.FxRate, cancellationToken);
        if (fxRate <= 0m)
            return Result.Failure<Invoice>(new Error("sales.currency",
                $"مفيش سعر صرف مسجل للعملة {currencyCode} في {request.InvoiceDate:yyyy-MM-dd}"));

        var baseTotal = CurrencyService.ToBase(totals.Total, fxRate);
        var baseSubtotal = CurrencyService.ToBase(totals.Subtotal, fxRate);
        var baseAddition = CurrencyService.ToBase(totals.AdditionAmount, fxRate);
        var baseVat = CurrencyService.ToBase(totals.VatAmount, fxRate);

        // بيع تحت التكلفة: مش سلسلة موافقات — صلاحية صريحة تمنع، والسجل يوثّق.
        // الورشة اللي ليها مستخدم واحد (مدير) بتبيع عادي؛ أي حد تاني لازم يعدّل السعر أو المدير يعملها.
        var belowCostLines = await BelowCostLinesAsync(lines, cancellationToken);
        if (belowCostLines.Count > 0 && !IsApprover())
            return Result.Failure<Invoice>(new Error("sales.belowCost",
                $"السعر أقل من التكلفة في {belowCostLines.Count} سطر ({string.Join("، ", belowCostLines.Take(3))}) — " +
                "التجاوز محتاج صلاحية مدير (تعديل الإعدادات)، أو عدّل السعر"));

        // وقف العميل والتأخير بعد أيام السماح: ممنوع بيع جديد إلا بموافقة تجاوز مسجّلة.
        var holdGate = await CreditHoldGateAsync(request.CustomerId, request.CreditHoldApprovalId, cancellationToken);
        if (holdGate.IsFailure) return Result.Failure<Invoice>(holdGate.Error);

        // اعتماد الفاتورة قبل الترحيل: فوق حد الاعتماد مفيش ترحيل غير بعد موافقة مدير.
        var approvalGate = await InvoiceApprovalGateAsync(request.CustomerId, totals.Total,
            request.ApprovalRequestId, cancellationToken);
        if (approvalGate.IsFailure) return Result.Failure<Invoice>(approvalGate.Error);

        // الحد الأدنى لقيمة الفاتورة: أقل منه لازم سبب استثناء مسجّل.
        var minValueGate = await MinInvoiceValueGateAsync(totals.Total, request.MinValueExceptionReason,
            cancellationToken);
        if (minValueGate.IsFailure) return Result.Failure<Invoice>(minValueGate.Error);

        // عمولة المندوب: نسبته الافتراضية على صافي الفاتورة بعد الخصم وقبل الضريبة.
        SalesRepresentative? rep = null;
        var commissionPct = 0m;
        var commissionAmount = 0m;
        if (request.SalesRepId is int repId)
        {
            rep = await _db.SalesRepresentatives.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == repId && r.IsActive, cancellationToken);
            if (rep is null)
                return Result.Failure<Invoice>(new Error("sales.rep", "المندوب غير موجود أو موقوف"));

            commissionPct = rep.CommissionPct;
            commissionAmount = RoundingPolicy.Money((totals.Total - totals.VatAmount) * commissionPct / 100m);
        }

        // حد الائتمان: فوق الحد ممنوع إلا بموافقة مدير مسجّلة.
        if (customer.CreditLimit > 0m && customer.Balance + baseTotal > customer.CreditLimit)
        {
            if (request.CreditLimitApprovalId is null)
                return Result.Failure<Invoice>(new Error("sales.creditLimit",
                    $"الفاتورة تعدّي حد الائتمان: الحد {(customer.CreditLimit).ToString("N2", CultureInfo.InvariantCulture)} والرصيد {(customer.Balance).ToString("N2", CultureInfo.InvariantCulture)} " +
                    $"وإجمالي الفاتورة {(baseTotal).ToString("N2", CultureInfo.InvariantCulture)} — محتاج موافقة مدير مسجّلة"));

            // الاعتماد مربوط **بالعميل** مش بأي فاتورة: اعتماد عميل مايعدّيش على عميل تاني.
            var creditApproval = await _db.ApprovalRecords.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == request.CreditLimitApprovalId.Value
                    && a.Kind == "credit_limit" && a.EntityType == nameof(Customer)
                    && a.EntityId == customer.Id, cancellationToken);
            if (creditApproval is null)
                return Result.Failure<Invoice>(new Error("sales.creditApproval",
                    $"موافقة حد الائتمان غير صالحة لهذا العميل — لازم تكون موافقة تجاوز حد ائتمان مسجّلة على {customer.Name}"));

            // الموافقة بتتستهلك مرة واحدة: نفس رقم الموافقة مايغطّيش فاتورة تانية.
            if (await _db.Invoices.AsNoTracking()
                    .AnyAsync(i => i.CreditLimitApprovalId == creditApproval.Id, cancellationToken))
                return Result.Failure<Invoice>(new Error("sales.creditApprovalUsed",
                    "رقم الموافقة ده مستخدم في فاتورة تانية — اطلب موافقة جديدة على الفاتورة دي"));

            // والمبلغ كمان: اعتماد بحد ائتمان ١٠٠٠ مايغطيش فاتورة ٥٠٠٠٠.
            if (creditApproval.Amount is { } creditCap
                && RoundingPolicy.Money(baseTotal) > RoundingPolicy.Money(creditCap))
                return Result.Failure<Invoice>(new Error("sales.creditApprovalAmount",
                    $"الاعتماد ده لحد ائتمان {(RoundingPolicy.Money(creditCap)).ToString("N2", CultureInfo.InvariantCulture)} " +
                    $"والفاتورة {(RoundingPolicy.Money(baseTotal)).ToString("N2", CultureInfo.InvariantCulture)} — محتاج اعتماد بالمبلغ الأكبر"));
        }

        // الخصم فوق حد الدور: لازم موافقة مدير مسجّلة.
        // النسبة من إجمالي البنود قبل الخصم، مش من الصافي بعده — وإلا خصم ١٠٪ بيطلع ١١٫١١٪
        // ويوقف تحويل عرض سعر مشروع على حد الدور (٢٧ ديسمبر).
        var discountBase = totals.Subtotal + totals.InvoiceDiscountAmount;
        var discountPct = discountBase > 0m
            ? RoundingPolicy.Percent(totals.InvoiceDiscountAmount / discountBase * 100m)
            : 0m;
        var discountLimit = await DiscountLimitAsync(cancellationToken);
        if (discountPct > discountLimit.MaxPct)
        {
            if (request.DiscountApprovalId is null)
                return Result.Failure<Invoice>(new Error("sales.discountLimit",
                    $"الخصم {(discountPct).ToString("N2", CultureInfo.InvariantCulture)}% أكبر من حد دور {discountLimit.RoleName} ({(discountLimit.MaxPct).ToString("N2", CultureInfo.InvariantCulture)}%) — " +
                    "محتاج موافقة مدير مسجّلة"));

            var discountApproval = await _db.ApprovalRecords.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == request.DiscountApprovalId.Value
                    && a.Kind == "discount" && a.EntityType == nameof(Invoice), cancellationToken);
            if (discountApproval is null)
                return Result.Failure<Invoice>(new Error("sales.discountApproval",
                    "موافقة الخصم غير صالحة — لازم تكون موافقة خصم مسجّلة على فاتورة"));

            // الموافقة بتتستهلك مرة واحدة: نفس رقم الموافقة مايغطّيش فاتورة تانية.
            if (await _db.Invoices.AsNoTracking()
                    .AnyAsync(i => i.DiscountApprovalId == discountApproval.Id, cancellationToken))
                return Result.Failure<Invoice>(new Error("sales.discountApprovalUsed",
                    "رقم موافقة الخصم ده مستخدم في فاتورة تانية — اطلب موافقة جديدة"));

            // الاعتماد اللي فيه مبلغ بيغطي خصم لحد المبلغ ده بس: رقم مكتوب ومش بيتحقق
            // كان معناه إن اعتماد ١٠٠ يغطي خصم ٥٠٠٠. من غير مبلغ، الاعتماد بيغطي النوع كله زي الأول.
            if (discountApproval.Amount is { } cap
                && RoundingPolicy.Money(totals.InvoiceDiscountAmount) > RoundingPolicy.Money(cap))
                return Result.Failure<Invoice>(new Error("sales.discountApprovalAmount",
                    $"الاعتماد ده لخصم {(RoundingPolicy.Money(cap)).ToString("N2", CultureInfo.InvariantCulture)} " +
                    $"والخصم على الفاتورة {(RoundingPolicy.Money(totals.InvoiceDiscountAmount)).ToString("N2", CultureInfo.InvariantCulture)} " +
                    "— محتاج اعتماد بالمبلغ الأكبر"));
        }

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var number = await _numbers.NextAsync(DocumentNumber.Invoice, request.InvoiceDate.Year, cancellationToken);
        var invoice = new Invoice
        {
            InvoiceNumber = number,
            CustomerId = request.CustomerId,
            ProductionOrderId = request.ProductionOrderId,
            PrintingJobId = request.PrintingJobId,
            SublimationOrderId = request.SublimationOrderId,
            DtfOrderId = request.DtfOrderId,
            SourceQuoteId = sourceQuote?.Id,
            InvoiceDate = request.InvoiceDate,
            DueDate = request.DueDate ?? request.InvoiceDate.AddDays(customer.PaymentTermsDays),
            Kind = invoiceKind,
            Status = InvoiceStatus.Issued,
            Subtotal = totals.Subtotal,
            DiscountKind = discountKind.ToString().ToLowerInvariant(),
            DiscountValue = RoundingPolicy.Money(discountValue),
            DiscountAmount = totals.InvoiceDiscountAmount,
            AdditionAmount = totals.AdditionAmount,
            AdditionNote = request.AdditionNote,
            VatAmount = totals.VatAmount,
            VatRatePct = defaultVat,
            Total = totals.Total,
            CurrencyCode = currencyCode,
            FxRate = fxRate,
            BaseTotal = baseTotal,
            DiscountApprovalId = discountPct > discountLimit.MaxPct ? request.DiscountApprovalId : null,
            CreditLimitApprovalId = request.CreditLimitApprovalId,
            CreditHoldApprovalId = request.CreditHoldApprovalId,
            ApprovalRequestId = approvalGate.Value,
            MinValueExceptionReason = minValueGate.Value,
            SalesRepId = rep?.Id,
            CommissionPct = commissionPct,
            CommissionAmount = commissionAmount,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        foreach (var line in totals.Lines)
        {
            var source = lines.First(l => l.LineNo == line.LineNo);
            invoice.Lines.Add(new InvoiceLine
            {
                LineNo = line.LineNo,
                ItemId = source.ItemId,
                Description = source.Description,
                Qty = line.Qty,
                UnitPrice = line.UnitPrice,
                Discount = line.LineDiscount,
                Net = line.Net,
                VatRatePct = line.VatRatePct,
                Vat = line.Vat,
                Total = line.Total,
                PrintingJobId = source.PrintingJobId,
                ProductionOrderId = source.ProductionOrderId
            });
        }

        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var revenueId = await _posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue, cancellationToken);
        var otherRevenueId = await _posting.ResolveAccountIdAsync(AccountKeys.OtherRevenue, cancellationToken);
        var outputVatId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);

        if (receivableId is null || revenueId is null || otherRevenueId is null || outputVatId is null)
            return Result.Failure<Invoice>(new Error("sales.mapping", "ربط الحسابات غير مكتمل"));

        // الإيراد بيتسجل على مركز تكلفة القسم عشان أرباح الأقسام تتجمّع من المحاسبة.
        // القسم ممكن ييجي من رأس الفاتورة أو من سطرها (الفاتورة اللي بتتجمع من أوامر شغل).
        var departmentCostCenterId = await DepartmentCostCenterAsync(request.ProductionOrderId,
            request.PrintingJobId, cancellationToken)
            ?? await DepartmentCostCenters.ResolveAsync(_db, request.ProductionOrderId,
                request.PrintingJobId ?? lines.Select(l => l.PrintingJobId).FirstOrDefault(id => id is not null),
                request.DtfOrderId, cancellationToken);

        var journalLines = new List<JournalLineRequest>();

        // فاتورة خصم ١٠٠٪: مفيش مبالغ خالص، فمفيش قيد يتسجل — مش خطأ، ومفيش قيد بصفر يستحق الترحيل.
        var zeroValueInvoice = RoundingPolicy.Money(baseTotal) == 0m
                               && RoundingPolicy.Money(baseSubtotal) == 0m
                               && RoundingPolicy.Money(baseVat) == 0m;

        if (!zeroValueInvoice)
        {
            journalLines.Add(new JournalLineRequest(receivableId.Value, baseTotal, 0m, departmentCostCenterId, $"فاتورة {number}"));

            if (baseSubtotal > 0m)
                journalLines.Add(new JournalLineRequest(revenueId.Value, 0m, baseSubtotal, departmentCostCenterId, "مبيعات"));
            if (baseAddition > 0m)
                journalLines.Add(new JournalLineRequest(otherRevenueId.Value, 0m, baseAddition, null, "إضافة"));
            if (baseVat > 0m)
                journalLines.Add(new JournalLineRequest(outputVatId.Value, 0m, baseVat, null, "ضريبة مخرجات"));
        }

        // الفاتورة بتتحفظ الأول عشان القيد ياخد رقمها الحقيقي كمرجع (المطابقة بتعتمد على المرجع).
        _db.Invoices.Add(invoice);
        var quoteStatusBefore = sourceQuote?.Status;
        if (sourceQuote is not null) sourceQuote.Status = "invoiced";
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // الحفظ فشل: الصف اترجع، بس الكيان بيفضل متتبَّع بالـId اللي القاعدة أدّته له قبل
            // التراجع. أول فاتورة تانية في نفس الـcontext بتاخد نفس الـId، فبتقع برسالة تتبّع
            // مش مفهومة بدل سبب الفشل الحقيقي. بنشيله قبل ما نرمي الاستثناء الأصلي زي ما هو.
            DetachInvoice(invoice, sourceQuote, quoteStatusBefore);
            throw;
        }

        if (!zeroValueInvoice)
        {
            var posted = await _posting.PostAsync(new PostJournalRequest(request.InvoiceDate, journalLines, "system",
                $"فاتورة مبيعات {number}", nameof(Invoice), invoice.Id, "إصدار فاتورة مبيعات"), cancellationToken);

            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                // نفس الحكاية: الـrollback شال الصف والكيان لسه متتبَّع بـId مش موجود في القاعدة.
                // من غير شيله، الفاتورة اللي بعدها بتاخد نفس الـId وتقع بخطأ تتبّع بدل
                // «لا توجد فترة مالية تغطي تاريخ القيد» أو أي سبب حقيقي تاني.
                DetachInvoice(invoice, sourceQuote, quoteStatusBefore);
                return Result.Failure<Invoice>(posted.Error);
            }

            invoice.JournalEntryId = posted.Value.Id;
        }
        else
        {
            _audit.Stage("invoice.zeroTotal", nameof(Invoice), invoice.Id.ToString(),
                null, "فاتورة بقيمة صفر من خصم كامل — مفيش قيد محاسبي");
        }

        customer.Balance = RoundingPolicy.Money(customer.Balance + baseTotal);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // تكلفة البضاعة المباعة آليًا من WAC — بند ٢٨ من قسم دقة المحاسبة.
        if (_costing is not null && await _costing.AutoPostEnabledAsync(cancellationToken))
        {
            var cost = await _costing.PostSaleCostAsync(invoice.Id, cancellationToken);
            // «نجاح» الخدمة مش معناه «اترحّل قيد تكلفة»: لما مفيش سطر ليه صنف أو متوسط التكلفة صفر،
            // الخدمة بترجّع صفر من غير أي قيد. تعليم الفاتورة بـCogsPosted ساعتها بيقفلها على صفر
            // للأبد (الخدمة نفسها بتخرج فورًا لو CogsPosted) وبيشيلها من قايمة الناقص، فالصفر
            // كان بيتعرض في التقارير كأنه تكلفة مقاسة. الفلاج بيتحط بس لما تكلفة حقيقية اترحّلت.
            if (cost.IsSuccess && cost.Value > 0m)
            {
                invoice.CogsAmount = cost.Value;
                invoice.CogsPosted = true;
            }
        }

        await _audit.WriteAsync("invoice.issue", nameof(Invoice), invoice.Id.ToString(),
            newValueJson: $"total={totals.Total};quote={sourceQuote?.Id}", cancellationToken: cancellationToken);

        // بيع تحت التكلفة بيعدي بصلاحية مدير — والسطر ده هو التوثيق اللي يخلي حد يشوفه بعدين.
        if (belowCostLines.Count > 0)
            await _audit.WriteAsync("sales.belowCost", nameof(Invoice), invoice.Id.ToString(),
                newValueJson: string.Join(" | ", belowCostLines), cancellationToken: cancellationToken);

        return Result.Success(invoice);
    }

    /// <summary>
    /// بيشيل الفاتورة وسطورها من الـChangeTracker بعد فشل الحفظ أو التراجع، ويرجّع حالة عرض
    /// السعر زي ما كانت. السبب: الكيان بيفضل متتبَّع بالـId اللي القاعدة أدّته له قبل التراجع،
    /// وفاتورة تانية في نفس الـcontext بتاخد نفس الـId وتقع بخطأ تتبّع بدل سبب الفشل الحقيقي.
    /// الـ<IAppDbContext> مش بيعرض Entry، فبناخد الـDbContext الحقيقي؛ أي تنفيذ تاني (fake في
    /// التيستات) بيتخطى الشيل بأمان لأن الحفظ أصلاً هو اللي فشل.
    /// </summary>
    private void DetachInvoice(Invoice invoice, Quote? sourceQuote, string? quoteStatusBefore)
    {
        if (_db is DbContext context)
        {
            foreach (var line in invoice.Lines.ToList())
                context.Entry(line).State = EntityState.Detached;

            context.Entry(invoice).State = EntityState.Detached;
        }

        // عرض السعر كان بيتعلّم «invoiced» قبل الحفظ؛ لو الفاتورة ما اتحفظتش لازم يرجع لحالته.
        if (sourceQuote is not null) sourceQuote.Status = quoteStatusBefore ?? sourceQuote.Status;
    }

    /// <summary>Collects on one invoice. Never more than the remaining balance; excess belongs to a receipt voucher.</summary>
    public async Task<Result<InvoicePayment>> AddPaymentAsync(int invoiceId, decimal amount, DateOnly date,
        string method = "cash", int? cashBoxId = null, CancellationToken cancellationToken = default,
        decimal? fxRate = null)
    {
        if (amount <= 0m) return Result.Failure<InvoicePayment>(new Error("sales.amount", "المبلغ يجب أن يكون أكبر من صفر"));

        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return Result.Failure<InvoicePayment>(new Error("sales.invoice", "الفاتورة غير موجودة"));
        if (invoice.Status == InvoiceStatus.Cancelled)
            return Result.Failure<InvoicePayment>(new Error("sales.cancelled", "الفاتورة ملغاة"));

        var remaining = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount);
        if (amount > remaining)
            return Result.Failure<InvoicePayment>(new Error("sales.overpaid",
                "التحصيل أكبر من المتبقي على الفاتورة، استخدم سند قبض للزيادة"));

        // الخزنة بتتفحص قبل القيد: رقم خزنة قديم (اتشالت من برّه البرنامج) أو جاي من طلب تكامل
        // كان بيتحفظ كصف بـCashBoxId معلّق، والقاعدة بترفضه بـFK constraint، والرسالة العامة
        // «الحفظ اترفض من قاعدة البيانات» مش بتقول للمستخدم إن الخزنة هي المشكلة أصلًا.
        if (cashBoxId is int requestedBox
            && !await _db.CashBoxes.AsNoTracking().AnyAsync(b => b.Id == requestedBox, cancellationToken))
            return Result.Failure<InvoicePayment>(new Error("sales.cashbox", "الخزنة دي مش موجودة، اختار خزنة تانية"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var cashAccountId = cashBoxId is int boxId
            ? await ResolveCashBoxAccountAsync(boxId, cancellationToken)
            : await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken);
        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);

        if (cashAccountId is null || receivableId is null)
            return Result.Failure<InvoicePayment>(new Error("sales.mapping", "ربط الحسابات غير مكتمل"));

        // فرق العملة: التحصيل بيتسجل بسعر يومه، والقيد بيقفل حساب العميل بسعر الفاتورة، والفرق لحساب فروق العملة.
        var invoiceRate = invoice.FxRate <= 0m ? 1m : invoice.FxRate;
        var paymentRate = fxRate is > 0m ? fxRate.Value : invoiceRate;
        var baseAmount = CurrencyService.ToBase(amount, paymentRate);
        var invoiceBase = CurrencyService.ToBase(amount, invoiceRate);
        var fxDifference = RoundingPolicy.Money(baseAmount - invoiceBase);

        var fxAccountId = fxDifference == 0m
            ? null
            : await _posting.ResolveAccountIdAsync(AccountKeys.FxDifference, cancellationToken);

        var paymentLines = new List<JournalLineRequest>
        {
            new(cashAccountId.Value, baseAmount, 0m, null, $"تحصيل فاتورة {invoice.InvoiceNumber}"),
            new(receivableId.Value, 0m, invoiceBase, null, "تحصيل من عميل")
        };
        if (fxDifference > 0m && fxAccountId is not null)
            paymentLines.Add(new JournalLineRequest(fxAccountId.Value, 0m, fxDifference, null, "فرق عملة لصالحنا"));
        else if (fxDifference < 0m && fxAccountId is not null)
            paymentLines.Add(new JournalLineRequest(fxAccountId.Value, -fxDifference, 0m, null, "فرق عملة"));

        var posted = await _posting.PostAsync(new PostJournalRequest(date, paymentLines,
            "system", $"تحصيل فاتورة {invoice.InvoiceNumber}", nameof(Invoice), invoice.Id), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<InvoicePayment>(posted.Error);
        }

        var payment = new InvoicePayment
        {
            InvoiceId = invoice.Id,
            PaymentDate = date,
            Amount = amount,
            Method = method,
            CashBoxId = cashBoxId,
            JournalEntryId = posted.Value.Id,
            CurrencyCode = invoice.CurrencyCode,
            FxRate = paymentRate,
            BaseAmount = baseAmount,
            FxDifference = fxDifference
        };

        invoice.PaidAmount = RoundingPolicy.Money(invoice.PaidAmount + amount);
        invoice.Status = invoice.PaidAmount >= invoice.Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
        await ApplyToInstallmentsAsync(invoice.Id, amount, cancellationToken);

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        if (customer is not null) customer.Balance = RoundingPolicy.Money(customer.Balance - invoiceBase);

        if (cashBoxId is int id)
        {
            var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
            if (box is not null) box.Balance = RoundingPolicy.Money(box.Balance + baseAmount);
        }

        _db.InvoicePayments.Add(payment);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(payment);
    }

    /// <summary>A credit note reduces receivables, revenue and VAT and never exceeds what is still due.</summary>
    public async Task<Result<CreditNote>> CreateCreditNoteAsync(int invoiceId, decimal amount, DateOnly date,
        string reason, CancellationToken cancellationToken = default)
    {
        if (amount <= 0m) return Result.Failure<CreditNote>(new Error("credit.amount", "المبلغ يجب أن يكون أكبر من صفر"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<CreditNote>(new Error("credit.reason", "سبب الإشعار الدائن مطلوب"));

        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return Result.Failure<CreditNote>(new Error("credit.invoice", "الفاتورة غير موجودة"));

        if (invoice.Status == InvoiceStatus.Cancelled)
            return Result.Failure<CreditNote>(new Error("credit.cancelled",
                "الفاتورة ملغاة — مينفعش يتعمل عليها إشعار دائن"));

        // الإشعارات السابقة بتتخصم من المتاح — من غيرها ينفع نرجّع نفس المبلغ مرتين.
        var alreadyCredited = RoundingPolicy.Money(await _db.CreditNotes
            .Where(c => c.InvoiceId == invoiceId && c.Status != "cancelled")
            .SumAsync(c => (decimal?)c.Total, cancellationToken) ?? 0m);

        var remaining = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount - alreadyCredited);
        if (amount > remaining)
            return Result.Failure<CreditNote>(new Error("credit.exceeds",
                $"الإشعار الدائن أكبر من المتاح على الفاتورة ({(remaining).ToString("N2", CultureInfo.InvariantCulture)} بعد خصم الإشعارات السابقة والمدفوع)"));

        var vatShare = invoice.Total > 0m
            ? RoundingPolicy.Money(amount * invoice.VatAmount / invoice.Total)
            : 0m;
        var netShare = RoundingPolicy.Money(amount - vatShare);

        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var revenueId = await _posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue, cancellationToken);
        var outputVatId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);
        if (receivableId is null || revenueId is null || outputVatId is null)
            return Result.Failure<CreditNote>(new Error("credit.mapping", "ربط الحسابات غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var number = await _numbers.NextAsync(DocumentNumber.CreditNote, date.Year, cancellationToken);
        var lines = new List<JournalLineRequest>
        {
            new(revenueId.Value, netShare, 0m, null, $"إشعار دائن {number}"),
            new(receivableId.Value, 0m, amount, null, $"إشعار دائن {number}")
        };
        if (vatShare > 0m) lines.Add(new JournalLineRequest(outputVatId.Value, vatShare, 0m, null, "ضريبة مخرجات"));

        var note = new CreditNote
        {
            NoteNumber = number,
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            IssueDate = date,
            Reason = reason,
            Subtotal = netShare,
            VatAmount = vatShare,
            Total = amount,
            Status = "issued",
            CreatedAt = _clock.UtcNow
        };
        note.Lines.Add(new CreditNoteLine { Description = reason, Amount = netShare });

        // الإشعار بيتحفظ قبل الترحيل عشان القيد ياخد رقمه كمرجع — القيد المرحّل مايتعدلش بعد كده.
        _db.CreditNotes.Add(note);
        await _db.SaveChangesAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "system",
            $"إشعار دائن {number}", nameof(CreditNote), note.Id), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            // الإشعار رجع في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال مع سطوره.
            foreach (var line in note.Lines.ToList()) EntityTracker.Detach(_db, line);
            EntityTracker.Detach(_db, note);
            return Result.Failure<CreditNote>(posted.Error);
        }

        note.JournalEntryId = posted.Value.Id;

        invoice.Status = InvoiceStatus.Issued;
        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        if (customer is not null) customer.Balance = RoundingPolicy.Money(customer.Balance - amount);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("creditnote.issue", nameof(CreditNote), note.Id.ToString(),
            newValueJson: $"amount={amount}", reason: reason, cancellationToken: cancellationToken);

        return Result.Success(note);
    }

    /// <summary>
    /// قائمة الفواتير لشاشة العرض. بترجع أول صفحة بس (بند ٧١): السقف الصامت ٥٠٠ اتشال،
    /// واللي عايز أكتر بيطلب صفحة تانية بـ ListInvoicesPagedAsync.
    /// </summary>
    public async Task<List<InvoiceListRow>> ListInvoicesAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var page = await ListInvoicesPagedAsync(fromDate, toDate, null, null, PageRequest.First(PageRequest.MaxPageSize),
            cancellationToken);
        return page.Items.ToList();
    }

    /// <summary>
    /// ترقيم حقيقي على السيرفر (بند ٧١–٧٢): العدّاد + Skip/Take بيتنفذوا في SQL،
    /// والبحث والفلتر كمان في SQL — مفيش تحميل لكل الصفوف ولا قص صامت.
    /// </summary>
    public async Task<PagedResult<InvoiceListRow>> ListInvoicesPagedAsync(DateOnly fromDate, DateOnly toDate,
        string? status, string? search, PageRequest request, CancellationToken cancellationToken = default,
        decimal? minTotal = null, decimal? maxTotal = null, bool remainingOnly = false)
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = FilteredInvoices(fromDate, toDate, status, search, minTotal, maxTotal, remainingOnly);
        var total = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(i => i.InvoiceDate)
            .ThenByDescending(i => i.Id)
            .Skip(request.Skip)
            .Take(request.SafeSize)
            .Select(i => new
            {
                i.Id,
                i.InvoiceNumber,
                i.InvoiceDate,
                CustomerName = _db.Customers.Where(c => c.Id == i.CustomerId).Select(c => c.Name).FirstOrDefault() ?? "—",
                i.Total,
                i.PaidAmount,
                i.Status,
                i.DueDate
            })
            .ToListAsync(cancellationToken);

        // عدد البنود بيتجاب للصفحة بس، مش لكل الفواتير.
        var ids = rows.Select(r => r.Id).ToList();
        var lineCounts = ids.Count == 0
            ? new Dictionary<int, int>()
            : await _db.InvoiceLines.AsNoTracking()
                .Where(l => ids.Contains(l.InvoiceId))
                .GroupBy(l => l.InvoiceId)
                .Select(g => new { InvoiceId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.InvoiceId, g => g.Count, cancellationToken);

        // «متأخر» على السطر بنفس قاعدة الكارت بالظبط: متبقي موجب + تاريخ استحقاق فات.
        var today = _clock.Today;
        var items = rows.Select(r =>
        {
            var remaining = RoundingPolicy.Money(r.Total - r.PaidAmount);
            var overdue = remaining > 0m && r.DueDate is not null && r.DueDate < today;
            return new InvoiceListRow(r.Id, r.InvoiceNumber, r.InvoiceDate, r.CustomerName, r.Total,
                r.PaidAmount, r.Status,
                lineCounts.TryGetValue(r.Id, out var count) ? count : 0,
                remaining, r.DueDate, overdue);
        }).ToList();

        return new PagedResult<InvoiceListRow>(items, total, request.SafePage, request.SafeSize);
    }

    /// <summary>
    /// فلتر موحّد لشاشة المبيعات — استعلام واحد بيتستخدم في العدّاد وفي الصفحة وفي الملخص،
    /// والبحث على السيرفر (اسم العميل أو رقم الفاتورة).
    /// </summary>
    private IQueryable<Invoice> FilteredInvoices(DateOnly fromDate, DateOnly toDate, string? status, string? search,
        decimal? minTotal = null, decimal? maxTotal = null, bool remainingOnly = false)
    {
        var query = _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate);

        if (!string.IsNullOrWhiteSpace(status) && status != "الكل")
            query = query.Where(i => i.Status == status);

        // التصفية المتقدمة: مدى إجمالي الفاتورة، والفواتير اللي لسه عليها متبقي.
        if (minTotal is decimal min) query = query.Where(i => i.Total - min >= 0m);
        if (maxTotal is decimal max) query = query.Where(i => i.Total - max <= 0m);
        // المقارنة بالفرق مش بالعمودين: SQLite بيخزّن decimal كنص، و«Total > PaidAmount»
        // بتقارن نص بنص (‏'9' أكبر من '1000' عند SQLite) فالنتيجة تطلع غلط.
        if (remainingOnly) query = query.Where(i => i.Total - i.PaidAmount > 0m);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(i => i.InvoiceNumber.Contains(term)
                                     || _db.Customers.Any(c => c.Id == i.CustomerId && c.Name.Contains(term)));
        }

        return query;
    }

    /// <summary>Sales screen: paged invoice rows with the four summary figures — كله في SQL.</summary>
    public async Task<SalesPage> SalesOverviewAsync(DateOnly fromDate, DateOnly toDate, string? status,
        string? search, int page, int pageSize, CancellationToken cancellationToken = default,
        decimal? minTotal = null, decimal? maxTotal = null, bool remainingOnly = false)
    {
        var today = _clock.Today;
        var filtered = FilteredInvoices(fromDate, toDate, status, search, minTotal, maxTotal, remainingOnly);

        // الفاتورة الملغية بتفضل في القايمة كسجل، لكنها **مش داخلة في أي مجموع**:
        // قبل كده كانت بتتحسب في إجمالي المبيعات والمستحق ومتأخر السداد، وشاشات الحسابات
        // بتستثنيها — يعني رقمين مختلفين لنفس الحاجة في نفس البرنامج.
        var forTotals = filtered.Where(i => i.Status != InvoiceStatus.Cancelled);

        // بند ٧٢: الملخص كان بيتحسب بعد تحميل كل الصفوف في الذاكرة؛ دلوقتي بيتحسب في SQL
        // على كل الصفوف المفلترة — يعني الأرقام صح مهما كان عدد الفواتير.
        var summaryRow = await forTotals
            .GroupJoin(_db.Customers, i => i.CustomerId, c => c.Id, (i, cs) => new { Invoice = i, Customers = cs })
            .SelectMany(x => x.Customers.DefaultIfEmpty(), (x, c) => new
            {
                Invoice = x.Invoice,
                DueDate = x.Invoice.DueDate ?? x.Invoice.InvoiceDate.AddDays(c == null ? 0 : c.PaymentTermsDays)
            })
            .GroupBy(_ => 1)
            .Select(g => new
            {
                // بالعملة الأساسية: فاتورة بعملة أجنبية بتتحوّل بسعرها قبل الجمع، وإلا
                // الملخص بيجمع جنيه ودولار كأنهم حاجة واحدة. التعبير مكتوب بعمليات
                // بسيطة عشان يترجم لـSQL — نداء دالة في تجميع مش بيترجم.
                Total = g.Sum(x => x.Invoice.BaseTotal > 0m
                    ? x.Invoice.BaseTotal
                    : x.Invoice.Total * (x.Invoice.FxRate <= 0m ? 1m : x.Invoice.FxRate)),
                Net = g.Sum(x => (x.Invoice.Subtotal + x.Invoice.AdditionAmount) *
                                 (x.Invoice.FxRate <= 0m ? 1m : x.Invoice.FxRate)),
                Tax = g.Sum(x => x.Invoice.VatAmount * (x.Invoice.FxRate <= 0m ? 1m : x.Invoice.FxRate)),
                Paid = g.Sum(x => x.Invoice.PaidAmount),
                Count = g.Count(),
                Open = g.Count(x => x.Invoice.Total - x.Invoice.PaidAmount > 0m),
                Overdue = g.Count(x => x.Invoice.Total - x.Invoice.PaidAmount > 0m && x.DueDate < today),
                OverdueAmount = g.Sum(x => x.Invoice.Total - x.Invoice.PaidAmount > 0m && x.DueDate < today
                    ? x.Invoice.Total - x.Invoice.PaidAmount
                    : 0m)
            })
            .FirstOrDefaultAsync(cancellationToken);

        // التحصيل على **تاريخ الدفعة** من كل مصادره (شوف CollectionsInPeriod)، والمستحق
        // على كل فاتورة **لسه مفتوحة** لحد آخر الفترة — مش فواتير الفترة بس. قبل كده
        // الاتنين كانوا على `Invoice.PaidAmount` بتاريخ الفاتورة: دفعة اتدفعت بره الفترة
        // كانت بتتحسب، وفاتورة قديمة لسه متدفعتش كانت بتغيب عن المستحق.
        var collected = await CollectionsInPeriod.ComputeAsync(_db, fromDate, toDate, cancellationToken);

        // المستحق: **نفس مصدر تقرير المستحقات** (`ReceivablesAsync`) بالحرف — كل فاتورة
        // لسه مفتوحة لحد آخر الفترة، والمتبقي عليها من دفتر مؤرّخ (دفعات + سندات قبض +
        // إشعارات دائنة). قبل كده كنت بستخدم `ForInvoicesAsync` وهو **مابيخصمش الإشعارات
        // الدائنة**، فالمستحق كان بيطلع أعلى بقيمة كل إشعار — ١١٤ في اختبار التسوية.
        // ومش من `Invoice.PaidAmount` المخزّن: العمود بيتحدّث بإيد جنب الصف.
        var open = await InvoicePaymentLedger.OpenInvoicesAsync(_db, toDate, cancellationToken);
        var outstanding = RoundingPolicy.Money(open.Sum(i => i.Remaining));

        // الملخص بيتبني من صفوف الفترة، لكن التحصيل والمستحق مش مربوطين بيها: فترة مفيهاش
        // فواتير جديدة ممكن يكون فيها تحصيل، وفواتير قديمة لسه مفتوحة. قبل كده كان
        // `summaryRow is null` بيصفّر الاتنين مع بعض.
        var summary = new SalesSummary(
            RoundingPolicy.Money(summaryRow?.Total ?? 0m),
            collected,
            outstanding,
            RoundingPolicy.Money(summaryRow?.OverdueAmount ?? 0m),
            summaryRow?.Count ?? 0, summaryRow?.Open ?? 0, summaryRow?.Overdue ?? 0,
            RoundingPolicy.Money(summaryRow?.Net ?? 0m), RoundingPolicy.Money(summaryRow?.Tax ?? 0m));

        var request = new PageRequest(page, pageSize <= 0 ? 10 : pageSize);
        var paged = await ListInvoicesPagedAsync(fromDate, toDate, status, search, request, cancellationToken,
            minTotal, maxTotal, remainingOnly);
        return new SalesPage(paged.Items, paged.TotalCount, summary);
    }

    /// <summary>One invoice with its customer, lines and payment position.</summary>
    public async Task<InvoiceDetail?> InvoiceDetailAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId && !i.IsDeleted, cancellationToken);
        if (invoice is null) return null;

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        var lines = await _db.InvoiceLines.Where(l => l.InvoiceId == invoiceId).OrderBy(l => l.LineNo)
            .Select(l => new InvoiceLineRow(l.LineNo, l.Description ?? "—", l.Qty, l.UnitPrice, l.Total, l.VatRatePct,
                l.Discount, l.Net))
            .ToListAsync(cancellationToken);

        // الصافي المخزّن في Subtotal بعد خصم الفاتورة (الخصم اتوزّع على السطور وقت الحساب)،
        // فطرح DiscountAmount تاني كان بيخصم الخصم مرتين: فاتورة ١٠٬٠٠٠ بخصم ٧٥٠ كانت تتعرض
        // بصافي ٨٬٥٠٠ وضريبة ٢٬٠٤٥ بدل ٩٬٢٥٠ و١٬٢٩٥.
        var net = RoundingPolicy.Money(invoice.Subtotal);
        // الإشعارات الدائنة غير الملغاة — المتبقي بيقلّ بقيمتها زي رصيد العميل بالظبط.
        var credited = RoundingPolicy.Money(await _db.CreditNotes.AsNoTracking()
            .Where(c => c.InvoiceId == invoiceId && c.Status != "cancelled")
            .SumAsync(c => (decimal?)c.Total, cancellationToken) ?? 0m);
        return new InvoiceDetail(invoice.Id, invoice.InvoiceNumber, customer?.Name ?? "—", customer?.Code ?? "—",
            customer?.Phone, customer?.Address, invoice.InvoiceDate, invoice.DueDate, invoice.Status,
            RoundingPolicy.Money(invoice.Subtotal), RoundingPolicy.Money(invoice.DiscountAmount), net,
            RoundingPolicy.Money(invoice.VatAmount), RoundingPolicy.Money(invoice.Total),
            RoundingPolicy.Money(invoice.PaidAmount), lines, credited);
    }

    public async Task<List<QuoteListRow>> ListQuotesAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from quote in _db.Quotes
            join customer in _db.Customers on quote.CustomerId equals customer.Id
            where !quote.IsDeleted && quote.QuoteDate >= fromDate && quote.QuoteDate <= toDate
            orderby quote.QuoteDate descending, quote.Id descending
            select new
            {
                quote.Id, quote.QuoteNumber, quote.QuoteDate, customer.Name, quote.Total, quote.Status,
                quote.ValidUntil
            })
            .Take(500).ToListAsync(cancellationToken);

        return rows.Select(r => new QuoteListRow(r.Id, r.QuoteNumber, r.QuoteDate, r.Name, r.Total, r.Status,
            r.ValidUntil)).ToList();
    }

    private async Task<int?> ResolveCashBoxAccountAsync(int cashBoxId, CancellationToken cancellationToken)
    {
        var box = await _db.CashBoxes.AsNoTracking().FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (box is null) return null;
        var account = await _db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Code == box.AccountCode, cancellationToken);
        return account?.Id;
    }
}
