using AllamErp.Domain.Entities;
using AllamErp.Shared;

namespace AllamErp.Application.Services;

/// <summary>
/// إعدادات قسم DTF زي ما هي مسجلة في النظام. أي مفتاح ناقص بيتجمع في <see cref="Missing"/>
/// ويظهر في «مطلوب منك» جوه اللوحة — مفيش قيمة افتراضية مخفية في الكود.
/// </summary>
public sealed record DtfDepartmentSettings(
    decimal SideMarginCm,
    decimal TopBottomMarginCm,
    decimal DesignGapCm,
    decimal MaxSheetLengthM,
    decimal DefectRatePct,
    decimal HandlingMinPerSheet,
    decimal HandlingMinPerPiece,
    decimal LabourRatePerHour,
    decimal RentPerMonth,
    decimal MonthlyMachineHours,
    decimal OutsourcePerHour,
    OperationMode DefaultMode,
    string DefaultQualityMode,
    IReadOnlyList<string> Missing)
{
    /// <summary>الإيجار في ساعة تشغيل = الإيجار الشهري ÷ ساعات التشغيل الشهرية.</summary>
    public decimal RentPerHour => MonthlyMachineHours > 0m ? RentPerMonth / MonthlyMachineHours : 0m;

    public bool IsComplete => Missing.Count == 0;
}

public sealed class DtfSettingsService
{
    private readonly SettingsService _settings;

    public DtfSettingsService(SettingsService settings) => _settings = settings;

    public async Task<DtfDepartmentSettings> ReadAsync(CancellationToken cancellationToken = default)
    {
        var missing = new List<string>();

        async Task<decimal> NumberAsync(string key, string label)
        {
            var raw = await _settings.GetAsync(key, cancellationToken);
            if (string.IsNullOrWhiteSpace(raw))
            {
                missing.Add(label);
                return 0m;
            }

            return decimal.TryParse(raw, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var value)
                ? value
                : 0m;
        }

        var sideMargin = await NumberAsync(DtfSettingKeys.SideMarginCm, "الهامش الجانبي للتعشيش");
        var topBottom = await NumberAsync(DtfSettingKeys.TopBottomMarginCm, "هامش أعلى/أسفل الشيت");
        var gap = await NumberAsync(DtfSettingKeys.DesignGapCm, "الفراغ بين التصميمات");
        var maxSheet = await NumberAsync(DtfSettingKeys.MaxSheetLengthM, "أقصى طول شيت فيلم");
        var defect = await NumberAsync(DtfSettingKeys.DefectRatePct, "نسبة العيوب");
        var handlingSheet = await NumberAsync(DtfSettingKeys.HandlingMinPerSheet, "مناولة الشيت (دقيقة)");
        var handlingPiece = await NumberAsync(DtfSettingKeys.HandlingMinPerPiece, "مناولة القطعة (دقيقة)");
        var labour = await NumberAsync(DtfSettingKeys.LabourRatePerHour, "أجر ساعة العامل");
        var rent = await NumberAsync(DtfSettingKeys.RentPerMonth, "إيجار القسم الشهري");
        var monthlyHours = await NumberAsync(DtfSettingKeys.MonthlyMachineHours, "ساعات تشغيل القسم شهريًا");
        var outsource = await NumberAsync(DtfSettingKeys.OutsourcePerHour, "سعر ساعة التطبيع");

        var modeRaw = await _settings.GetAsync(DtfSettingKeys.DefaultMode, cancellationToken);
        var mode = ParseMode(modeRaw);

        var quality = await _settings.GetAsync(DtfSettingKeys.DefaultQualityMode, cancellationToken);
        if (string.IsNullOrWhiteSpace(quality)) quality = DtfQualityMode.Normal;

        return new DtfDepartmentSettings(sideMargin, topBottom, gap, maxSheet, defect, handlingSheet,
            handlingPiece, labour, rent, monthlyHours, outsource, mode, quality!, missing);
    }

    /// <summary>
    /// هل المخزون بيسمح بالرصيد السالب؟ الشيت بيقيس بيها قبل الصرف عشان يوقف برسالة واضحة
    /// بدل ما يسجّل التشغيل وبعدها الصرف يفشل.
    /// </summary>
    public Task<bool> AllowNegativeStockAsync(CancellationToken cancellationToken = default) =>
        _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);

    /// <summary>نوع التشغيل الافتراضي: من الإعدادات، ولو مش مسجل يرجع لافتراضي قسم DTF في العقد.</summary>
    private static OperationMode ParseMode(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "own" or "ownaccount" => OperationMode.OwnAccount,
        "print_for_others" or "printforothers" => OperationMode.PrintForOthers,
        "cmt_for_others" or "cmtforothers" => OperationMode.CmtForOthers,
        _ => OperationModes.DefaultFor(Departments.Dtf)
    };
}
