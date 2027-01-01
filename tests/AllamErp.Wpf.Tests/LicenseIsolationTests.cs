using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الظاهرة اللي كسرت build-test على main (ران 53076364149، sha 90cf7db2): مشروع اختبارات تاني
/// على نفس الجهاز (تكامل) بيفعّل ترخيص بمخزن العلامات الحقيقي، فبيسيب
/// HKCU\SOFTWARE\ALLAM\ERP\ActivationMarker. مضيف الشاشات كان بيقرا نفس العلامة وملف الترخيص
/// بتاعه (مجلد الـtemp المشترك) مش موجود → LicenseService بيرجع «بيانات الترخيص مش موجودة على
/// الجهاز — مسح ملف الترخيص مش بيرجّع نسخة تجريبية جديدة» → بوابة الترخيص في AppDbContext
/// بتقفل الكتابة → حفظ ترتيب كروت الرئيسية بيرمي LicenseWriteBlockedException.
/// </summary>
public sealed class LicenseIsolationTests
{
    [Fact]
    public void Saving_the_card_order_works_while_the_machine_says_it_was_activated_before()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var machineMarker = MachineActivationMarker.Force();
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var vm = ActivatorUtilities.CreateInstance<DashboardViewModel>(scope.ServiceProvider);
            var load = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, load);
            load.GetAwaiter().GetResult();

            var before = Ordered(vm);

            var move = vm.MoveCardToAsync("kpis", 3);
            UiTestThread.PumpUntil(dispatcher, move);
            Action save = () => move.GetAwaiter().GetResult();
            save.Should().NotThrow<LicenseWriteBlockedException>(
                "ترتيب الكروت مالهوش علاقة بحالة ترخيص الجهاز — مضيف الاختبار لازم يعزل الترخيص");

            var after = Ordered(vm);
            after.Should().NotEqual(before, "السحب لازم يغيّر الترتيب فعلًا");
            after[3].Should().Be("kpis");
        });
    }

    private static string[] Ordered(DashboardViewModel vm) =>
        vm.CardPreferences.OrderBy(card => card.SortOrder).Select(card => card.Key).ToArray();

    /// <summary>
    /// بيحاكي اللي بيحصل على رانر الـCI: علامة تفعيل على مستوى الجهاز في الريجستري، من غير
    /// ملف ترخيص. المسار والقيمة نفس اللي في LicenseRecordStore (MarkerKeyPath / MarkerValue).
    /// </summary>
    private sealed class MachineActivationMarker : IDisposable
    {
        private const string KeyPath = @"SOFTWARE\ALLAM\ERP";
        private const string ValueName = "ActivationMarker";

        private readonly string? _previous;

        private MachineActivationMarker(string? previous) => _previous = previous;

        public static MachineActivationMarker Force()
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath)!;
            var previous = key.GetValue(ValueName) as string;
            key.SetValue(ValueName, "REGRESSION-ISOLATION", RegistryValueKind.String);
            return new MachineActivationMarker(previous);
        }

        public void Dispose()
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true);
            if (key is null) return;
            if (_previous is null) key.DeleteValue(ValueName, throwOnMissingValue: false);
            else key.SetValue(ValueName, _previous, RegistryValueKind.String);
        }
    }
}
