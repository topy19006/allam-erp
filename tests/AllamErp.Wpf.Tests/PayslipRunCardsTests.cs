using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// «قسايم الرواتب»: الكروت التلاتة (صافي/ضريبة/تأمينات) كانت بتفضل «0.00» لحد ما المستخدم
/// يضغط «عرض القسايم»، مع إن المسير متحسب ومختار في القايمة. رقم كداب على الشاشة من أول ما تفتحها.
/// </summary>
public sealed class PayslipRunCardsTests
{
    [Fact]
    public void Cards_show_the_selected_run_totals_without_opening_the_payslips()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.PayrollRuns.Add(new PayrollRun
            {
                Month = "2026-12",
                Status = "draft",
                TotalGross = 159_922.50m,
                TotalNet = 120_013.44m,
                GrossTotal = 159_922.50m,
                TotalTax = 13_950.69m,
                TotalEmployeeInsurance = 11_780.00m,
                TotalEmployerInsurance = 17_853.82m,
                SocialInsuranceTotal = 29_633.82m,
                CreatedAt = new DateTime(2026, 12, 31, 9, 0, 0, DateTimeKind.Utc)
            });
            db.SaveChanges();

            var vm = scope.ServiceProvider.GetRequiredService<HrPayslipsViewModel>();

            var load = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, load);
            load.GetAwaiter().GetResult();

            vm.SelectedRun.Should().NotBeNull("فيه مسير واحد محسوب، فلازم يتختار لوحده");
            vm.Runs.Should().ContainSingle();
            vm.Runs[0].TotalNet.Should().Be("120,013.44", "عمود «الصافي» بيكتب الرقم كامل — 20,013.44 كانت قص");

            // من غير أي ضغط على «عرض القسايم»: الكروت بتقرأ إجماليات المسير نفسه.
            vm.TotalNetLabel.Should().Be("120,013.44", "صافي المسير المختار");
            vm.TotalTaxLabel.Should().Be("13,950.69", "ضريبة كسب العمل في المسير");
            // القرار (١ يناير ٢٠٢٧): الرقم الأساسي على الكارت = حصة الموظف، بنفس نطاق كارت المسير،
            // وحصة الشركة في سطر تحته. قبل كده كان الكارت بيجمع الاتنين وكارت المسير بيجمع واحد،
            // فالرقمين صح ويبانوا متناقضين.
            vm.TotalInsuranceLabel.Should().Be("11,780.00", "حصة الموظف = نفس نطاق كارت المسير");
            vm.TotalInsuranceNote.Should().Contain("17,853.82", "حصة الشركة ظاهرة في سطر تحت، مش مدموجة");
        });
    }

    [Fact]
    public void No_runs_shows_a_dash_not_zero()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<HrPayslipsViewModel>();

            var load = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, load);
            load.GetAwaiter().GetResult();

            vm.Runs.Should().BeEmpty("قاعدة فاضية، مفيش مسير متحسب");
            vm.TotalNetLabel.Should().Be("—", "«0.00» بيوهم إن المسير موجود وفاضي");
            vm.TotalTaxLabel.Should().Be("—");
            vm.TotalInsuranceLabel.Should().Be("—");
        });
    }
}
