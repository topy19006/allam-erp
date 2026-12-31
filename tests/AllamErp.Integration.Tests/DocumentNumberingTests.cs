using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// ترقيم المستندات. بيانات العرض بتاخد أرقامها من نفس المولّد اللي المنتج بيستخدمه،
/// فمفيش أرقام مدفونة في البذر. الاختبار ده بيثبت إن الرقم اللي بعد البذر هو اللي بعده
/// فعلًا — مش رقم مدفون بيتكرر مع أول فاتورة حقيقية.
/// </summary>
public sealed class DocumentNumberingTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-numbers-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public DocumentNumberingTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "محمد علام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    private IDocumentSequenceService Numbers => _scope.ServiceProvider.GetRequiredService<IDocumentSequenceService>();

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    /// <summary>
    /// البذر بيعمل ١٢ فاتورة عرض + ٣ فواتير من مسار البيع = ١٥ رقم بياخدهم من المولّد.
    /// أول فاتورة حقيقية بعدهم لازم تبقى 0016.
    /// </summary>
    [Fact]
    public async Task The_invoice_after_a_fifteen_invoice_seed_is_0016()
    {
        // القاعدة لازم تكون موجودة قبل أي ترقيم: DocSequences جدول جوه المخطط.
        await Db.Database.EnsureCreatedAsync();

        var seeded = new List<string>();
        for (var i = 0; i < 15; i++) seeded.Add(await Numbers.NextAsync(DocumentNumber.Invoice, 2026));

        seeded.Should().OnlyHaveUniqueItems();
        seeded[0].Should().Be("INV-2026-0001");
        seeded[^1].Should().Be("INV-2026-0015");

        (await Numbers.NextAsync(DocumentNumber.Invoice, 2026)).Should().Be("INV-2026-0016");
    }

    /// <summary>كل رقم بيتصدر مرة واحدة، وسنة جديدة بتبدأ من 0001 تاني.</summary>
    [Fact]
    public async Task Numbers_are_unique_and_yearly()
    {
        await Db.Database.EnsureCreatedAsync();

        var all = new List<string>();
        for (var i = 0; i < 40; i++) all.Add(await Numbers.NextAsync(DocumentNumber.Invoice, 2026));

        all.Should().OnlyHaveUniqueItems();
        all.Should().OnlyContain(n => n.StartsWith("INV-2026-"));

        var nextYear = await Numbers.NextAsync(DocumentNumber.Invoice, 2027);
        nextYear.Should().Be("INV-2027-0001");
        all.Should().NotContain(nextYear);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch { /* ملف مؤقت */ }
    }
}
