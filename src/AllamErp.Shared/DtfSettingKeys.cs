namespace AllamErp.Shared;

/// <summary>
/// مفاتيح إعدادات قسم DTF. كل رقم في تكلفة القسم بيتقرأ من هنا — مفيش رقم ثابت في الكود،
/// واللي مش متسجل بيظهر في «مطلوب منك» جوه لوحة القسم.
/// </summary>
public static class DtfSettingKeys
{
    /// <summary>الهامش الجانبي في التعشيش (سم).</summary>
    public const string SideMarginCm = "Dtf.SideMarginCm";
    /// <summary>هامش أعلى وأسفل الشيت (سم).</summary>
    public const string TopBottomMarginCm = "Dtf.TopBottomMarginCm";
    /// <summary>الفراغ بين التصميمات (سم).</summary>
    public const string DesignGapCm = "Dtf.DesignGapCm";
    /// <summary>أقصى طول شيت فيلم (متر).</summary>
    public const string MaxSheetLengthM = "Dtf.MaxSheetLengthM";
    /// <summary>نسبة العيوب المتوقعة — بتزوّد الطول المطبوع الفعلي.</summary>
    public const string DefectRatePct = "Dtf.DefectRatePct";
    /// <summary>دقايق مناولة الشيت الواحد.</summary>
    public const string HandlingMinPerSheet = "Dtf.HandlingMinPerSheet";
    /// <summary>دقايق مناولة القطعة الواحدة.</summary>
    public const string HandlingMinPerPiece = "Dtf.HandlingMinPerPiece";
    /// <summary>أجر ساعة العامل في القسم.</summary>
    public const string LabourRatePerHour = "Dtf.LabourRatePerHour";
    /// <summary>إيجار القسم في الشهر — بيتوزّع على ساعات التشغيل.</summary>
    public const string RentPerMonth = "Dtf.RentPerMonth";
    /// <summary>ساعات تشغيل القسم في الشهر (أساس توزيع الإيجار والصيانة).</summary>
    public const string MonthlyMachineHours = "Dtf.MonthlyMachineHours";
    /// <summary>سعر ساعة التطبيع (تشغيل عند الغير) — بيتحسب بدل الإهلاك لو المكنة مش ملكنا.</summary>
    public const string OutsourcePerHour = "Dtf.OutsourcePerHour";
    /// <summary>الافتراضي لنوع التشغيل في القسم: طباعة للغير.</summary>
    public const string DefaultMode = "Dtf.DefaultMode";
    /// <summary>الوضع الافتراضي للجودة في أمر جديد.</summary>
    public const string DefaultQualityMode = "Dtf.DefaultQualityMode";

    public static readonly string[] All =
    {
        SideMarginCm, TopBottomMarginCm, DesignGapCm, MaxSheetLengthM, DefectRatePct,
        HandlingMinPerSheet, HandlingMinPerPiece, LabourRatePerHour, RentPerMonth,
        MonthlyMachineHours, OutsourcePerHour, DefaultMode, DefaultQualityMode
    };
}
