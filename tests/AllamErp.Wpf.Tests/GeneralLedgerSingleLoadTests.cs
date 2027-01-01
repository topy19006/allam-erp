using System.Windows.Threading;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// دفتر الأستاذ كان بيعمل تحميلين في نفس الفتحة: أول تحميل بيملأ الحسابات ويختار «1210» من
/// جوه LoadAsync، والتعيين ده بيفجّر OnSelectedAccountChanged اللي بيشغّل LoadAsync تاني على
/// نفس الـDbContext قبل ما الأول يخلص. الاتنين بيتصادموا («A second operation was started on
/// this context instance») والشاشة تفضل معلّقة على «بيحمّل» لحد ما أداة القياس تخرج بمهلة.
///
/// الإصلاح: الاختيار الأول بيتحط في الحقل مباشرةً (والإشعار لسه بيتبعت للواجهة)، وتغيير
/// المستخدم للحساب بيمر على بوابة الشاشة فيترتب ورا أي تحميل شغّال بدل ما يزاحمه.
/// </summary>
public sealed class GeneralLedgerSingleLoadTests
{
    [Fact]
    public void The_first_load_finishes_without_a_second_load_on_the_same_context()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            // نفس حالة المضيف: الأمر بينادى من بره لفة الـDispatcher.
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<GeneralLedgerViewModel>();

            var load = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, load);
            load.GetAwaiter().GetResult();

            vm.Accounts.Should().NotBeEmpty("الحسابات القابلة للترحيل بتيجي من الخدمة");
            vm.SelectedAccount.Should().NotBeNull("الحساب الافتراضي بيتختار من غير ما يشغّل تحميل تاني");
            vm.IsLoading.Should().BeFalse("التحميل لازم يقفل حالته");
            vm.Subtitle.Should().NotBeNullOrWhiteSpace("الشاشة لازم تطلع بسطر الحساب والفترة");
        });
    }

    [Fact]
    public void Two_refreshes_in_a_row_do_not_read_the_same_context_at_once()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<GeneralLedgerViewModel>();

            var first = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, first);
            first.GetAwaiter().GetResult();

            // ضغطتين على «تحديث» ورا بعض: قبل الإصلاح كانوا بينادوا LoadAsync مباشرة،
            // فالتاني بيبدأ على نفس الـDbContext والأول لسه شغّال.
            var refreshOne = vm.RefreshCommand.ExecuteAsync(null);
            var refreshTwo = vm.RefreshCommand.ExecuteAsync(null);

            UiTestThread.PumpUntil(dispatcher, refreshOne);
            refreshOne.GetAwaiter().GetResult();
            UiTestThread.PumpUntil(dispatcher, refreshTwo);
            refreshTwo.GetAwaiter().GetResult();

            vm.IsLoading.Should().BeFalse("كل التحديثات خلصت وقفلت حالتها");
        });
    }

    [Fact]
    public void Changing_the_account_still_reloads_the_ledger()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<GeneralLedgerViewModel>();

            var first = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, first);
            first.GetAwaiter().GetResult();

            vm.Accounts.Count.Should().BeGreaterThan(1, "البيانات التجريبية فيها أكتر من حساب للترحيل");
            var other = vm.Accounts.First(account => account.Id != vm.SelectedAccount!.Id);

            // تغيير المستخدم للحساب: لازم يترتب على بوابة الشاشة ويعيد تحميل الحركة.
            vm.SelectedAccount = other;

            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && !vm.Subtitle.Contains(other.Code, StringComparison.Ordinal))
            {
                var frame = new DispatcherFrame();
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(5);
            }

            vm.SelectedAccount!.Id.Should().Be(other.Id);
            vm.Subtitle.Should().Contain(other.Code, "تغيير الحساب لازم يعيد تحميل حركته");
            vm.IsLoading.Should().BeFalse();
        });
    }
}
