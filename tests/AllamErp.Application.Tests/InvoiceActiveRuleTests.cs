using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// قاعدة الفاتورة النشطة: أي قراءة للفواتير لازم تستثني الملغية.
/// اختبار سلوكي على الأرقام + حارس آلي على السورس بيمنع أي استعلام جديد ينسى القاعدة.
/// </summary>
public sealed class InvoiceActiveRuleTests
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

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options,
            new PermissionEnforcer(new AllowAllUser()));

    [Fact]
    public async Task ActiveInvoices_excludes_cancelled_invoices_from_totals()
    {
        await using var db = Context(nameof(ActiveInvoices_excludes_cancelled_invoices_from_totals));

        db.Invoices.Add(new Invoice { InvoiceNumber = "INV-1", CustomerId = 1, InvoiceDate = new DateOnly(2026, 12, 1), Subtotal = 1000m, Total = 1140m, VatAmount = 140m, Status = InvoiceStatus.Issued });
        db.Invoices.Add(new Invoice { InvoiceNumber = "INV-2", CustomerId = 1, InvoiceDate = new DateOnly(2026, 12, 2), Subtotal = 500m, Total = 570m, VatAmount = 70m, Status = InvoiceStatus.Cancelled });
        await db.SaveChangesAsync();

        (await db.Invoices.CountAsync()).Should().Be(2, "الاتنين موجودين في القاعدة");
        (await db.Invoices.ActiveInvoices().CountAsync()).Should().Be(1);
        (await db.Invoices.ActiveInvoices().SumAsync(i => i.Subtotal)).Should().Be(1000m,
            "الفاتورة الملغية كانت بتزود المبيعات بـ٥٠٠ والضريبة بـ٧٠");
        (await db.Invoices.ActiveInvoices().SumAsync(i => i.VatAmount)).Should().Be(140m);
    }

    [Fact]
    public void No_invoice_query_includes_cancelled_invoices_silently()
    {
        var root = FindRepositoryRoot();
        var services = Path.Combine(root, "src", "AllamErp.Application");

        // ملفات بتقرا الفواتير عن قصد من غير استثناء الإلغاء، وكل واحد ليه سبب.
        var allowed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DataIntegrityService.cs"] = "فحص تكامل: لازم يشوف كل الفواتير عشان يلاقي المشاكل",
            ["DataIntegrityService.FullAudit.cs"] = "فحص التكامل الشامل: لازم يشوف كل الفواتير عشان يعدّ الحالات",
            ["DepartmentCostCenterBackfillService.cs"] = "ترحيل تاريخي لمراكز التكلفة",
            ["InvoiceEditService.cs"] = "بيعدّل فاتورة بعينها بالمعرّف",
            ["NumberGapService.cs"] = "فجوات أرقام المستندات: التاريخ كامل",
            ["PartiesQueryService.cs"] = "آخر رقم فاتورة للعميل: التاريخ شامل الملغي",
            ["PartiesQueryService.Duplicates.cs"] = "كشف المكررين: بيقارن كل المستندات",
            ["VoucherService.cs"] = "ترحيل سند مرتبط بفاتورة بعينها"
        };

        var offenders = Directory
            .GetFiles(services, "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("_db.Invoices", StringComparison.Ordinal))
            .Where(file =>
            {
                var text = File.ReadAllText(file);
                if (text.Contains(".ActiveInvoices()", StringComparison.Ordinal)) return false;
                if (text.Contains("InvoiceStatus.Cancelled", StringComparison.Ordinal)) return false;
                if (text.Contains("\"cancelled\"", StringComparison.Ordinal)) return false;
                return !allowed.ContainsKey(Path.GetFileName(file));
            })
            .Select(Path.GetFileName)
            .OrderBy(name => name)
            .ToList();

        offenders.Should().BeEmpty(
            "أي استعلام على الفواتير من غير .ActiveInvoices() (أو استثناء صريح أو سبب في الـallowlist) " +
            "بيرجّع فواتير ملغية في الأرقام");
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Application")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
