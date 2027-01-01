using System;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// كشف حساب المورد لازم يمشي على نفس أساس المحاسبة: الالتزام بيتولد عند **الاستلام**
/// (InventoryService: supplier.Balance += قيمة الاستلام)، والفاتورة بتسجّل **فرق السعر بس**.
/// قبل كده الكشف كان بيحسب الأعمار من الفواتير وحدها، فاستلام بلا فاتورة كان بيدخل
/// الرصيد ويطلع من الأعمار: نفس السطر يقول ١٢٬٦٥٠ وصفر.
/// </summary>
public sealed class SupplierStatementAgingTests
{
    private sealed class AllowAllUser : ICurrentUser
    {
        public int? UserId => 1;
        public string? UserName => "tester";
        public string? FullName => "مستخدم اختبار";
        public string? RoleName => "مدير";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today { get; } = new(2026, 6, 15);
    }

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options,
            new PermissionEnforcer(new AllowAllUser()));

    private static PurchasesQueryService Service(AppDbContext db) => new(db, new FixedClock());

    private static async Task<Supplier> NewSupplierAsync(AppDbContext db, string code)
    {
        var supplier = new Supplier { Code = code, Name = "مورد " + code, Balance = 0m };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        return supplier;
    }

    /// <summary>استلام خامات بقيمته — نفس اللي بيزوّد رصيد المورد في InventoryService.</summary>
    private static async Task ReceiveAsync(AppDbContext db, Supplier supplier, string number, DateOnly date, decimal value)
    {
        var item = await db.Items.FirstOrDefaultAsync(i => i.Sku == "RM-T");
        if (item is null)
        {
            item = new Item { Sku = "RM-T", Name = "خامة اختبار", BaseUnit = "كجم" };
            db.Items.Add(item);
            await db.SaveChangesAsync();
        }

        var receipt = new GoodsReceipt
        {
            ReceiptNumber = number, SupplierId = supplier.Id, ReceiptDate = date, Status = "posted",
            CreatedAt = date.ToDateTime(TimeOnly.MinValue)
        };
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync();
        db.GoodsReceiptLines.Add(new GoodsReceiptLine
        {
            ReceiptId = receipt.Id, ItemId = item.Id, ReceivedQty = 1m, AcceptedQty = 1m,
            UnitPrice = value, AllocatedLandedCost = 0m
        });
        supplier.Balance = supplier.Balance + value;
        await db.SaveChangesAsync();
    }

    /// <summary>فاتورة مورد: قيدها بيحمل فرق السعر، والرصيد بيزوّد بالفرق بس — زي InventoryService.</summary>
    private static async Task BillAsync(AppDbContext db, Supplier supplier, string number, DateOnly date,
        decimal total, decimal variance)
    {
        JournalEntry? entry = null;
        if (variance != 0m)
        {
            entry = new JournalEntry
            {
                EntryNumber = "JE-" + number, EntryDate = date, FiscalYear = date.Year, IsPosted = true,
                CreatedAt = date.ToDateTime(TimeOnly.MinValue)
            };
            db.JournalEntries.Add(entry);
            await db.SaveChangesAsync();
            db.JournalLines.Add(new JournalLine
            {
                JournalEntryId = entry.Id, AccountId = 1,
                Debit = variance > 0m ? variance : 0m,
                Credit = variance < 0m ? -variance : 0m
            });
        }

        db.SupplierBills.Add(new SupplierBill
        {
            BillNumber = number, SupplierId = supplier.Id, BillDate = date, Total = total, PaidAmount = 0m,
            Status = "open", JournalEntryId = entry?.Id
        });
        supplier.Balance = supplier.Balance + variance;
        await db.SaveChangesAsync();
    }

    private static void AssertStatementMatchesBalance(SupplierStatement statement)
    {
        var fromRows = RoundingPolicy.Money(
            statement.Rows.Sum(r => r.Credit - r.Debit));
        fromRows.Should().Be(statement.Balance, "مجموع سطور الكشف لازم يساوي رصيد المورد");
        statement.Aging.Total.Should().Be(statement.Balance,
            "الأعمار لازم تساوي الرصيد المعروض على نفس السطر");
        (statement.Aging.Current + statement.Aging.Days30 + statement.Aging.Days60 +
         statement.Aging.Days90Plus).Should().Be(statement.Aging.Total);
    }

    [Fact]
    public async Task Case1_receipt_and_matching_bill_agree_without_double_counting()
    {
        await using var db = Context(nameof(Case1_receipt_and_matching_bill_agree_without_double_counting));
        var supplier = await NewSupplierAsync(db, "S-1");
        await ReceiveAsync(db, supplier, "GR-1", new DateOnly(2026, 6, 10), 10000m);
        await BillAsync(db, supplier, "SB-1", new DateOnly(2026, 6, 11), 10000m, 0m);

        var statement = await Service(db).SupplierStatementAsync(supplier.Id);

        statement.Balance.Should().Be(10000m);
        AssertStatementMatchesBalance(statement);
    }

    [Fact]
    public async Task Case2_price_difference_above_the_receipt_is_added_once()
    {
        await using var db = Context(nameof(Case2_price_difference_above_the_receipt_is_added_once));
        var supplier = await NewSupplierAsync(db, "S-2");
        await ReceiveAsync(db, supplier, "GR-2", new DateOnly(2026, 6, 10), 10000m);
        await BillAsync(db, supplier, "SB-2", new DateOnly(2026, 6, 11), 11000m, 1000m);

        var statement = await Service(db).SupplierStatementAsync(supplier.Id);

        statement.Balance.Should().Be(11000m);
        AssertStatementMatchesBalance(statement);
    }

    [Fact]
    public async Task Case3_price_difference_below_the_receipt_reduces_the_balance()
    {
        await using var db = Context(nameof(Case3_price_difference_below_the_receipt_reduces_the_balance));
        var supplier = await NewSupplierAsync(db, "S-3");
        await ReceiveAsync(db, supplier, "GR-3", new DateOnly(2026, 6, 10), 10000m);
        await BillAsync(db, supplier, "SB-3", new DateOnly(2026, 6, 11), 9000m, -1000m);

        var statement = await Service(db).SupplierStatementAsync(supplier.Id);

        statement.Balance.Should().Be(9000m);
        AssertStatementMatchesBalance(statement);
    }

    [Fact]
    public async Task Case4_receipt_without_a_bill_shows_in_the_statement_and_the_aging()
    {
        await using var db = Context(nameof(Case4_receipt_without_a_bill_shows_in_the_statement_and_the_aging));
        var supplier = await NewSupplierAsync(db, "S-4");
        await ReceiveAsync(db, supplier, "GR-4", new DateOnly(2026, 6, 12), 12650m);

        var statement = await Service(db).SupplierStatementAsync(supplier.Id);

        statement.Balance.Should().Be(12650m);
        statement.Rows.Should().Contain(r => r.Type == "استلام خامات",
            "الاستلام لازم يبقى سطر ظاهر — مش رقم في الرصيد من غير مصدر");
        // الاستلام عمره ٣ أيام → خانة ١–٣٠ يوم، مش «حالي».
        statement.Aging.Days30.Should().Be(12650m);
        AssertStatementMatchesBalance(statement);
    }

    [Fact]
    public async Task A_payment_closes_the_oldest_receipt_first()
    {
        await using var db = Context(nameof(A_payment_closes_the_oldest_receipt_first));
        var supplier = await NewSupplierAsync(db, "S-5");
        await ReceiveAsync(db, supplier, "GR-5", new DateOnly(2026, 5, 1), 4000m);
        await ReceiveAsync(db, supplier, "GR-6", new DateOnly(2026, 6, 12), 6000m);
        db.Vouchers.Add(new Voucher
        {
            VoucherNumber = "PV-1", VoucherType = "payment", PartyType = "supplier", PartyId = supplier.Id,
            VoucherDate = new DateOnly(2026, 6, 13), Amount = 4000m
        });
        supplier.Balance = supplier.Balance - 4000m; // السداد بيقلّل الرصيد زي ما بيعمل في VoucherService
        await db.SaveChangesAsync();

        var statement = await Service(db).SupplierStatementAsync(supplier.Id);

        statement.Aging.Days30.Should().Be(6000m, "السداد قفل الاستلام القديم (٤٬٠٠٠)، والباقي هو الأحدث (٦٬٠٠٠)");
        statement.Aging.Current.Should().Be(0m);
        statement.Aging.Days60.Should().Be(0m);
    }
}
