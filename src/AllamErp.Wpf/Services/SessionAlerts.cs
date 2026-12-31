using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Services;

/// <summary>
/// إشعار واحد جاهز للعرض: النوع، العنوان، السطر، وزر واحد يودّي للمكان اللي فيه التصرف.
/// </summary>
public sealed record SessionAlert(
    string Key,
    NotificationKind Kind,
    string Title,
    string Message,
    string? ActionLabel = null,
    string? ScreenKey = null);

/// <summary>
/// الإشعارات اللي بتيجي من أحداث حقيقية، مش من سيدر تصوير.
///
/// القاعدة اللي بنمشي عليها: الإشعار للي محتاج **تصرف**، مش لتأكيد حاجة محمد شايفها
/// قدامه على الشاشة. عشان كده مفيش «تم الحفظ» ولا «تم الحفظ في المخزن» ولا «النسخة
/// الاحتياطية خلصت» — دي ضوضاء بتخلي الإشعار الحقيقي مايتشافش.
///
/// الأحداث المعتمدة: فواتير متأخرة، أصناف تحت الحد الأدنى، أوامر إنتاج عدّت ميعاد
/// التسليم، ورصيد خزنة سالب. ولو فيه أكتر من ٣ أحداث من نفس النوع، إشعار واحد مجمّع
/// («٥ فواتير متأخرة») بدل خمس كروت.
/// </summary>
public static class SessionAlerts
{
    /// <summary>أكتر من كده من نفس النوع بيتحوّل لإشعار واحد مجمّع.</summary>
    public const int MaxPerKind = 3;

    private const string LateCustomerKind = "late-customer";
    private const string OutOfStockKind = "out-of-stock";
    private const string LateOrderKind = "late-order";

    /// <summary>
    /// القواعد نفسها من غير قاعدة بيانات ولا واجهة — عشان تتختبر لوحدها.
    /// </summary>
    public static IReadOnlyList<SessionAlert> Build(IReadOnlyList<HomeAlert> alerts, decimal? negativeCashBalance = null)
    {
        var result = new List<SessionAlert>();

        AddGroup(result, alerts, LateCustomerKind, "فواتير متأخرة", NotificationKind.Warning,
            "عميل متأخر", "افتح كشف الحساب", "CustomerStatement",
            one: alert => new SessionAlert(alert.Key, NotificationKind.Warning, "فاتورة متأخرة", alert.Detail,
                "افتح كشف الحساب", "CustomerStatement"),
            many: count => new SessionAlert("late-customer:all", NotificationKind.Warning, "فواتير متأخرة",
                $"{count.ToString("N0", CultureInfo.InvariantCulture)} عميل عليهم متأخرات — افتح كشف الحساب",
                "افتح المتأخرات", "CustomerStatement"));

        AddGroup(result, alerts, OutOfStockKind, "أصناف تحت الحد الأدنى", NotificationKind.Warning,
            "صنف خلص", "افتح المخزون", "Items",
            one: alert => new SessionAlert(alert.Key, NotificationKind.Warning, "صنف تحت الحد الأدنى",
                $"{alert.Title} — {alert.Detail}", "افتح المخزون", "Items"),
            many: count => new SessionAlert("out-of-stock:all", NotificationKind.Warning, "أصناف تحت الحد الأدنى",
                $"{count.ToString("N0", CultureInfo.InvariantCulture)} صنف وصل للحد الأدنى — افتح المخزون",
                "افتح المخزون", "Items"));

        AddGroup(result, alerts, LateOrderKind, "أوامر إنتاج متأخرة", NotificationKind.Error,
            "أمر متأخر", "افتح الإنتاج", "Production",
            one: alert => new SessionAlert(alert.Key, NotificationKind.Error, "أمر إنتاج متأخر", alert.Detail,
                "افتح الإنتاج", "Production"),
            many: count => new SessionAlert("late-order:all", NotificationKind.Error, "أوامر إنتاج متأخرة",
                $"{count.ToString("N0", CultureInfo.InvariantCulture)} أمر عدّى ميعاد التسليم — دي فلوس بتتأخر",
                "افتح الإنتاج", "Production"));

        // رصيد خزنة سالب: إنذار مش معلومة.
        if (negativeCashBalance is < 0m)
        {
            result.Add(new SessionAlert("cash-negative", NotificationKind.Error, "رصيد خزنة سالب",
                $"خزنة رصيدها {MoneyFormatLabel(negativeCashBalance.Value)} — راجع الحركات قبل ما تصرف منها",
                "افتح الخزائن", "CashBoxes"));
        }

        // نفس المفتاح مرتين في نفس اللحظة (استعلام رجع نفس الأمر مرتين، أو نداء متكرر
        // في نفس الدقيقة) = إشعار واحد. التجميع هنا مش معتمد على المركز.
        return result
            .GroupBy(alert => alert.Key, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();
    }

    /// <summary>
    /// فشل عملية (حفظ/طباعة/ترحيل): إشعار إلزامي. الفشل الصامت أسوأ من أي إشعار —
    /// المستخدم لازم يعرف إن اللي عمله مانفذش، والمرجع يخلّيه يتكلم عنه.
    /// </summary>
    public static void PublishFailure(string what, string reference)
    {
        Navigation.ShellNavigation.Notify(new SessionAlert(
            $"failure:{reference}", NotificationKind.Error, "العملية مانفذتش",
            $"{what} — حصل خطأ والمرجع {reference}"));
    }

    private static string MoneyFormatLabel(decimal value) =>
        AllamErp.Wpf.Formatting.MoneyFormat.Amount(value);

    private static void AddGroup(List<SessionAlert> result, IReadOnlyList<HomeAlert> alerts, string kind,
        string title, NotificationKind tone, string singleTitle, string actionLabel, string screenKey,
        Func<HomeAlert, SessionAlert> one, Func<int, SessionAlert> many)
    {
        var matching = alerts.Where(alert => alert.Kind == kind).ToList();
        if (matching.Count == 0) return;

        if (matching.Count > MaxPerKind)
        {
            result.Add(many(matching.Count));
            return;
        }

        foreach (var alert in matching) result.Add(one(alert));
    }

    /// <summary>
    /// بيقرا التنبيهات الحقيقية من قاعدة البيانات ويحوّلها لإشعارات. بيتنادى مرة واحدة
    /// في الجلسة بعد ما الشل يفتح، عشان إشعارات المتأخرات تظهر من غير ما المستخدم يفتح شاشة.
    /// </summary>
    public static async Task PublishAsync(IServiceProvider provider)
    {
        // مفيش شل مسجّل (اختبارات، أدوات) = مفيش مكان نعرض فيه، فمفيش استعلام أصلًا.
        // التحذير في اللوج مقصود: لو ده حصل في الإنتاج يبقى الإشعارات بتختفي في صمت،
        // وده بالظبط العيب اللي الملف ده اتعمل عشان يمنعه.
        if (!Navigation.ShellNavigation.HasNotifyHandler)
        {
            Serilog.Log.Warning("SessionAlerts: no shell handler registered — session alerts skipped");
            return;
        }

        try
        {
            using var scope = provider.GetRequiredService<IServiceScopeFactory>().CreateScope();
            var services = scope.ServiceProvider;

            var db = services.GetRequiredService<AppDbContext>();
            var clock = services.GetRequiredService<IClock>();
            var user = services.GetRequiredService<ICurrentUser>();
            var license = services.GetRequiredService<ILicenseService>();

            var insights = new HomeInsightsService(db, clock, user, license);
            var alerts = await insights.LoadAlertsAsync();

            decimal? negativeCash = null;
            var balances = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                .ToListAsync(db.CashBoxes.Select(box => box.Balance));
            var negative = balances.Where(balance => balance < 0m).ToList();
            if (negative.Count > 0) negativeCash = negative.Min();

            var ready = Build(alerts, negativeCash);

            // الهاندلر ممكن يكون اتفك بين الحارس والنداء — لو حصل، بنقولها في اللوج
            // بعدد الإشعارات اللي ضاعت بدل ما تختفي في صمت.
            if (!Navigation.ShellNavigation.HasNotifyHandler)
            {
                Serilog.Log.Warning("SessionAlerts: no shell handler registered, {Count} alerts dropped", ready.Count);
                return;
            }

            foreach (var alert in ready) Navigation.ShellNavigation.Notify(alert);
        }
        catch (Exception)
        {
            // إشعارات الجلسة رفاهية: لو الاستعلام فشل، البرنامج بيفتح عادي ومفيش إشعار.
        }
    }
}
