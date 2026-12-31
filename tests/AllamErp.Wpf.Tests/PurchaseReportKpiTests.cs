using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// كروت القيمة فوق جدول تقارير المشتريات: «مقارنة أسعار الموردين» مالوش إجمالي قيمة ولا متأخر
/// ولا مستحق، فالتلات كروت كانت بتتعرض بـ«0.00» ثابت — رقم كداب. بتتخفي في النوع ده وبس،
/// وباقي الأنواع كروتها ظاهرة بأرقامها الحقيقية.
/// </summary>
public sealed class PurchaseReportKpiTests
{
    [Fact]
    public void Value_cards_are_hidden_only_for_the_price_comparison_report()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            // نفس حالة المضيف: الأمر بينادى من بره لفة الـDispatcher.
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<PurchaseReportsViewModel>();

            var load = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, load);
            load.GetAwaiter().GetResult();

            vm.SelectedReport!.Key.Should().Be("prices");
            vm.ShowValueKpis.Should().BeFalse(
                "«أسعار اتغيرت» مالوش إجمالي قيمة — الكروت دي كانت بتعرض «0.00» ثابت");

            foreach (var key in new[] { "delivery", "statement" })
            {
                vm.SelectedReport = vm.Reports.Single(report => report.Key == key);
                var refresh = vm.RefreshCommand.ExecuteAsync(null);
                UiTestThread.PumpUntil(dispatcher, refresh);
                refresh.GetAwaiter().GetResult();

                vm.ShowValueKpis.Should().BeTrue($"«{key}» فيه أرقام حقيقية للكروت");
            }

            // الرجوع للنوع الأول بيرجّع الإخفاء — الحالة بتتحسب من جديد مع كل تحميل.
            vm.SelectedReport = vm.Reports.Single(report => report.Key == "prices");
            var back = vm.RefreshCommand.ExecuteAsync(null);
            UiTestThread.PumpUntil(dispatcher, back);
            back.GetAwaiter().GetResult();
            vm.ShowValueKpis.Should().BeFalse();
        });
    }
}
