using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

/// <summary>صف واحد في الكارت بعد التنسيق للعرض — الرقم والفرق ولونه.</summary>
public sealed class ChangeRowItem
{
    public ChangeRowItem(ChangeRow row)
    {
        Title = row.Title;
        Detail = row.Detail ?? string.Empty;
        ValueText = ValueTextOf(row);
        DeltaText = DeltaTextOf(row);
        Tone = row.IsNew ? "new" : row.IsFlat ? "flat" : row.IsBetter ? "good" : row.IsWorse ? "bad" : "flat";
        AutomationName = $"{row.Title}: {ArFormat.Strip(ValueText)} {ArFormat.Strip(DeltaText)}";
    }

    public string Title { get; }

    public string Detail { get; }

    public string ValueText { get; }

    public string DeltaText { get; }

    /// <summary>good / bad / flat / new — الـDataTemplate بيحوّلها للون الـpill.</summary>
    public string Tone { get; }

    public string AutomationName { get; }

    private static string ValueTextOf(ChangeRow row) => row.Unit switch
    {
        ChangeUnit.Percent => ArFormat.Isolate(row.Current.ToString("0.0", CultureInfo.InvariantCulture) + "%"),
        ChangeUnit.Days => ArFormat.Isolate(row.Current.ToString("0.0", CultureInfo.InvariantCulture)) + " يوم",
        _ => ArFormat.Number(row.Current, "N0")
    };

    /// <summary>
    /// الفرق: نسبة لو الرقم اللي قبله كان أكبر من صفر، وإلا الفرق المطلق.
    /// الإشارة جوه عزل الاتجاه عشان «+12.4%» ماتتقلبش في نص عربي.
    /// </summary>
    private static string DeltaTextOf(ChangeRow row)
    {
        if (row.IsNew) return "جديد";
        if (row.IsFlat) return "ثابت";

        var sign = row.Delta > 0m ? "+" : "-";
        if (row.DeltaPct is { } percent)
            return ArFormat.Isolate(sign + Math.Abs(percent).ToString("0.0", CultureInfo.InvariantCulture) + "%");

        var magnitude = Math.Abs(row.Delta);
        var text = row.Unit == ChangeUnit.Days
            ? magnitude.ToString("0.0", CultureInfo.InvariantCulture)
            : magnitude.ToString("N0", CultureInfo.InvariantCulture);
        return ArFormat.Isolate(sign + text);
    }
}

/// <summary>
/// كارت «اللي اتغير من آخر مرة» في شاشة التقارير: بياخد أرقام دلوقتي، ويقارنها بالأرقام
/// المحفوظة لآخر زيارة لنفس المستخدم (في جدول الإعدادات)، وبعدها يسجّل الزيارة الحالية.
/// زر «فان فترة تانية» بيقارن بأقرب أرقام محفوظة قبل أسبوع.
/// </summary>
public partial class ChangeSummaryCard : UserControl
{
    private const int OtherPeriodDays = 7;

    /// <summary>أقصى وقت بنستنى فيه أرقام التقارير قبل ما نعرض رسالة بدل هيكل التحميل.</summary>
    private static readonly TimeSpan CollectTimeout = TimeSpan.FromSeconds(12);

    private const string ReadFailedMessage =
        "مش قادرين نقرا أرقام التقارير دلوقتي — حدّث الشاشة وجرّب تاني.";

    private IReadOnlyList<ChangeMetric> _metrics = Array.Empty<ChangeMetric>();
    private int _userId;
    private DateOnly _today;
    private bool _showingOtherPeriod;
    private bool _started;

    public ChangeSummaryCard()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>
    /// التحميل بيمشي على مساره المستقل مش على قفل تحميل الشاشات (ScreenLoadGate): الكارت بياخد
    /// نطاق خدماته بنفسه، فمش محتاج يستنى تحميل شاشة التقارير كلها قبل ما يرسم أرقامه.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _ = LoadSafelyAsync();
    }

    private async Task LoadSafelyAsync()
    {
        try
        {
            await LoadAsync();
        }
        catch
        {
            ShowMessage(ReadFailedMessage);
        }
    }

    /// <summary>
    /// حاوية الخدمات اللي الكارت بيقرا منها. الشاشة الأب بتمررها (هي اللي عارفة الـscope)،
    /// ولو مجاتش بنجرّب حاوية التطبيق.
    /// </summary>
    public IServiceProvider? Services { get; set; }

    /// <summary>بيقرا الأرقام، يرسم المقارنة، وبعدها يسجّل الزيارة الحالية.</summary>
    internal async Task LoadAsync()
    {
        if (_started) return;
        _started = true;

        var provider = Provider();
        if (provider is null)
        {
            ShowMessage(ReadFailedMessage);
            return;
        }

        _userId = CurrentUserId(provider);
        _today = Today(provider);
        _metrics = await CollectWithTimeoutAsync(provider);

        if (_metrics.Count == 0)
        {
            ShowMessage(ReadFailedMessage);
            return;
        }

        await RenderAsync();

        // التسجيل بعد الرسم: المرة الجاية بتتقارن بالأرقام اللي المستخدم شافها.
        await RecordAsync();
    }

    private void OnTogglePeriod(object sender, RoutedEventArgs e)
    {
        _showingOtherPeriod = !_showingOtherPeriod;
        _ = RenderSafelyAsync();
    }

    private async Task RenderSafelyAsync()
    {
        try
        {
            await RenderAsync();
        }
        catch
        {
            ShowMessage("مش قادرين نقرا الأرقام المحفوظة — جرّب تحديث الشاشة.");
        }
    }

    private async Task RenderAsync()
    {
        var days = _showingOtherPeriod ? OtherPeriodDays : 0;
        var summary = await CompareAsync(days);
        if (summary is null)
        {
            ShowMessage("مش قادرين نقرا الأرقام المحفوظة — جرّب تحديث الشاشة.");
            return;
        }

        RowsHost.ItemsSource = summary.Rows.Select(row => new ChangeRowItem(row)).ToList();
        RowsHost.Visibility = Visibility.Visible;
        LoadingHost.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Collapsed;
        PeriodButton.Visibility = Visibility.Visible;
        SubtitleText.Text = SubtitleFor(summary, days);
        PeriodButton.Content = _showingOtherPeriod ? "رجّعني لآخر زيارة" : "فان فترة تانية";
    }

    private string SubtitleFor(ChangeSummary summary, int days)
    {
        if (days <= 0)
        {
            if (summary.IsFirstVisit)
                return "أول زيارة — الأرقام دي بقت المرجع اللي المرة الجاية هتتقارن بيه.";

            var moment = MomentLabel(summary.ComparedWith);
            return string.IsNullOrEmpty(moment)
                ? "مقارنة بآخر مرة فتحت فيها التقارير."
                : "مقارنة بآخر مرة فتحت فيها التقارير (" + moment + ").";
        }

        if (summary.IsFirstVisit)
            return "لسه مفيش أرقام محفوظة من " + OtherPeriodDays + " يوم — الكارت بيسجّل من دلوقتي.";

        var label = MomentLabel(summary.ComparedWith);
        return string.IsNullOrEmpty(label) ? "مقارنة بأقدم أرقام محفوظة." : "مقارنة بأرقام " + label + ".";
    }

    private string MomentLabel(DateTimeOffset? at)
    {
        if (at is not { } moment) return string.Empty;

        var local = moment.ToLocalTime();
        var day = DateOnly.FromDateTime(local.DateTime);
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return day == _today ? "النهاردة " + time : day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    private void ShowMessage(string message)
    {
        RowsHost.Visibility = Visibility.Collapsed;
        LoadingHost.Visibility = Visibility.Collapsed;
        EmptyText.Text = message;
        EmptyText.Visibility = Visibility.Visible;
        SubtitleText.Text = "الأرقام بتيجي من نفس مصادر شاشة التقارير.";
        PeriodButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>لو قراية الأرقام علّقت (قاعدة مقفولة، اتصال بطيء) بنقفل التحميل وبنقول للمستخدم بدل ما الكارت يفضل فاضي.</summary>
    private static async Task<IReadOnlyList<ChangeMetric>> CollectWithTimeoutAsync(IServiceProvider provider)
    {
        var collecting = CollectMetricsAsync(provider);
        var finished = await Task.WhenAny(collecting, Task.Delay(CollectTimeout));
        return finished == collecting ? await collecting : Array.Empty<ChangeMetric>();
    }

    private async Task<ChangeSummary?> CompareAsync(int days)
    {
        using var scope = CreateScope();
        if (scope?.ServiceProvider.GetService(typeof(IChangeSummaryService)) is not IChangeSummaryService service)
            return null;

        return await service.CompareAsync(_metrics, _userId, days);
    }

    private async Task RecordAsync()
    {
        using var scope = CreateScope();
        if (scope?.ServiceProvider.GetService(typeof(IChangeSummaryService)) is not IChangeSummaryService service)
            return;

        await service.RecordAsync(_metrics, _userId);
    }

    private IServiceScope? CreateScope()
    {
        var provider = Provider();
        if (provider?.GetService(typeof(IServiceScopeFactory)) is not IServiceScopeFactory factory) return null;
        return factory.CreateScope();
    }

    /// <summary>
    /// حاوية الخدمات لأي مضيف غير التطبيق نفسه (زي أداة اللقطات اللي بتبني الـhost بتاعها):
    /// المضيف بيحطها مرة واحدة قبل ما يفتح الشل، فالكارت مش محتاج الشاشة الأب تمرّرها.
    /// </summary>
    public static IServiceProvider? HostServices { get; set; }

    /// <summary>حاوية الخدمات: اللي الشاشة مررتها، وإلا حاوية المضيف، وإلا حاوية التطبيق.</summary>
    private IServiceProvider? Provider()
    {
        if (Services is not null) return Services;
        if (HostServices is not null) return HostServices;

        try
        {
            return AllamErp.Wpf.App.Services;
        }
        catch
        {
            return null;
        }
    }

    private static int CurrentUserId(IServiceProvider provider)
    {
        try
        {
            var user = provider.GetService(typeof(ICurrentUser)) as ICurrentUser;
            return user?.UserId ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    private static DateOnly Today(IServiceProvider provider)
    {
        try
        {
            var clock = provider.GetService(typeof(IClock)) as IClock;
            if (clock is not null) return clock.Today;
        }
        catch
        {
            // مفيش ساعة في الحاوية (اختبار/أداة) — بنستخدم ساعة الجهاز.
        }

        return DateOnly.FromDateTime(DateTime.Now);
    }

    /// <summary>
    /// الأرقام من خدمة الرئيسية (نفس مصادر الشاشة) في نطاق خدمات مستقل،
    /// عشان الكارت مايعتمدش على الـDataContext بتاع الشاشة اللي هو جواها.
    /// </summary>
    private static async Task<IReadOnlyList<ChangeMetric>> CollectMetricsAsync(IServiceProvider provider)
    {
        try
        {
            if (provider.GetService(typeof(IServiceScopeFactory)) is not IServiceScopeFactory factory)
                return Array.Empty<ChangeMetric>();

            using var scope = factory.CreateScope();
            if (scope.ServiceProvider.GetService(typeof(DashboardService)) is not DashboardService dashboard)
                return Array.Empty<ChangeMetric>();

            var snapshot = await dashboard.LoadAsync();
            var kpis = snapshot.Kpis;

            return new[]
            {
                new ChangeMetric("sales.month", "المبيعات المحققة", kpis.MonthSales, ChangeUnit.Money,
                    ChangeDirection.HigherIsBetter, "الشهر لحد النهاردة"),
                new ChangeMetric("stock.value", "قيمة المخزون", kpis.StockValue, ChangeUnit.Money,
                    ChangeDirection.Neutral, "بمتوسط التكلفة"),
                new ChangeMetric("orders.open", "أوامر شغّالة", kpis.OpenOrders, ChangeUnit.Count,
                    ChangeDirection.Neutral, "لسه مفتوحة"),
                new ChangeMetric("orders.late", "أوامر متأخرة", kpis.LateOrders, ChangeUnit.Count,
                    ChangeDirection.LowerIsBetter, "عدّت ميعادها"),
                new ChangeMetric("items.below", "أصناف تحت الحد", kpis.ItemsBelowMinimum, ChangeUnit.Count,
                    ChangeDirection.LowerIsBetter, "محتاجة شراء")
            };
        }
        catch
        {
            return Array.Empty<ChangeMetric>();
        }
    }
}
