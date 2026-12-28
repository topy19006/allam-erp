using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Services;

/// <summary>
/// آخر إعدادات طباعة معروفة للجهاز/المستخدم، ماسكة في مكان واحد عشان الطباعة تقراها
/// من غير ما كل شاشة تروح تجيبها من الداتابيز. بتتحدث عند بداية الجلسة وعند الحفظ
/// في شاشة إعدادات الطباعة، وبتغذّي كمان مقاس الورق والهامش في المستندات (PageSetup).
/// </summary>
public static class PrintPreferences
{
    public static string PaperSize { get; private set; } = "A4";
    public static int MarginMm { get; private set; }
    public static int Copies { get; private set; } = 1;
    public static string? InvoicePrinter { get; private set; }
    public static string? ReceiptPrinter { get; private set; }
    public static string? LabelPrinter { get; private set; }

    /// <summary>بيتظبط من الشاشة أو من بداية الجلسة، وبيوصل الطباعة والمستندات بيه.</summary>
    public static void Apply(DevicePrintSettings settings)
    {
        PaperSize = settings.PaperSize;
        MarginMm = settings.MarginMm;
        Copies = settings.Copies is >= 1 and <= 50 ? settings.Copies : 1;
        InvoicePrinter = settings.InvoicePrinter;
        ReceiptPrinter = settings.ReceiptPrinter;
        LabelPrinter = settings.LabelPrinter;

        PageSetup.Configure(PaperSize, MarginMm);
        PrinterGateway.Configure(PrinterFor, () => Copies);
    }

    /// <summary>طابعة كل نوع مستند زي ما المستخدم ظبطها (فاضية = الطابعة الافتراضية).</summary>
    public static string? PrinterFor(PrintKind kind) => kind switch
    {
        PrintKind.Receipt => ReceiptPrinter,
        PrintKind.Label => LabelPrinter,
        _ => InvoicePrinter
    };

    /// <summary>قراءة الإعدادات مرة واحدة بعد تسجيل الدخول (المستخدم/الجهاز معروفين ساعتها).</summary>
    public static async Task RefreshAsync(IServiceScopeFactory scopes, string userName)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var devices = scope.ServiceProvider.GetRequiredService<DeviceSettingsService>();
            Apply(await devices.GetAsync(userName, Environment.MachineName));
        }
        catch (Exception)
        {
            // فشل قراءة الإعدادات مايمنعش الشغل: بنطبع بالافتراضي زي الأول.
        }
    }
}
