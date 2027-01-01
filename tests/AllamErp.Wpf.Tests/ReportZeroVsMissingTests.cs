using System.Data;
using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.ViewModels.Insights;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// «مفيش» مش «صفر» على الشاشة: مورد متأخر ٢١ يوم لازم يظهر متأخر (١–٣٠) ويعدّي في كارت
/// «منه متأخر»؛ وتقرير مالي بإيراد صفر لازم يعرض الهامش «—» مش ٠٫٠٪.
/// </summary>
public sealed class ReportZeroVsMissingTests
{
    [Fact]
    public void مورد_متأخر_٢١_يوم_بيعدي_في_كارت_منه_متأخر()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var today = scope.ServiceProvider.GetRequiredService<IClock>().Today;

            var supplier = new Supplier { Code = "SUP-AGE-1", Name = "مورد متأخر 21 يوم", Balance = 7_320m };
            db.Suppliers.Add(supplier);
            db.SaveChanges();
            db.SupplierBills.Add(new SupplierBill
            {
                BillNumber = "SB-AGE-1", SupplierId = supplier.Id, BillDate = today.AddDays(-51),
                DueDate = today.AddDays(-21), Subtotal = 7_320m, Total = 7_320m, BaseTotal = 7_320m,
                Status = "open"
            });
            db.SaveChanges();

            var vm = scope.ServiceProvider.GetRequiredService<ReportSupplierAgingViewModel>();
            var load = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, load);
            load.GetAwaiter().GetResult();

            var row = vm.Table!.Table.Rows.Cast<DataRow>()
                .Single(r => (string)r["المورد"] == "مورد متأخر 21 يوم");

            // ٢١ يوم فاتوا من الاستحقاق = خانة ١–٣٠، مش «مستحق قريب».
            row["متأخر 1–30"].Should().Be("7,320.00");
            row["متأخر 31–90"].Should().Be("0.00");
            row["الإجمالي"].Should().Be("7,320.00");

            // والكارت لازم يشوفها — قبل الإصلاح كان «0.00» لأن المتأخر كان بيتحسب من ٣١ يوم وفوق بس.
            vm.Cards.Single(c => c.Title == "منه متأخر").Value.Should().Be("7,320.00");
        });
    }

    [Fact]
    public void تقرير_مالي_بإيراد_صفر_هامشه_شرطة_مش_صفر()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(null);

            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<FinancialReportViewModel>();

            var load = vm.LoadAsync();
            UiTestThread.PumpUntil(dispatcher, load);
            load.GetAwaiter().GetResult();

            vm.Margin.Should().Be("—", "مقام صفر = نسبة مستحيلة، و«0.0٪» بتقرأ كأن الشغل بيخسر");
        });
    }
}
