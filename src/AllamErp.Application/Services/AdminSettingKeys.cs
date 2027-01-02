namespace AllamErp.Application.Services;

/// <summary>
/// مفاتيح الإعدادات اللي أضافها قسم المستخدمين والإعدادات والأدوات.
/// كلها في AppSettings، والقراءة والكتابة من SettingsService عشان مفيش مصدرين للحقيقة.
/// </summary>
public static class AdminSettingKeys
{
    // ١٢.٦ إعدادات التشغيل
    public const string AllowedReturnDays = "Sales.ReturnWindowDays";
    public const string AbsenceDeductionBasis = "HR.AbsenceDeductionBasis";
    public const string LateAlertMinutes = "Production.LateAlertMinutes";
    public const string InvoiceDueDays = "Sales.DefaultDueDays";

    // ١٢.٧ سياسة كلمة السر
    public const string PasswordMinLength = "Security.PasswordMinLength";
    public const string PasswordRequireSymbol = "Security.PasswordRequireSymbol";
    public const string PasswordExpiryDays = "Security.PasswordExpiryDays";
    public const string PasswordHistoryCount = "Security.PasswordHistoryCount";
    public const string LockoutMinutes = "Security.LockoutMinutes";
    public const string PasswordMinClasses = "Security.PasswordMinClasses";

    // أول تشغيل (بند ٦)
    public const string FirstRunPending = "Security.FirstRunPending";

    // الجلسات (بند ٢٠)
    public const string SingleSessionOnly = "Security.SingleSessionOnly";

    // ١٢.٣ الطابعات
    public const string LabelPrinter = "Print.LabelPrinter";
    public const string ReceiptPrinter = "Print.ReceiptPrinter";

    // ١١.٩ الخروج التلقائي
    public const string IdleLogoutMinutes = "Security.IdleLogoutMinutes";

    // ١٢.٩ النسخ المجدول
    public const string BackupScheduleEnabled = "Backup.ScheduleEnabled";
    public const string BackupScheduleTime = "Backup.ScheduleTime";
    /// <summary>daily أو weekly — الأسبوعي بيشتغل في يوم واحد بس.</summary>
    public const string BackupScheduleFrequency = "Backup.ScheduleFrequency";
    /// <summary>اسم اليوم (DayOfWeek) لما التكرار أسبوعي.</summary>
    public const string BackupScheduleDay = "Backup.ScheduleDay";
    /// <summary>آخر يوم اتعملت فيه محاولة نسخة (نجحت أو فشلت) — محاولة واحدة في اليوم.</summary>
    public const string BackupLastAttemptDate = "Backup.LastAttemptDate";
    /// <summary>وقت آخر نسخة نجحت (UTC).</summary>
    public const string BackupLastSuccessAt = "Backup.LastSuccessAt";
    /// <summary>عدد الفشل المتتالي — بيتصفر بأول نسخة ناجحة.</summary>
    public const string BackupConsecutiveFailures = "Backup.ConsecutiveFailures";
    /// <summary>اتعمل تنبيه للفشل المتتالي ولا لسه (مرة واحدة لكل سلسلة فشل).</summary>
    public const string BackupFailureAlerted = "Backup.FailureAlerted";

    // ١٣.٨ التحديث
    public const string UpdateFeedUrl = "Update.FeedUrl";

    // ١١.٧ دخول الورشة
    public const string WorkshopPinEnabled = "Security.WorkshopPinEnabled";

    // القسم ٢ — دقة المحاسبة وسلامة القيود
    /// <summary>حد أقصى لقيمة أي مستند مالي (صفر = بلا حد).</summary>
    public const string MaxDocumentAmount = "Accounting.MaxDocumentAmount";
    /// <summary>حد التأكيد للمبالغ الكبيرة (صفر = مقفول).</summary>
    public const string LargeAmountConfirmThreshold = "Accounting.LargeAmountConfirm";
    /// <summary>ترحيل تكلفة البضاعة المباعة تلقائيًا مع فاتورة البيع.</summary>
    public const string PostCogsOnInvoice = "Accounting.PostCogsOnInvoice";
    /// <summary>شرائح ضريبة كسب العمل «حد:نسبة».</summary>
    public const string IncomeTaxBrackets = "Payroll.IncomeTaxBrackets";
    public const string IncomeTaxAnnualExemption = "Payroll.IncomeTaxAnnualExemption";
    public const string IncomeTaxEnabled = "Payroll.IncomeTaxEnabled";
    public const string SocialInsuranceEmployeePct = "Payroll.SocialInsuranceEmployeePct";
    public const string SocialInsuranceEmployerPct = "Payroll.SocialInsuranceEmployerPct";
    public const string SocialInsuranceMaxWage = "Payroll.SocialInsuranceMaxWage";
    public const string SocialInsuranceEnabled = "Payroll.SocialInsuranceEnabled";
    /// <summary>حصة العامل في التأمينات بتتخصم من الوعاء قبل ضريبة كسب العمل (القانون المصري).</summary>
    public const string TaxBaseDeductsInsurance = "Payroll.TaxBaseDeductsInsurance";
    public const string EndOfServiceProvisionEnabled = "Payroll.EndOfServiceProvisionEnabled";
    public const string EndOfServiceFirstFiveYearsMonths = "Payroll.EndOfServiceFirstFiveMonths";
    public const string EndOfServiceAfterFiveYearsMonths = "Payroll.EndOfServiceAfterFiveMonths";
    /// <summary>جدول حدود أجر الاشتراك التأميني «سنة:حد أدنى:حد أقصى» — بيتعدل سنويًا من الإعدادات.</summary>
    public const string InsuranceWageLimitsSpec = "Payroll.InsuranceWageLimits";
    /// <summary>زيادة سنوية لأجر الاشتراك التأميني: مفتاح تشغيل (مقفول افتراضيًا عشان مفيش مسير يتغيّر من غير علم المحاسب).</summary>
    public const string InsuranceAnnualIncreaseEnabled = "Payroll.InsuranceAnnualIncreaseEnabled";
    /// <summary>نسبة الزيادة السنوية لأجر الاشتراك التأميني (٪) — الافتراضي ٣.</summary>
    public const string InsuranceAnnualIncreaseRate = "Payroll.InsuranceAnnualIncreaseRate";
    /// <summary>الشهر اللي بتتطبق فيه الزيادة مرة واحدة في السنة (١ = يناير).</summary>
    public const string InsuranceIncreaseMonth = "Payroll.InsuranceIncreaseMonth";
    public const string EndOfServiceMaxMonths = "Payroll.EndOfServiceMaxMonths";
}

/// <summary>العمليات الحساسة اللي بتحتاج موافقة مدير (١١.٦).</summary>
public static class SensitiveActions
{
    public const string ExpenseDelete = "expense.delete";
    public const string VoucherDelete = "voucher.delete";
    public const string PeriodClose = "period.close";
    public const string BackupRestore = "backup.restore";
    public const string SettingsChange = "settings.change";
    public const string UserDelete = "user.delete";
    public const string AttachmentCleanup = "attachments.cleanup";
    public const string DepreciationRun = "assets.depreciate";
    /// <summary>فاتورة فوق حد الاعتماد محتاجة موافقة مدير قبل الترحيل.</summary>
    public const string InvoiceOverThreshold = "sales.invoice.approve";

    /// <summary>
    /// المفاتيح اللي ليها **بوابة حقيقية** بتسأل عن الطلب قبل التنفيذ. أي مفتاح بيتسجّل ومحدش بيسأل عنه
    /// بيتشال من هنا: طلب اعتماد بلا بوابة بيوهم اللي بيعمله إن حد وافق.
    /// اللي اتشال ولإيه:
    /// - VoucherDelete / UserDelete / AttachmentCleanup: العملية نفسها مش موجودة في النظام.
    /// - PeriodClose: مقفولة بتأكيد كلمة سر (SensitiveActionService.PeriodClose) — مفيش داعي لطلب تاني.
    /// - BackupRestore: مقفولة بتأكيد كلمة سر (SensitiveActionService.BackupRestore) في مسار الاستعادة.
    /// - SettingsChange: محكومة بصلاحية «تعديل الإعدادات» وسجل التدقيق.
    /// - DepreciationRun: بتمشي جوه إقفال الفترة، واللي مقفول بتأكيد كلمة سر.
    /// </summary>
    public static readonly string[] All =
    {
        ExpenseDelete, InvoiceOverThreshold
    };

    public static string TitleAr(string actionKey) => actionKey switch
    {
        ExpenseDelete => "حذف مصروف",
        VoucherDelete => "حذف سند",
        PeriodClose => "إقفال فترة مالية",
        BackupRestore => "استعادة نسخة احتياطية",
        SettingsChange => "تغيير إعداد حساس",
        UserDelete => "حذف مستخدم",
        AttachmentCleanup => "تنظيف المرفقات",
        DepreciationRun => "ترحيل إهلاك",
        InvoiceOverThreshold => "اعتماد فاتورة فوق الحد",
        _ => actionKey
    };
}
