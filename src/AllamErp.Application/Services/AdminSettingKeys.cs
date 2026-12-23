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

    // ١٣.٨ التحديث
    public const string UpdateFeedUrl = "Update.FeedUrl";

    // ١١.٧ دخول الورشة
    public const string WorkshopPinEnabled = "Security.WorkshopPinEnabled";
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

    public static readonly string[] All =
    {
        ExpenseDelete, VoucherDelete, PeriodClose, BackupRestore, SettingsChange, UserDelete,
        AttachmentCleanup, DepreciationRun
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
        _ => actionKey
    };
}
