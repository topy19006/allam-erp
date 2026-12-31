using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record OperationSettings(decimal MinPrintingOrderQty, int AllowedReturnDays, string AbsenceDeductionBasis,
    int LateAlertMinutes, int InvoiceDueDays, int IdleLogoutMinutes);

/// <summary>
/// جدول النسخ الاحتياطي. <paramref name="Frequency"/> «daily» أو «weekly»، و<paramref name="Day"/>
/// هو يوم الأسبوع لما التكرار أسبوعي (اسم DayOfWeek، زي Friday).
/// </summary>
public sealed record BackupScheduleSettings(bool Enabled, string Time, string Folder, int KeepCount,
    string Frequency = "daily", string Day = "Friday")
{
    public bool IsWeekly => string.Equals(Frequency, "weekly", StringComparison.OrdinalIgnoreCase);

    /// <summary>وصف مقروء للجدول: «يومي ٣:٠٠ ص» أو «أسبوعي — الجمعة ٣:٠٠ ص».</summary>
    public string Describe()
    {
        var day = Enum.TryParse<DayOfWeek>(Day, ignoreCase: true, out var parsed) ? ArabicDay(parsed) : Day;
        return IsWeekly ? $"أسبوعي — {day} {Time}" : $"يومي {Time}";
    }

    public static string ArabicDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Saturday => "السبت",
        DayOfWeek.Sunday => "الأحد",
        DayOfWeek.Monday => "الاتنين",
        DayOfWeek.Tuesday => "الثلاثاء",
        DayOfWeek.Wednesday => "الأربع",
        DayOfWeek.Thursday => "الخميس",
        _ => "الجمعة"
    };
}

/// <summary>جدول حدود أجر الاشتراك التأميني كما هو في الإعدادات، مع الصفوف المقروءة.</summary>
public sealed record InsuranceLimitsSettings(string Spec, IReadOnlyList<AllamErp.Domain.Calculators.InsuranceWageLimit> Rows);

public sealed record NumberRuleRow(int Id, string DocType, string Title, string Prefix, int StartNumber, int Padding,
    bool ResetYearly, bool IsActive, int LastSequence);

public sealed record TaxRateRow(int Id, string Name, decimal RatePct, bool IsDefault, bool IsExempt, string AppliesTo,
    bool IsActive);

/// <summary>
/// الإعدادات المتقدمة: ترقيم المستندات، قوالب الطباعة، طرق الدفع والخزائن، الضريبة،
/// إعدادات التشغيل، النسخ المجدول — وكل تغيير بيتسجل في سجل التدقيق بالقديم والجديد.
/// </summary>
public sealed class AdminSettingsService
{
    public static readonly (string DocType, string Title)[] DocumentTypes =
    {
        (DocumentNumber.JournalEntry, "قيد يومية"),
        (DocumentNumber.Invoice, "فاتورة مبيعات"),
        (DocumentNumber.Quote, "عرض سعر"),
        (DocumentNumber.CreditNote, "إشعار دائن"),
        (DocumentNumber.PurchaseOrder, "أمر شراء"),
        (DocumentNumber.GoodsReceipt, "إذن استلام"),
        (DocumentNumber.MaterialIssue, "إذن صرف خامات"),
        (DocumentNumber.DeliveryNote, "إذن تسليم"),
        (DocumentNumber.ProductionOrder, "أمر تشغيل"),
        (DocumentNumber.PrintingJob, "أمر طباعة"),
        (DocumentNumber.Voucher, "سند قبض/صرف"),
        (DocumentNumber.StockCount, "جرد"),
        (DocumentNumber.SupplierBill, "فاتورة مورد"),
        (DocumentNumber.SupplierReturn, "مرتجع مورد"),
        (DocumentNumber.Expense, "مصروف")
    };

    public static readonly (string DocType, string Title)[] TemplateTypes =
    {
        ("invoice", "فاتورة مبيعات"),
        ("job_card", "كارت تشغيل"),
        ("voucher", "سند قبض/صرف"),
        ("statement", "كشف حساب")
    };

    private readonly IAppDbContext _db;
    private readonly SettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public AdminSettingsService(IAppDbContext db, SettingsService settings, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    // ===== ١٢.١ ترقيم المستندات =====

    public async Task<List<NumberRuleRow>> NumberRulesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureNumberRulesAsync(cancellationToken);

        var rules = await _db.DocumentNumberRules.AsNoTracking().OrderBy(r => r.Id).ToListAsync(cancellationToken);
        var year = _clock.Today.Year;
        var sequences = await _db.DocSequences.AsNoTracking()
            .Where(s => s.Year == year).ToListAsync(cancellationToken);

        return rules.Select(rule => new NumberRuleRow(rule.Id, rule.DocType, TitleOf(rule.DocType), rule.Prefix,
            rule.StartNumber, rule.Padding, rule.ResetYearly, rule.IsActive,
            sequences.FirstOrDefault(s => s.DocType == rule.DocType)?.LastSeq ?? 0)).ToList();
    }

    private static string TitleOf(string docType)
    {
        foreach (var (type, title) in DocumentTypes)
        {
            if (type == docType) return title;
        }

        return docType;
    }

    private async Task EnsureNumberRulesAsync(CancellationToken cancellationToken)
    {
        var existing = await _db.DocumentNumberRules.Select(r => r.DocType).ToListAsync(cancellationToken);
        var added = false;

        foreach (var (docType, _) in DocumentTypes)
        {
            if (existing.Contains(docType)) continue;
            _db.DocumentNumberRules.Add(new DocumentNumberRule
            {
                DocType = docType, Prefix = docType, StartNumber = 1, Padding = 4, ResetYearly = true, IsActive = true
            });
            added = true;
        }

        if (added) await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result> SaveNumberRuleAsync(NumberRuleRow row, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(row.Prefix))
            return Result.Failure(new Error("number.prefix", "البادئة مطلوبة"));
        if (row.Prefix.Length > 12)
            return Result.Failure(new Error("number.prefix", "البادئة أطول من ١٢ حرف"));
        if (row.StartNumber < 1)
            return Result.Failure(new Error("number.start", "رقم البداية لازم يكون ١ أو أكثر"));
        if (row.Padding is < 1 or > 8)
            return Result.Failure(new Error("number.padding", "عدد الخانات من ١ إلى ٨"));

        var rule = await _db.DocumentNumberRules.FirstOrDefaultAsync(r => r.DocType == row.DocType, cancellationToken);
        if (rule is null) return Result.Failure(new Error("number.missing", "نوع المستند غير موجود"));

        var before = $"{rule.Prefix};{rule.StartNumber};{rule.Padding};{rule.ResetYearly};{rule.IsActive}";
        rule.Prefix = row.Prefix.Trim();
        rule.StartNumber = row.StartNumber;
        rule.Padding = row.Padding;
        rule.ResetYearly = row.ResetYearly;
        rule.IsActive = row.IsActive;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("settings.numbering", nameof(DocumentNumberRule), rule.DocType,
            oldValueJson: before,
            newValueJson: $"{rule.Prefix};{rule.StartNumber};{rule.Padding};{rule.ResetYearly};{rule.IsActive}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    // ===== ١٢.٢ قوالب الطباعة =====

    public async Task<List<PrintTemplate>> TemplatesAsync(CancellationToken cancellationToken = default)
    {
        var existing = await _db.PrintTemplates.ToListAsync(cancellationToken);
        var added = false;
        foreach (var (docType, title) in TemplateTypes)
        {
            if (existing.Any(t => t.DocType == docType)) continue;
            var template = new PrintTemplate
            {
                DocType = docType,
                Title = title,
                HeaderLine = "علام تكستايل - بلبيس - الشرقية",
                FooterLine = "شكرًا لتعاملكم معنا",
                Signature1 = "المحاسب",
                Signature2 = "المدير",
                Signature3 = "المستلم",
                ShowLogo = true,
                ShowSignatures = true,
                UpdatedAt = _clock.UtcNow
            };
            _db.PrintTemplates.Add(template);
            existing.Add(template);
            added = true;
        }

        if (added) await _db.SaveChangesAsync(cancellationToken);
        return existing.OrderBy(t => t.DocType).ToList();
    }

    public async Task<Result<PrintTemplate>> SaveTemplateAsync(PrintTemplate request,
        CancellationToken cancellationToken = default)
    {
        var template = await _db.PrintTemplates.FirstOrDefaultAsync(t => t.DocType == request.DocType, cancellationToken);
        if (template is null) return Result.Failure<PrintTemplate>(new Error("template.missing", "القالب غير موجود"));

        var before = $"{template.Title};{template.HeaderLine};{template.FooterLine};{template.LogoPath}";
        template.Title = request.Title;
        template.HeaderLine = request.HeaderLine;
        template.FooterLine = request.FooterLine;
        template.LogoPath = request.LogoPath;
        template.Signature1 = request.Signature1;
        template.Signature2 = request.Signature2;
        template.Signature3 = request.Signature3;
        template.ShowLogo = request.ShowLogo;
        template.ShowSignatures = request.ShowSignatures;
        template.UpdatedAt = _clock.UtcNow;
        template.UpdatedByUserId = _currentUser.UserId;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("settings.template", nameof(PrintTemplate), template.DocType,
            oldValueJson: before, newValueJson: $"{template.Title};{template.HeaderLine};{template.FooterLine}",
            cancellationToken: cancellationToken);
        return Result.Success(template);
    }

    // ===== ١٢.٤ طرق الدفع والخزائن =====

    public async Task<List<PaymentMethod>> PaymentMethodsAsync(CancellationToken cancellationToken = default)
    {
        var methods = await _db.PaymentMethods.OrderBy(m => m.SortOrder).ToListAsync(cancellationToken);
        if (methods.Count > 0) return methods;

        var defaultBox = await _db.CashBoxes.OrderBy(b => b.Id).Select(b => b.Id).FirstOrDefaultAsync(cancellationToken);
        methods = new List<PaymentMethod>
        {
            new() { NameAr = "كاش", Kind = "cash", DefaultCashBoxId = defaultBox, SortOrder = 1 },
            new() { NameAr = "تحويل بنكي", Kind = "transfer", DefaultCashBoxId = defaultBox, SortOrder = 2 },
            new() { NameAr = "محفظة إلكترونية", Kind = "wallet", DefaultCashBoxId = defaultBox, SortOrder = 3 },
            new() { NameAr = "شيك", Kind = "cheque", SortOrder = 4 }
        };

        _db.PaymentMethods.AddRange(methods);
        await _db.SaveChangesAsync(cancellationToken);
        return methods;
    }

    public async Task<Result<PaymentMethod>> SavePaymentMethodAsync(PaymentMethod request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.NameAr))
            return Result.Failure<PaymentMethod>(new Error("payment.name", "اسم طريقة الدفع مطلوب"));
        if (request.Kind is not ("cash" or "transfer" or "wallet" or "cheque"))
            return Result.Failure<PaymentMethod>(new Error("payment.kind", "نوع طريقة الدفع غير صحيح"));

        PaymentMethod method;
        if (request.Id > 0)
        {
            var existing = await _db.PaymentMethods.FirstOrDefaultAsync(m => m.Id == request.Id, cancellationToken);
            if (existing is null)
                return Result.Failure<PaymentMethod>(new Error("payment.missing", "طريقة الدفع غير موجودة"));
            method = existing;
        }
        else
        {
            method = new PaymentMethod { SortOrder = request.SortOrder };
            _db.PaymentMethods.Add(method);
        }

        var before = $"{method.NameAr};{method.Kind};{method.DefaultCashBoxId};{method.IsActive}";
        method.NameAr = request.NameAr.Trim();
        method.Kind = request.Kind;
        method.DefaultCashBoxId = request.DefaultCashBoxId;
        method.IsActive = request.IsActive;
        method.SortOrder = request.SortOrder;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("settings.paymentMethod", nameof(PaymentMethod), method.Id.ToString(),
            oldValueJson: before,
            newValueJson: $"{method.NameAr};{method.Kind};{method.DefaultCashBoxId};{method.IsActive}",
            cancellationToken: cancellationToken);
        return Result.Success(method);
    }

    // ===== ١٢.٥ إعدادات الضريبة =====

    public async Task<List<TaxRateRow>> TaxRatesAsync(CancellationToken cancellationToken = default)
    {
        var rates = await _db.TaxRates.OrderBy(r => r.Id).ToListAsync(cancellationToken);
        if (rates.Count == 0)
        {
            var defaultRate = await _settings.DefaultVatRateAsync(cancellationToken);
            rates = new List<TaxRate>
            {
                new() { Name = "ضريبة القيمة المضافة", RatePct = defaultRate, IsDefault = true, AppliesTo = "all" },
                new() { Name = "معفاة", RatePct = 0m, IsExempt = true, AppliesTo = "all" },
                new() { Name = "صفرية (تصدير)", RatePct = 0m, AppliesTo = "customer" }
            };
            _db.TaxRates.AddRange(rates);
            await _db.SaveChangesAsync(cancellationToken);
        }

        return rates.Select(r => new TaxRateRow(r.Id, r.Name, r.RatePct, r.IsDefault, r.IsExempt, r.AppliesTo, r.IsActive))
            .ToList();
    }

    public async Task<Result> SaveTaxRateAsync(TaxRateRow request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return Result.Failure(new Error("tax.name", "اسم النسبة مطلوب"));
        if (request.RatePct is < 0 or > 100)
            return Result.Failure(new Error("tax.rate", "النسبة من ٠ إلى ١٠٠"));

        TaxRate rate;
        if (request.Id > 0)
        {
            var existing = await _db.TaxRates.FirstOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
            if (existing is null) return Result.Failure(new Error("tax.missing", "النسبة غير موجودة"));
            rate = existing;
        }
        else
        {
            rate = new TaxRate();
            _db.TaxRates.Add(rate);
        }

        var before = $"{rate.Name};{rate.RatePct};{rate.IsDefault}";
        rate.Name = request.Name.Trim();
        rate.RatePct = request.RatePct;
        rate.IsExempt = request.IsExempt;
        rate.AppliesTo = request.AppliesTo;
        rate.IsActive = request.IsActive;

        if (request.IsDefault)
        {
            foreach (var other in await _db.TaxRates.Where(r => r.Id != rate.Id).ToListAsync(cancellationToken))
            {
                other.IsDefault = false;
            }

            rate.IsDefault = true;
            await _settings.SetAsync(SettingKeys.DefaultVatRatePct,
                rate.RatePct.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("settings.taxRate", nameof(TaxRate), rate.Id.ToString(),
            oldValueJson: before, newValueJson: $"{rate.Name};{rate.RatePct};{rate.IsDefault}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SetPartyTaxProfileAsync(string partyType, int partyId, string taxType, string? taxNo,
        CancellationToken cancellationToken = default)
    {
        if (taxType is not ("standard" or "exempt" or "zero"))
            return Result.Failure(new Error("tax.type", "نوع المعاملة الضريبية غير صحيح"));

        var profile = await _db.PartyTaxProfiles
            .FirstOrDefaultAsync(p => p.PartyType == partyType && p.PartyId == partyId, cancellationToken);
        if (profile is null)
        {
            profile = new PartyTaxProfile { PartyType = partyType, PartyId = partyId };
            _db.PartyTaxProfiles.Add(profile);
        }

        profile.TaxType = taxType;
        profile.TaxNo = taxNo;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("settings.partyTax", nameof(PartyTaxProfile), $"{partyType}:{partyId}",
            newValueJson: $"{taxType};{taxNo}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<string?> PartyTaxTypeAsync(string partyType, int partyId,
        CancellationToken cancellationToken = default)
    {
        var profile = await _db.PartyTaxProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.PartyType == partyType && p.PartyId == partyId, cancellationToken);
        return profile?.TaxType;
    }

    /// <summary>البيان الضريبي اللي بيظهر على الفاتورة حسب نوع العميل.</summary>
    public static string TaxStatement(string taxType) => taxType switch
    {
        "exempt" => "فاتورة معفاة من ضريبة القيمة المضافة",
        "zero" => "فاتورة بضريبة صفرية (تصدير)",
        _ => "فاتورة ضريبية"
    };

    // ===== ١٢.٦ إعدادات التشغيل =====

    public async Task<OperationSettings> OperationSettingsAsync(CancellationToken cancellationToken = default)
    {
        return new OperationSettings(
            await _settings.MinPrintingOrderQtyAsync(cancellationToken),
            (int)await _settings.GetDecimalAsync(AdminSettingKeys.AllowedReturnDays, 7m, cancellationToken),
            await _settings.GetAsync(AdminSettingKeys.AbsenceDeductionBasis, cancellationToken) is { } storedBasis
                ? AllamErp.Domain.Calculators.PayrollPolicy.Normalize(storedBasis)
                : AllamErp.Domain.Calculators.PayrollPolicy.Default,
            (int)await _settings.GetDecimalAsync(AdminSettingKeys.LateAlertMinutes, 15m, cancellationToken),
            (int)await _settings.GetDecimalAsync(AdminSettingKeys.InvoiceDueDays, 30m, cancellationToken),
            (int)await _settings.GetDecimalAsync(AdminSettingKeys.IdleLogoutMinutes, 15m, cancellationToken));
    }

    public async Task<Result> SaveOperationSettingsAsync(OperationSettings request,
        CancellationToken cancellationToken = default)
    {
        if (request.MinPrintingOrderQty < 0)
            return Result.Failure(new Error("ops.minOrder", "الحد الأدنى لأمر الطباعة لا يكون بالسالب"));
        if (request.AllowedReturnDays is < 0 or > 365)
            return Result.Failure(new Error("ops.returns", "أيام المرتجع من ٠ إلى ٣٦٥"));
        if (request.LateAlertMinutes is < 0 or > 240)
            return Result.Failure(new Error("ops.lateAlert", "دقائق تنبيه التأخير لازم تكون من ٠ إلى ٢٤٠، والصفر يعني التنبيه فور التأخير"));
        // أساس خصم الغياب: الشاشة بتحفظ مفردات المحرك (٢٦/٣٠/أيام الشهر/أيام العمل).
        // القيم القديمة (daily/hourly/none) بتتحول بدل ما تترفض، عشان أي عميل قديم مايتكسرش،
        // وأي قيمة تانية بتترفض برسالة بتقول الخيارات المتاحة.
        var absenceBasis = AllamErp.Domain.Calculators.PayrollPolicy.Normalize(request.AbsenceDeductionBasis);
        if (!AllamErp.Domain.Calculators.PayrollPolicy.IsKnown(request.AbsenceDeductionBasis)
            && request.AbsenceDeductionBasis is not ("daily" or "hourly" or "none"))
            return Result.Failure(new Error("ops.absence",
                "أساس خصم الغياب غير صحيح — المتاح: " + string.Join(" / ",
                    AllamErp.Domain.Calculators.PayrollPolicy.All.Select(
                        AllamErp.Domain.Calculators.PayrollPolicy.Label))));
        if (request.IdleLogoutMinutes is < 0 or > 240)
            return Result.Failure(new Error("ops.idle", "دقائق الخروج التلقائي من ٠ إلى ٢٤٠"));

        var before = await OperationSettingsAsync(cancellationToken);
        await _settings.SetAsync(SettingKeys.MinPrintingOrderQty,
            request.MinPrintingOrderQty.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.AllowedReturnDays, request.AllowedReturnDays.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.AbsenceDeductionBasis, absenceBasis, cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.LateAlertMinutes, request.LateAlertMinutes.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.InvoiceDueDays, request.InvoiceDueDays.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.IdleLogoutMinutes, request.IdleLogoutMinutes.ToString(), cancellationToken);

        await _audit.WriteAsync("settings.operations", nameof(AppSetting), "Operations",
            oldValueJson: $"{before.MinPrintingOrderQty};{before.AllowedReturnDays};{before.AbsenceDeductionBasis}",
            newValueJson: $"{request.MinPrintingOrderQty};{request.AllowedReturnDays};{request.AbsenceDeductionBasis}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    // ===== حدود أجر الاشتراك التأميني (بتتغير كل أول يناير) =====

    public async Task<InsuranceLimitsSettings> InsuranceLimitsAsync(CancellationToken cancellationToken = default)
    {
        var stored = await _settings.GetAsync(AdminSettingKeys.InsuranceWageLimitsSpec, cancellationToken);
        var spec = string.IsNullOrWhiteSpace(stored) ? AllamErp.Domain.Calculators.InsuranceWageLimits.DefaultSpec : stored;
        var rows = AllamErp.Domain.Calculators.InsuranceWageLimits.TryParse(spec)
                   ?? AllamErp.Domain.Calculators.InsuranceWageLimits.Parse(
                       AllamErp.Domain.Calculators.InsuranceWageLimits.DefaultSpec);
        return new InsuranceLimitsSettings(spec, rows);
    }

    /// <summary>حفظ الجدول بعد التحقق: كل صف «سنة:حد أدنى:حد أقصى»، والحد الأقصى لا يقل عن الأدنى.</summary>
    public async Task<Result> SaveInsuranceLimitsAsync(string spec, CancellationToken cancellationToken = default)
    {
        var rows = AllamErp.Domain.Calculators.InsuranceWageLimits.TryParse(spec);
        if (rows is null)
            return Result.Failure(new Error("settings.insuranceLimits",
                "صيغة حدود أجر الاشتراك غير صحيحة — اكتب كل سنة «سنة:حد أدنى:حد أقصى» مفصولة بفاصلة، مثال: 2026:2700:16700"));

        var before = (await InsuranceLimitsAsync(cancellationToken)).Spec;
        await _settings.SetAsync(AdminSettingKeys.InsuranceWageLimitsSpec, spec.Trim(), cancellationToken);
        await _audit.WriteAsync("settings.insuranceLimits", nameof(AppSetting), "Payroll.InsuranceWageLimits",
            oldValueJson: before, newValueJson: spec.Trim(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    // ===== ١٢.٩ نسخ احتياطي مجدول =====

    /// <summary>الوقت الافتراضي ٣ الفجر: وقت ميت مفيش حد بيسجل فيه، فالنسخة ما بتقفلش شغل (بند ٧٧).</summary>
    public const string DefaultBackupTime = "03:00";

    /// <summary>بيرجّع سبب عدم القدرة على الكتابة، أو null لو المجلد بيتكتب فيه.</summary>
    private static string? ProbeWritable(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, $".allam-write-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public async Task<BackupScheduleSettings> BackupScheduleAsync(CancellationToken cancellationToken = default)
    {
        return new BackupScheduleSettings(
            await _settings.GetBoolAsync(AdminSettingKeys.BackupScheduleEnabled, false, cancellationToken),
            await _settings.GetAsync(AdminSettingKeys.BackupScheduleTime, cancellationToken) ?? DefaultBackupTime,
            await _settings.GetAsync(SettingKeys.BackupFolder, cancellationToken) ?? string.Empty,
            (int)await _settings.GetDecimalAsync(SettingKeys.BackupKeepCount, 14m, cancellationToken),
            await _settings.GetAsync(AdminSettingKeys.BackupScheduleFrequency, cancellationToken) ?? "daily",
            await _settings.GetAsync(AdminSettingKeys.BackupScheduleDay, cancellationToken) ?? "Friday");
    }

    public async Task<Result> SaveBackupScheduleAsync(BackupScheduleSettings request,
        CancellationToken cancellationToken = default)
    {
        if (!TimeOnly.TryParseExact(request.Time, "HH:mm", out _))
            return Result.Failure(new Error("backup.time", "وقت النسخة بصيغة HH:mm"));
        if (request.KeepCount is < 1 or > 365)
            return Result.Failure(new Error("backup.keep", "عدد النسخ المحفوظة من ١ إلى ٣٦٥"));

        var frequency = request.IsWeekly ? "weekly" : "daily";
        if (!Enum.TryParse<DayOfWeek>(request.Day, ignoreCase: true, out var weekday))
            return Result.Failure(new Error("backup.day", "يوم الأسبوع غير معروف"));

        // مجلد فاضي أو مش موجود = النسخة المجدولة هتفشل كل يوم بصمت. بنمنع الحفظ من الأول.
        if (request.Enabled)
        {
            if (string.IsNullOrWhiteSpace(request.Folder))
                return Result.Failure(new Error("backup.folder.empty",
                    "اختار مجلد النسخ الاحتياطي الأول — من غير مجلد مفيش نسخة مجدولة"));

            if (!Directory.Exists(request.Folder))
                return Result.Failure(new Error("backup.folder.missing",
                    $"المجلد «{request.Folder}» مش موجود — اعمل المجلد أو اختار مكان تاني"));

            var writable = ProbeWritable(request.Folder!);
            if (writable is not null)
                return Result.Failure(new Error("backup.folder.write",
                    $"مش قادر أكتب في «{request.Folder}»: {writable}"));
        }

        var before = await BackupScheduleAsync(cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.BackupScheduleEnabled, request.Enabled.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.BackupScheduleTime, request.Time, cancellationToken);
        await _settings.SetAsync(SettingKeys.BackupFolder, request.Folder ?? string.Empty, cancellationToken);
        await _settings.SetAsync(SettingKeys.BackupKeepCount, request.KeepCount.ToString(), cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.BackupScheduleFrequency, frequency, cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.BackupScheduleDay, weekday.ToString(), cancellationToken);

        await _audit.WriteAsync("settings.backup", nameof(AppSetting), "Backup",
            oldValueJson: $"{before.Enabled};{before.Describe()};{before.KeepCount}",
            newValueJson: $"{request.Enabled};{(frequency == "weekly" ? "weekly:" + weekday : "daily")};{request.Time};{request.KeepCount}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    // ===== حالة النسخ المجدول: المحاولة اليومية، الفشل المتتالي، والتنبيه =====

    /// <summary>آخر يوم اتعملت فيه محاولة نسخة مجدولة (نجحت أو فشلت).</summary>
    public async Task<DateOnly?> BackupLastAttemptAsync(CancellationToken cancellationToken = default)
    {
        var raw = await _settings.GetAsync(AdminSettingKeys.BackupLastAttemptDate, cancellationToken);
        return DateOnly.TryParseExact(raw ?? string.Empty, "yyyy-MM-dd", out var day) ? day : null;
    }

    /// <summary>بيسجل إن النهاردة اتعملت محاولة — عشان الفشل ما يتحسبش كل نص ساعة.</summary>
    public Task MarkBackupAttemptAsync(DateOnly day, CancellationToken cancellationToken = default) =>
        _settings.SetAsync(AdminSettingKeys.BackupLastAttemptDate, day.ToString("yyyy-MM-dd"), cancellationToken);

    /// <summary>عدد الفشل المتتالي الحالي.</summary>
    public async Task<int> BackupConsecutiveFailuresAsync(CancellationToken cancellationToken = default) =>
        (int)await _settings.GetDecimalAsync(AdminSettingKeys.BackupConsecutiveFailures, 0m, cancellationToken);

    /// <summary>اتعمل تنبيه للفشل المتتالي ولا لسه.</summary>
    public Task<bool> BackupFailureAlertedAsync(CancellationToken cancellationToken = default) =>
        _settings.GetBoolAsync(AdminSettingKeys.BackupFailureAlerted, false, cancellationToken);

    /// <summary>بيزود عدّاد الفشل واحد ويرجّع العدد الجديد.</summary>
    public async Task<int> RegisterBackupFailureAsync(CancellationToken cancellationToken = default)
    {
        var count = await BackupConsecutiveFailuresAsync(cancellationToken) + 1;
        await _settings.SetAsync(AdminSettingKeys.BackupConsecutiveFailures,
            count.ToString(CultureInfo.InvariantCulture), cancellationToken);
        return count;
    }

    public Task MarkBackupFailureAlertedAsync(CancellationToken cancellationToken = default) =>
        _settings.SetAsync(AdminSettingKeys.BackupFailureAlerted, "True", cancellationToken);

    /// <summary>نسخة نجحت: بيتصفر عدّاد الفشل ويتسجل وقت النجاح.</summary>
    public async Task RegisterBackupSuccessAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        await _settings.SetAsync(AdminSettingKeys.BackupConsecutiveFailures, "0", cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.BackupFailureAlerted, "False", cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.BackupLastSuccessAt,
            utcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), cancellationToken);
    }

    /// <summary>ملخص حالة النسخ للعرض: آخر نجاح، عدد الفشل المتتالي، والجدول.</summary>
    public async Task<string> BackupHealthAsync(CancellationToken cancellationToken = default)
    {
        var schedule = await BackupScheduleAsync(cancellationToken);
        var failures = await BackupConsecutiveFailuresAsync(cancellationToken);
        var last = await _settings.GetAsync(AdminSettingKeys.BackupLastSuccessAt, cancellationToken);

        var parts = new List<string>
        {
            schedule.Enabled ? "الجدول: " + schedule.Describe() : "الجدول: متوقف",
            string.IsNullOrWhiteSpace(schedule.Folder) ? "المجلد: مش متحدد" : "المجلد: " + schedule.Folder,
            string.IsNullOrWhiteSpace(last) ? "آخر نسخة ناجحة: مفيش" : "آخر نسخة ناجحة: " + last
        };
        if (failures > 0) parts.Add("فشل متتالي: " + failures);
        return string.Join(" · ", parts);
    }

    public async Task<Result> SaveIdleLogoutAsync(int minutes, CancellationToken cancellationToken = default)
    {
        if (minutes is < 0 or > 240)
            return Result.Failure(new Error("idle.minutes", "دقائق الخمول من ٠ إلى ٢٤٠"));

        var before = await _settings.GetDecimalAsync(AdminSettingKeys.IdleLogoutMinutes, 15m, cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.IdleLogoutMinutes, minutes.ToString(), cancellationToken);
        await _audit.WriteAsync("settings.idle", nameof(AppSetting), AdminSettingKeys.IdleLogoutMinutes,
            oldValueJson: before.ToString(), newValueJson: minutes.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>الطابعات المحفوظة في الإعدادات العامة (شاشة الإعدادات ← الطابعات).</summary>
    public async Task<PrinterSettings> PrinterSettingsAsync(CancellationToken cancellationToken = default) =>
        new(await _settings.GetAsync(AdminSettingKeys.LabelPrinter, cancellationToken),
            await _settings.GetAsync(AdminSettingKeys.ReceiptPrinter, cancellationToken));

    public async Task<Result> SavePrintersAsync(string? labelPrinter, string? receiptPrinter,
        CancellationToken cancellationToken = default)
    {
        await _settings.SetAsync(AdminSettingKeys.LabelPrinter, labelPrinter ?? string.Empty, cancellationToken);
        await _settings.SetAsync(AdminSettingKeys.ReceiptPrinter, receiptPrinter ?? string.Empty, cancellationToken);
        await _audit.WriteAsync("settings.printers", nameof(AppSetting), "Printers",
            newValueJson: $"{labelPrinter};{receiptPrinter}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<List<AppSetting>> AllSettingsAsync(CancellationToken cancellationToken = default) =>
        await _settings.AllAsync(cancellationToken);

    public async Task<Result> SetRawAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        var before = await _settings.GetAsync(key, cancellationToken);
        if (string.Equals(before, value, StringComparison.Ordinal)) return Result.Success();

        await _settings.SetAsync(key, value, cancellationToken);
        await _audit.WriteAsync("settings.change", nameof(AppSetting), key, oldValueJson: before, newValueJson: value,
            cancellationToken: cancellationToken);
        return Result.Success();
    }
}
