using AllamErp.Application.Abstractions;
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
/// بند ٦٧: الحذف النهائي بيمشي على اللي الموديل بيقوله.
/// الولد المملوك (Cascade) بيتشال مع الأب — سطر توريد المورد، وبنود تكلفة أمر الطباعة.
/// واللي مش مملوك (Restrict) القاعدة بترفضه، والرفض بيتحوّل لرسالة عربية
/// بدل «FOREIGN KEY constraint failed» اللي كان بيطلع بانر «حدث خطأ غير متوقع».
/// </summary>
public sealed class HardDeleteOwnedChildrenTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-harddelete-owned-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly HardDeleteService _service;

    public HardDeleteOwnedChildrenTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_path}")
            // نفس اللي التطبيق بيعمله على SQLite: من غير foreign_keys=ON القاعدة مش بتفرض
            // القيود أصلاً، وكل التستات دي هتعدي وهي مش بتقيس حاجة.
            .AddInterceptors(new SqlitePragmaInterceptor())
            .Options);
        _db.Database.EnsureCreated();
        _service = new HardDeleteService(_db, new DeleteUser(), new NullAudit());
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_path); } catch (IOException) { }
    }

    [Fact]
    public async Task Supplier_with_a_supply_line_and_no_purchase_orders_is_deleted_with_its_line()
    {
        var item = new Item { Sku = "IT-OWN-1", Name = "ورق طباعة" };
        var supplier = new Supplier { Code = "S-OWN-1", Name = "مورد بسطر توريد" };
        _db.Items.Add(item);
        _db.Suppliers.Add(supplier);
        await _db.SaveChangesAsync();

        _db.SupplierItems.Add(new SupplierItem { SupplierId = supplier.Id, ItemId = item.Id });
        await _db.SaveChangesAsync();

        var result = await _service.DeleteAsync("Supplier", supplier.Id, "S-OWN-1", "اتسجل بالغلط");

        result.IsSuccess.Should().BeTrue();
        (await _db.SupplierItems.IgnoreQueryFilters().CountAsync(s => s.SupplierId == supplier.Id))
            .Should().Be(0, "سطر التوريد مملوك للمورد — بيتشال معاه");
        (await _db.Suppliers.IgnoreQueryFilters().AnyAsync(s => s.Id == supplier.Id))
            .Should().BeFalse();
    }

    [Fact]
    public async Task Printing_job_with_a_cost_line_and_no_payments_is_deleted_with_its_cost_lines()
    {
        var customer = new Customer { Code = "C-OWN-1", Name = "عميل أمر طباعة" };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-OWN-1",
            CustomerId = customer.Id,
            QtyRequired = 100,
            QtyPrinted = 0,
            SalePricePerPiece = 5m,
            CreatedAt = DateTime.UtcNow
        };
        _db.PrintingJobs.Add(job);
        await _db.SaveChangesAsync();

        _db.PrintingCostLines.Add(new PrintingCostLine { JobId = job.Id, Category = "حبر", Amount = 200m });
        await _db.SaveChangesAsync();

        var result = await _service.DeleteAsync("PrintingJob", job.Id, "PJ-OWN-1", "اتسجل بالغلط");

        result.IsSuccess.Should().BeTrue();
        (await _db.PrintingCostLines.CountAsync(l => l.JobId == job.Id))
            .Should().Be(0, "ورقة التكلفة مملوكة للأمر — بتتشال معاه");
        (await _db.PrintingJobs.IgnoreQueryFilters().AnyAsync(j => j.Id == job.Id))
            .Should().BeFalse();
    }

    [Fact]
    public async Task Deleting_a_parent_that_still_has_a_restrict_child_fails_with_an_arabic_message()
    {
        // الأب والابن هنا على علاقة Restrict حقيقية في الموديل: IntegrityCheckIssue.RunId
        // معرّفة OnDelete(Restrict) في AppDbContextModelSnapshot، فالقاعدة بترفض حذف الفحص
        // وهو لسه عليه مشاكل. (اخترت الجدولين دول لأنهم بلا قيود نطاق وبلا RowVersion،
        // فالتست بيقيس ترجمة رفض القاعدة بس، مش حاجة تانية.)
        var run = new IntegrityCheckRun { At = new DateTime(2026, 3, 16, 10, 0, 0, DateTimeKind.Utc) };
        _db.IntegrityCheckRuns.Add(run);
        await _db.SaveChangesAsync();

        _db.IntegrityCheckIssues.Add(new IntegrityCheckIssue
        {
            RunId = run.Id,
            Code = "OWN-1",
            Severity = "warn",
            Title = "مشكلة معلّقة على الفحص"
        });
        await _db.SaveChangesAsync();

        // الابن لازم يكون **غير متتبَّع** وقت مسح الأب: لو EF شايفه في الـChangeTracker وهو
        // علاقة required، بيرفض هو نفسه يفصلهم بـInvalidOperationException قبل ما القاعدة تشوف
        // الحذف أصلًا — وساعتها التست بيقيس حاجة تانية خالص. بنفصله عشان الرفض ييجي من القاعدة.
        _db.ChangeTracker.Clear();

        // الشرط المسبق: القيود لازم تكون مفروضة فعلًا. لو الـPRAGMA ماشتغلتش، الحذف بينجح
        // بصمت والتست بيبان «نجح» وهو مش بيقيس حاجة — فبنقيس الشرط قبل اللي بنقيسه.
        _db.Database.OpenConnection();
        using (var pragma = _db.Database.GetDbConnection().CreateCommand())
        {
            pragma.CommandText = "PRAGMA foreign_keys;";
            Convert.ToInt32(pragma.ExecuteScalar())
                .Should().Be(1, "foreign_keys لازم تكون ON، وإلا القاعدة مش بتفرض القيود خالص");
        }

        // الخدمة بتمنع الحذف قبل ما توصل للقاعدة، فبنجرب المسار اللي بيمسك رفض القاعدة نفسه:
        // مسح الأب مباشرة والـSaveChanges هي اللي بترفض.
        // كيان جديد بالـId بس — بلا navigations. لو مسحنا الكيان الأصلي، الـRemove بيمشي على
        // جراف الذاكرة (الابن لسه في run.Issues من الـfixup) ويرجع يفصل علاقة required من جوه EF
        // قبل ما القاعدة تشوف الحذف أصلًا. الـstub بيمشي عليه هو لوحده، فالرفض ييجي من القاعدة.
        _db.IntegrityCheckRuns.Remove(new IntegrityCheckRun { Id = run.Id });
        var act = async () => await _db.SaveChangesAsync();

        var thrown = await act.Should().ThrowAsync<DomainException>();
        thrown.Which.Message.Should().Contain("مينفعش يتحذف نهائي");
        thrown.Which.Message.Should().NotContain("FOREIGN KEY",
            "الرسالة الإنجليزي الخام هي اللي كانت بتطلع بانر «حدث خطأ غير متوقع»");
    }

    private sealed class DeleteUser : ICurrentUser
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

    private sealed class NullAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null)
        {
        }
    }
}
