using AllamErp.Shared;

namespace AllamErp.Application.Services;

/// <summary>إعدادات الطباعة لجهاز/مستخدم (بند ١٨٠).</summary>
public sealed record DevicePrintSettings(
    string UserName,
    string MachineName,
    string? InvoicePrinter,
    string? ReceiptPrinter,
    string? LabelPrinter,
    string PaperSize,
    int MarginMm,
    int Copies)
{
    public static DevicePrintSettings Default(string userName, string machineName) =>
        new(userName, machineName, null, null, null, "A4", 0, 1); // هامش 0 = هامش المستند الأصلي
}

/// <summary>
/// إعدادات الجهاز والطباعة: كل مستخدم على كل جهاز ليه طابعته ومقاسه وهوامشه،
/// مع اختبار طباعة قبل ما يبدأ الشغل.
/// </summary>
public sealed class DeviceSettingsService
{
    private const string KeyPrefix = "Device.Print.";

    private readonly SettingsService _settings;

    public DeviceSettingsService(SettingsService settings) => _settings = settings;

    public static string KeyFor(string userName, string machineName) =>
        KeyPrefix + $"{userName}|{machineName}".ToLowerInvariant().Replace(' ', '_');

    public async Task<DevicePrintSettings> GetAsync(string userName, string machineName,
        CancellationToken cancellationToken = default)
    {
        var raw = await _settings.GetAsync(KeyFor(userName, machineName), cancellationToken);
        if (string.IsNullOrWhiteSpace(raw)) return DevicePrintSettings.Default(userName, machineName);

        var parts = raw.Split('|');
        if (parts.Length < 6) return DevicePrintSettings.Default(userName, machineName);

        return new DevicePrintSettings(
            userName,
            machineName,
            Null(parts[0]),
            Null(parts[1]),
            Null(parts[2]),
            string.IsNullOrWhiteSpace(parts[3]) ? "A4" : parts[3],
            int.TryParse(parts[4], out var margin) ? Math.Clamp(margin, 0, 40) : 10,
            int.TryParse(parts[5], out var copies) ? Math.Clamp(copies, 1, 20) : 1);
    }

    public async Task<Result> SaveAsync(DevicePrintSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(settings.UserName) || string.IsNullOrWhiteSpace(settings.MachineName))
            return Result.Failure(new Error("device.identity", "اسم المستخدم والجهاز مطلوبين"));

        if (settings.MarginMm is < 0 or > 40)
            return Result.Failure(new Error("device.margin", "الهامش لازم يكون بين 0 و40 مم"));

        var value = string.Join('|',
            settings.InvoicePrinter ?? string.Empty,
            settings.ReceiptPrinter ?? string.Empty,
            settings.LabelPrinter ?? string.Empty,
            settings.PaperSize,
            settings.MarginMm,
            settings.Copies);

        await _settings.SetAsync(KeyFor(settings.UserName, settings.MachineName), value, cancellationToken);
        return Result.Success();
    }

    /// <summary>سطور صفحة اختبار الطباعة — بترجع للواجهة اللي بتطبع فعلاً.</summary>
    public static IReadOnlyList<string> TestPageLines(DevicePrintSettings settings) => new[]
    {
        "علام تكستايل — صفحة اختبار الطباعة",
        $"المستخدم: {settings.UserName}",
        $"الجهاز: {settings.MachineName}",
        $"المقاس: {settings.PaperSize} · الهامش: {settings.MarginMm} مم · النسخ: {settings.Copies}",
        $"الطابعة: {settings.InvoicePrinter ?? "الافتراضية في ويندوز"}",
        $"التاريخ: {DateTime.Now:dd/MM/yyyy HH:mm}"
    };

    private static string? Null(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
