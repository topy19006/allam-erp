using System.IO;
using System.Windows.Data;
using System.Windows.Threading;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// أمر قسم الخياطة: زرار «أمر قسم جديد» بيفتح الفورم وبيحفظ الأمر.
/// الفورم بيملا ObservableCollections متربطة بـCollectionView على ثريد الواجهة،
/// فكل الأوامر بتمشي على ثريد الـDispatcher بسياق تنفيذ مربوط بيه (UiThread) — قبل كده
/// الـcontinuation كان بيروح على ثريد من الـpool ويرمي
/// «This type of CollectionView does not support changes to its SourceCollection from a thread
/// different from the Dispatcher thread»، فالشاشة ما كانتش بتتفتح.
/// </summary>
public sealed class SewingOrderFormTests
{
    /// <summary>
    /// دليل مباشر إن فتح الفورم نفسه مش بيعمل deadlock: بيتنادى من ثريد pool من غير أي
    /// Dispatcher خالص، ولازم يخلص في ثواني (مش يستنى دقيقة).
    /// </summary>
    [Fact]
    public async Task OpenNewAsync_CompletesWithoutAnyDispatcher()
    {
        using var host = new ScreenHost();
        using (var seedScope = host.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            seedDb.Customers.Add(new Customer { Code = "SEW-T2", Name = "مصنع الشروق للملابس" });
            seedDb.SaveChanges();
        }

        using var scope = host.CreateScope();
        var vm = scope.ServiceProvider.GetRequiredService<SewingOrderFormViewModel>();

        var open = vm.OpenNewAsync();
        var finished = await Task.WhenAny(open, Task.Delay(TimeSpan.FromSeconds(20)));

        finished.Should().BeSameAs(open, "فتح أمر خياطة جديد مايعلّقش حتى من غير Dispatcher");
        await open;
        vm.IsOpen.Should().BeTrue();
        vm.Customers.Should().NotBeEmpty();
    }

    [Fact]
    public void OpenNew_ThenSave_PersistsTheOrder()
    {
        using var host = new ScreenHost();
        using var seedScope = host.CreateScope();
        var seedDb = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
        seedDb.Customers.Add(new Customer { Code = "SEW-T1", Name = "مصنع الشروق للملابس" });
        seedDb.SaveChanges();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            // نفس حالة المضيف اللي بينادي الأمر من بره لفة الـDispatcher: مفيش SynchronizationContext.
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<SewingOrderFormViewModel>();
            // الشاشة بتربط العملاء، فالـCollectionView بتتعمل على ثريد الواجهة — أي تعديل بعد كده
            // من ثريد تاني بيرمي.
            CollectionViewSource.GetDefaultView(vm.Customers);

            var open = vm.OpenNewAsync();
            UiTestThread.PumpUntil(dispatcher, open);
            open.GetAwaiter().GetResult();

            vm.IsOpen.Should().BeTrue();
            vm.Customers.Should().NotBeEmpty();
            vm.StageRows.Should().NotBeEmpty();
            vm.FormCustomer.Should().NotBeNull();

            var save = vm.SaveAsync();
            UiTestThread.PumpUntil(dispatcher, save);
            var saved = save.GetAwaiter().GetResult();

            saved.IsFailure.Should().BeFalse(saved.Error?.Message);
            saved.Value.Should().BeGreaterThan(0);
            vm.Message.Should().BeNullOrEmpty();

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var order = db.ProductionOrders.FirstOrDefault(o => o.Id == saved.Value);
            order.Should().NotBeNull();
            order!.Department.Should().Be(Departments.Sewing);
            order.OrderNumber.Should().NotBeNullOrEmpty();
        });
    }
}
