using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// بوابات الموافقة على الخصم: الموافقة صلاحية مدير مش اسم بيتكتب في خانة،
/// ورقم الموافقة بيتصرف مرة واحدة على فاتورة واحدة.
/// </summary>
public sealed class ApprovalGateTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-approval-gate-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ApprovalGateTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        SignInAs(settings: true);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    /// <summary>جلسة بصلاحيات كل الأقسام، و«تعديل الإعدادات» بمفتاح: المدير بس اللي بيعتمد.</summary>
    private void SignInAs(bool settings)
    {
        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        var modules = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string))
            .Select(f => (string)f.GetValue(null)!)
            .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true));

        if (!settings) modules.Remove(Modules.Settings);

        user.SignIn(new SessionUser
        {
            UserId = settings ? 1 : 2,
            UserName = settings ? "admin" : "cashier",
            FullName = settings ? "محمد علام" : "كاشير",
            RoleName = settings ? "مدير النظام" : "كاشير",
            CanViewCost = true, // الفرق الوحيد بين المدير والكاشير هنا هو «تعديل الإعدادات»
            Permissions = modules
        });
    }

    private async Task<int> CustomerAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var customer = new Customer { Code = "C-GATE", Name = "عميل بوابة الموافقة", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer.Id;
    }

    private static InvoiceRequest DiscountedInvoice(int customerId, DateOnly today) =>
        new(customerId, today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
            DiscountKind.Percent, 100m, 0m, null);

    [Fact]
    public async Task A_discount_approval_by_a_user_without_settings_permission_is_refused()
    {
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();
        var request = DiscountedInvoice(customerId, Today);

        // الخصم فوق حد الدور: الفاتورة بتترفض وتطلب موافقة.
        var first = await sales.CreateInvoiceAsync(request);
        first.IsFailure.Should().BeTrue();
        first.Error.Code.Should().Be("sales.discountLimit");

        // الكاشير بيحاول يعتمد بنفسه ويكتب اسم المدير في الخانة — ده اللي كان بيعدي قبل الإصلاح.
        SignInAs(settings: false);
        var refused = await sales.ApproveAsync("sales", "discount", nameof(Invoice), 0, 100m, null,
            "محمد علام", first.Error.Message);

        refused.IsFailure.Should().BeTrue("الاعتماد صلاحية مدير مش اسم بيتكتب في خانة");
        refused.Error.Code.Should().Be("approval.permission");

        // ومحاولة ترحيل الفاتورة من غير رقم موافقة تفضل مرفوضة.
        var stillRefused = await sales.CreateInvoiceAsync(request);
        stillRefused.IsFailure.Should().BeTrue();
        stillRefused.Error.Code.Should().Be("sales.discountLimit");
    }

    [Fact]
    public async Task A_discount_approval_capped_at_100_does_not_cover_a_5000_discount()
    {
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();

        // فاتورة ١٠٠٠٠ بخصم ٥٠٪ = خصم ٥٠٠٠ جنيه.
        var request = new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "توريد", 1m, 10000m, 0m, 0m) },
            DiscountKind.Percent, 50m, 0m, null);

        var first = await sales.CreateInvoiceAsync(request);
        first.Error.Code.Should().Be("sales.discountLimit");

        var approval = await sales.ApproveAsync("sales", "discount", nameof(Invoice), 0, 100m, null,
            "محمد علام", first.Error.Message);
        approval.IsSuccess.Should().BeTrue(approval.IsFailure ? approval.Error.Message : string.Empty);

        var refused = await sales.CreateInvoiceAsync(request with { DiscountApprovalId = approval.Value.Id });
        refused.IsFailure.Should().BeTrue("اعتماد ١٠٠ مش بيغطي خصم ٥٠٠٠");
        refused.Error.Code.Should().Be("sales.discountApprovalAmount");
    }

    [Fact]
    public async Task A_discount_approval_capped_at_100_covers_a_60_discount()
    {
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();

        // حد الدور على ١٪: خصم ٥٠ جنيه على فاتورة ١٠٠٠ (٥٪) محتاج اعتماد، وسقف الاعتماد ١٠٠.
        await Service<SettingsService>().SetAsync(SettingKeys.MinMarginPct, "1", default);

        var request = new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 0m) },
            DiscountKind.Amount, 50m, 0m, null);

        var first = await sales.CreateInvoiceAsync(request);
        first.Error.Code.Should().Be("sales.discountLimit");

        var approval = await sales.ApproveAsync("sales", "discount", nameof(Invoice), 0, 100m, null,
            "محمد علام", first.Error.Message);
        approval.IsSuccess.Should().BeTrue(approval.IsFailure ? approval.Error.Message : string.Empty);

        var invoice = await sales.CreateInvoiceAsync(request with { DiscountApprovalId = approval.Value.Id });
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
        invoice.Value.DiscountAmount.Should().Be(50m);
    }

    private async Task<int> ItemAsync(decimal salePrice, decimal avgCost)
    {
        var item = new Item
        {
            Sku = "I-GATE", Name = "قماش بوابة", SalePrice = salePrice, AvgCost = avgCost,
            CreatedAt = DateTime.UtcNow
        };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();
        return item.Id;
    }

    [Fact]
    public async Task A_credit_approval_for_one_customer_does_not_cover_another_customer()
    {
        var customerA = await CustomerAsync();
        var customerB = new Customer { Code = "C-GATE-B", Name = "عميل تاني", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customerB);
        await Db.SaveChangesAsync();

        var sales = Service<SalesService>();
        var requestB = new InvoiceRequest(customerB.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "توريد", 1m, 20000m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null);

        // العميل ب بحد ائتمان ١٠٠٠: الفاتورة بتترفض.
        var customer = await Db.Customers.SingleAsync(c => c.Id == customerB.Id);
        customer.CreditLimit = 1000m;
        await Db.SaveChangesAsync();

        var refused = await sales.CreateInvoiceAsync(requestB);
        refused.Error.Code.Should().Be("sales.creditLimit");

        // اعتماد مسجّل على العميل **أ** — مايعدّيش على العميل ب.
        var approvalForA = await sales.ApproveAsync("sales", "credit_limit", nameof(Customer), customerA,
            50000m, null, "محمد علام", "اعتماد للعميل أ");
        approvalForA.IsSuccess.Should().BeTrue(approvalForA.IsFailure ? approvalForA.Error.Message : string.Empty);

        var crossed = await sales.CreateInvoiceAsync(requestB with { CreditLimitApprovalId = approvalForA.Value.Id });
        crossed.IsFailure.Should().BeTrue("اعتماد عميل مايعدّيش على عميل تاني");
        crossed.Error.Code.Should().Be("sales.creditApproval");
    }

    [Fact]
    public async Task A_credit_limit_approval_of_1000_does_not_cover_a_50000_invoice()
    {
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();

        var customer = await Db.Customers.SingleAsync(c => c.Id == customerId);
        customer.CreditLimit = 1000m;
        await Db.SaveChangesAsync();

        var request = new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "توريد كبير", 1m, 50000m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null);

        var refused = await sales.CreateInvoiceAsync(request);
        refused.Error.Code.Should().Be("sales.creditLimit");

        var smallApproval = await sales.ApproveAsync("sales", "credit_limit", nameof(Customer), customerId,
            1000m, null, "محمد علام", "اعتماد ١٠٠٠");
        smallApproval.IsSuccess.Should().BeTrue(smallApproval.IsFailure ? smallApproval.Error.Message : string.Empty);

        var big = await sales.CreateInvoiceAsync(request with { CreditLimitApprovalId = smallApproval.Value.Id });
        big.IsFailure.Should().BeTrue("اعتماد ١٠٠٠ مش بيغطي فاتورة ٥٠٠٠٠");
        big.Error.Code.Should().Be("sales.creditApprovalAmount");
    }

    [Fact]
    public async Task A_credit_approval_is_compared_in_base_currency()
    {
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();

        var customer = await Db.Customers.SingleAsync(c => c.Id == customerId);
        customer.CreditLimit = 1000m;
        await Db.SaveChangesAsync();

        // فاتورة ٥٠٠٠ دولار بسعر ٥٠ = ٢٥٠٠٠٠ جنيه بالأساسي.
        var request = new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "توريد", 1m, 5000m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null, CurrencyCode: "USD", FxRate: 50m);

        var refused = await sales.CreateInvoiceAsync(request);
        refused.Error.Code.Should().Be("sales.creditLimit");

        // اعتماد ١٠٠٠٠٠ **جنيه** مايغطيش ٢٥٠٠٠٠ جنيه.
        var small = await sales.ApproveAsync("sales", "credit_limit", nameof(Customer), customerId,
            100000m, null, "محمد علام", "اعتماد ١٠٠ ألف");
        small.IsSuccess.Should().BeTrue(small.IsFailure ? small.Error.Message : string.Empty);

        var big = await sales.CreateInvoiceAsync(request with { CreditLimitApprovalId = small.Value.Id });
        big.IsFailure.Should().BeTrue("الاعتماد بيتقارن بالأساسي: ١٠٠٠٠٠ < ٢٥٠٠٠٠");
        big.Error.Code.Should().Be("sales.creditApprovalAmount");

        // اعتماد ٣٠٠٠٠٠ جنيه بيغطيها.
        var enough = await sales.ApproveAsync("sales", "credit_limit", nameof(Customer), customerId,
            300000m, null, "محمد علام", "اعتماد ٣٠٠ ألف");
        enough.IsSuccess.Should().BeTrue(enough.IsFailure ? enough.Error.Message : string.Empty);

        var ok = await sales.CreateInvoiceAsync(request with { CreditLimitApprovalId = enough.Value.Id });
        ok.IsSuccess.Should().BeTrue(ok.IsFailure ? ok.Error.Message : string.Empty);
    }

    [Fact]
    public async Task A_printing_settlement_with_a_discount_needs_a_manager_not_a_typed_name()
    {
        await CustomerAsync();
        var silk = Service<SilkScreenService>();

        SignInAs(settings: false);
        var refused = await silk.SettleAndCloseAsync(999, 0m, 500m, 0m, Today, "cash", null,
            "محمد علام", "خصم");
        refused.IsFailure.Should().BeTrue("الخصم على أمر طباعة صلاحية مدير مش اسم في خانة");
        refused.Error.Code.Should().Be("silk.discountApproval");

        // المدير بيعدي البوابة (وبعدها بيقول إن الأمر مش موجود — يعني الفحص اللي قبله عدّى).
        SignInAs(settings: true);
        var pastGate = await silk.SettleAndCloseAsync(999, 0m, 500m, 0m, Today, "cash", null,
            "محمد علام", "خصم");
        pastGate.Error.Code.Should().Be("silk.missing");
    }

    [Fact]
    public async Task Editing_a_printing_job_after_save_needs_a_manager_not_a_typed_name()
    {
        await CustomerAsync();
        var silk = Service<SilkScreenService>();
        // الطلب مش مستخدم في التست: البوابة بتتنفذ قبل أي قراءة للأمر، والفحص اللي بعده
        // بيرجع «الأمر مش موجود» — وده اللي بيثبت إن البوابة عدّت.
        SilkJobRequest request = null!;

        SignInAs(settings: false);
        var refused = await silk.UpdateWithApprovalAsync(999, request, "تعديل", "");
        refused.IsFailure.Should().BeTrue("تعديل أمر بعد الحفظ صلاحية مدير");
        refused.Error.Code.Should().Be("silk.approval");

        SignInAs(settings: true);
        var pastGate = await silk.UpdateWithApprovalAsync(999, request, "تعديل", "");
        pastGate.Error.Code.Should().Be("silk.missing");
    }

    [Fact]
    public async Task Selling_below_cost_is_refused_for_a_user_without_settings_permission_and_allowed_for_a_manager()
    {
        var customerId = await CustomerAsync();
        var itemId = await ItemAsync(salePrice: 500m, avgCost: 500m);
        var sales = Service<SalesService>();

        var request = new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, itemId, "قماش", 1m, 400m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null);

        // الكاشير: السعر تحت التكلفة مرفوض — التجاوز صلاحية مدير مش قرار شاشة.
        SignInAs(settings: false);
        var refused = await sales.CreateInvoiceAsync(request);
        refused.IsFailure.Should().BeTrue("السعر تحت التكلفة محتاج صلاحية مدير");
        refused.Error.Code.Should().Be("sales.belowCost");

        // المدير: بيبيع عادي (ورشة بمستخدم واحد ماتتعطّلش)، والحالة بتتسجل في التدقيق.
        SignInAs(settings: true);
        var allowed = await sales.CreateInvoiceAsync(request);
        allowed.IsSuccess.Should().BeTrue(allowed.IsFailure ? allowed.Error.Message : string.Empty);

        var audited = await Db.AuditLogs.AnyAsync(a => a.Action == "sales.belowCost" && a.EntityId == allowed.Value.Id.ToString());
        audited.Should().BeTrue("بيع تحت التكلفة لازم يتسجل باسم اللي عمله");
    }

    [Fact]
    public async Task A_credit_approval_for_1000_does_not_cover_a_50000_invoice()
    {
        var customerId = await CustomerAsync();

        // حد الاعتماد على ١٠٠٠: أي فاتورة فوقه لازم اعتماد مدير.
        await Service<SettingsService>().SetAsync(SettingKeys.InvoiceApprovalThreshold, "1000", default);

        // اعتماد مسجّل لمبلغ ١٠٠٠ بس (زي ما حد اعتمد فاتورة صغيرة).
        var small = new ApprovalRequest
        {
            ActionKey = SensitiveActions.InvoiceOverThreshold,
            EntityName = nameof(Invoice),
            EntityId = customerId.ToString(),
            PayloadJson = $"total=1000;customer={customerId}",
            Note = "اعتماد فاتورة ١٠٠٠",
            Status = "approved",
            RequestedByUserId = 1,
            RequestedAt = DateTime.UtcNow,
            DecidedByUserId = 1,
            DecidedAt = DateTime.UtcNow
        };
        Db.ApprovalRequests.Add(small);
        await Db.SaveChangesAsync();

        // فاتورة ٥٠٠٠٠ بنفس رقم الاعتماد: المبلغ مش مغطّى.
        var big = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "توريد كبير", 1m, 50000m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null, ApprovalRequestId: small.Id));

        big.IsFailure.Should().BeTrue("اعتماد ١٠٠٠ مش بيغطي فاتورة ٥٠٠٠٠");
        big.Error.Code.Should().Be("sales.approval.amount");
    }

    [Fact]
    public async Task An_approval_number_already_used_is_refused()
    {
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();
        var request = DiscountedInvoice(customerId, Today);

        var first = await sales.CreateInvoiceAsync(request);
        first.Error.Code.Should().Be("sales.discountLimit");

        // المدير بيعتمد فعلًا.
        SignInAs(settings: true);
        var approval = await sales.ApproveAsync("sales", "discount", nameof(Invoice), 0, 1000m, null,
            "محمد علام", first.Error.Message);
        approval.IsSuccess.Should().BeTrue(approval.IsFailure ? approval.Error.Message : string.Empty);

        var used = await sales.CreateInvoiceAsync(request with { DiscountApprovalId = approval.Value.Id });
        used.IsSuccess.Should().BeTrue(used.IsFailure ? used.Error.Message : string.Empty);

        // نفس رقم الموافقة على فاتورة تانية: مرفوض — الموافقة بتتصرف مرة واحدة.
        var second = await sales.CreateInvoiceAsync(request with { DiscountApprovalId = approval.Value.Id });
        second.IsFailure.Should().BeTrue("رقم الموافقة مستخدم في فاتورة تانية");
        second.Error.Code.Should().Be("sales.discountApprovalUsed");
    }
}
