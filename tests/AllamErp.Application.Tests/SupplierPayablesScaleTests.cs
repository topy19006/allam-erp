using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// مستحق المورد بيتحسب من ضرب عمودين عشريين. على SQLite كل عمود عشري متخزّن INTEGER ×10^4،
/// فالضرب **جوه SQL** بيطلع ×10٬000 (محوّل القيمة بيتخطى في القراءة الخام)، والجمع في الذاكرة
/// بيطلع صح. ده اللي خلّى الرئيسية تعرض مستحق ٩٫٣ مليار جنب مخزون ٩٣٠ ألف.
///
/// الاختبار بيقفل الحاجتين مع بعض: الفخ نفسه (عشان لو رجع حد يكتب الضرب في SQL يفشل)،
/// والرقم اللي الشاشة بتقراه.
/// </summary>
public sealed class SupplierPayablesScaleTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-payables-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    public SupplierPayablesScaleTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_databasePath}");
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        try { File.Delete(_databasePath); } catch { /* ملف مؤقت */ }
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today { get; } = new(2026, 6, 15);
    }

    [Fact]
    public async Task Receipt_worth_one_thousand_shows_as_one_thousand_in_payables()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var supplier = new Supplier { Code = "SUP-1000", Name = "مورد الألف" };
        var item = new Item
        {
            Sku = "RM-1000", Name = "خامة الألف", AvgCost = 500m,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        db.Suppliers.Add(supplier);
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var receipt = new GoodsReceipt
        {
            ReceiptNumber = "GR-1000", SupplierId = supplier.Id, ReceiptDate = new DateOnly(2026, 6, 10),
            Status = "received", CreatedAt = DateTime.UtcNow
        };
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync();
        db.GoodsReceiptLines.Add(new GoodsReceiptLine
        {
            ReceiptId = receipt.Id, ItemId = item.Id,
            ReceivedQty = 2m, AcceptedQty = 2m, UnitPrice = 500m
        });
        await db.SaveChangesAsync();

        // ١) الفخ على مستويين: القراءة الخام (ADO.NET) بترجع ×10^8 لأن العمودين الاتنين متخزّنين
        //    ×10^4، وEF بيعمل قسمة واحدة عند القراءة فيفضل ×10^4 — وده بالظبط الرقم اللي وصل الشاشة
        //    (٩٫٣ مليار بدل ٩٣٠ ألف). الاختبار بيثبّت الاتنين عشان لو رجع حد يكتب الضرب في SQL يفشل هنا.
        using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "SELECT COALESCE(SUM(AcceptedQty * UnitPrice), 0) FROM GoodsReceiptLines";
            var raw = Convert.ToDecimal(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            raw.Should().Be(100_000_000_000m,
                "ضرب عمودين عشريين في التخزين الخام بيطلع ×10^8 (كل عمود متخزّن ×10^4)");
        }

        var throughEf = await db.GoodsReceiptLines.SumAsync(l => (decimal?)(l.AcceptedQty * l.UnitPrice)) ?? 0m;
        throughEf.Should().Be(10_000_000m,
            "EF بيقسم مرة واحدة عند القراءة، فالضرب اللي في SQL بيفضل ×10٬000 — ده الرقم اللي بيوصل للشاشة");

        // ٢) طريقة السيدر بعد الإصلاح: السطور للذاكرة والجمع في C#.
        var lines = await db.GoodsReceiptLines
            .Select(l => new { l.AcceptedQty, l.UnitPrice }).ToListAsync();
        var balance = lines.Sum(l => l.AcceptedQty * l.UnitPrice);
        balance.Should().Be(1000m);

        supplier.Balance = balance;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // ٣) الرقم اللي الشاشات بتقراه: المورد مالوش فواتير، فالمستحق بيجي من رصيده المخزّن.
        var ledger = await SupplierPayablesLedger.ComputeAsync(db);
        ledger.FromStoredBalances.Should().BeTrue("المورد مالوش فاتورة مسجّلة، فالرقم من الرصيد المخزّن");
        ledger.Total.Should().Be(1000m);

        var insights = new ReportsInsightsService(db, new FixedClock());
        var payables = await insights.PayablesAsync();
        payables.Should().Be(1000m, "مستحق الموردين على الرئيسية = ١٬٠٠٠٫٠٠ مش ١٠٬٠٠٠٬٠٠٠");

        // ٤) ونفس الـ١٬٠٠٠ لازم يبانوا كتدفق خارج في التوقع. الرصيد اللي مالوش فاتورة
        //    مالوش شروط سداد ولا تاريخ استحقاق، فهو مستحق حالًا — لو اختفي من التوقع
        //    يبقى عندنا رقمين لنفس الاسم: الرئيسية تقول ١٬٠٠٠ والتوقع يقول صفر.
        var forecast = await insights.CashForecastAsync();
        forecast.TotalOut.Should().Be(1000m,
            "المستحق اللي مالوش فاتورة بيدخل أول أسبوع — مش يتوزّع على شروط سداد مش موجودة");
        forecast.Weeks[0].Notes.Should().Contain(n => n.Contains("بدون فاتورة", StringComparison.Ordinal));
    }
}
