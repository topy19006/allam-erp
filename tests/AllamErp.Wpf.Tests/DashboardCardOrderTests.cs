using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الوعد اللي المستخدم فهمه: «رتّب الكروت، اقفل البرنامج، افتحه — الترتيب زي ما هو».
/// التيست بيمشي على المسار الحقيقي: <see cref="DashboardViewModel.MoveCardToAsync"/> بتحفظ،
/// وبعدين نطاق جديد (زي إعادة فتح البرنامج) بيقرا نفس الترتيب من القاعدة.
/// </summary>
public sealed class DashboardCardOrderTests
{
    [Fact]
    public void Moving_a_card_saves_the_order_and_a_fresh_open_reads_it_back()
    {
        using var host = HostWithWritesAllowed();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            string[] after;
            using (var scope = host.CreateScope())
            {
                var vm = ActivatorUtilities.CreateInstance<DashboardViewModel>(scope.ServiceProvider);
                var load = vm.LoadAsync();
                UiTestThread.PumpUntil(dispatcher, load);
                load.GetAwaiter().GetResult();

                var before = Ordered(vm);
                before.Should().HaveCount(DashboardCardSlots.Slots.Count,
                    "الشاشة بتعرض التسعة أقسام اللي المستخدم يقدر يرتّبها");

                var move = vm.MoveCardToAsync("kpis", 3);
                UiTestThread.PumpUntil(dispatcher, move);
                move.GetAwaiter().GetResult();

                after = Ordered(vm);
                after.Should().NotEqual(before, "السحب لازم يغيّر الترتيب فعلًا");
                after[3].Should().Be("kpis", "القسم اللي اتحرك بيقعد في المكان اللي اتحط فيه");
            }

            // «اقفل وافتح»: نطاق جديد على نفس القاعدة — مش نفس الـViewModel.
            using (var reopened = host.CreateScope())
            {
                var vm = ActivatorUtilities.CreateInstance<DashboardViewModel>(reopened.ServiceProvider);
                var load = vm.LoadAsync();
                UiTestThread.PumpUntil(dispatcher, load);
                load.GetAwaiter().GetResult();

                Ordered(vm).Should().Equal(after, "الترتيب المحفوظ لازم يرجع زي ما هو بعد إعادة الفتح");
            }
        });
    }

    [Fact]
    public void Hiding_a_card_is_saved_too_and_survives_a_fresh_open()
    {
        using var host = HostWithWritesAllowed();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            using (var scope = host.CreateScope())
            {
                var vm = ActivatorUtilities.CreateInstance<DashboardViewModel>(scope.ServiceProvider);
                var load = vm.LoadAsync();
                UiTestThread.PumpUntil(dispatcher, load);
                load.GetAwaiter().GetResult();

                var toggle = vm.ToggleCardCommand.ExecuteAsync("treasury");
                UiTestThread.PumpUntil(dispatcher, toggle);
                toggle.GetAwaiter().GetResult();

                vm.CardPreferences.Single(card => card.Key == "treasury").IsHidden.Should().BeTrue();
            }

            using (var reopened = host.CreateScope())
            {
                var vm = ActivatorUtilities.CreateInstance<DashboardViewModel>(reopened.ServiceProvider);
                var load = vm.LoadAsync();
                UiTestThread.PumpUntil(dispatcher, load);
                load.GetAwaiter().GetResult();

                vm.CardPreferences.Single(card => card.Key == "treasury").IsHidden
                    .Should().BeTrue("الإخفاء محفوظ زي الترتيب");
            }
        });
    }

    private static string[] Ordered(DashboardViewModel vm) =>
        vm.CardPreferences.OrderBy(card => card.SortOrder).Select(card => card.Key).ToArray();

    /// <summary>
    /// الجهاز اللي التيست بيشتغل عليه مالوش ترخيص مفعّل، وبوابة الكتابة بتمنع حفظ أي حاجة
    /// مش مستثناة — فحفظ ترتيب الكروت بيرمي <c>LicenseWriteBlockedException</c>.
    /// التيست هنا بيسأل عن الحفظ والقراءة، مش عن الترخيص: بنركّب بوابة مفتوحة.
    /// </summary>
    private sealed class WritableLicense : ILicenseWriteGate
    {
        public string? BlockReason => null;
    }

    private static ScreenHost HostWithWritesAllowed() =>
        new(services => services.AddSingleton<ILicenseWriteGate>(new WritableLicense()));
}
