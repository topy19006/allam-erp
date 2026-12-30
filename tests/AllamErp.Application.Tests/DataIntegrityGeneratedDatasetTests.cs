using AllamErp.Application.Services;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.ReportsBench;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// المولّد الصناعي (Dataset) لازم يطلع بيانات سليمة زي اللي البرنامج بيكتبها: ١٠ آلاف فاتورة
/// على حجم حقيقي، وفحص التكامل لازم يلاقي **صفر** حالات. أي حالة هنا معناها عيب في المولّد،
/// مش في المنتج — ولو المولّد بيولّد داتا غير متسقة، أي عرض للعميل بيتعمل بيها هيطلع أرقام غلط.
/// </summary>
public sealed class DataIntegrityGeneratedDatasetTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-generated-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    public DataIntegrityGeneratedDatasetTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_databasePath}");
        _provider = services.BuildServiceProvider();
    }

    [Fact]
    public async Task Generated_dataset_with_ten_thousand_invoices_has_zero_defects()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        // المولّد بيكتب على الاتصال الخام — لازم يكون مفتوح.
        db.Database.OpenConnection();

        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        db.ChangeTracker.Clear();

        // المعامل ٧ = ١٠٥٠٠ فاتورة (المولّد بيعمل ١٥٠٠ فاتورة لكل وحدة).
        var dataset = new Dataset(db, new SqlSeeder(db.Database.GetDbConnection()), BenchProfile.Of("7"));
        await dataset.SeedAsync();
        db.ChangeTracker.Clear();
        dataset.Customers.Should().BePositive();

        // تشخيص: القيمة الخام اللي في العمود مقابل اللي EF بيقراها — لو مختلفين المشكلة في التخزين مش في الفحص.
        string raw = "?", readBack = "?";
        using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "SELECT Total FROM Invoices WHERE Id = 1";
            raw = Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? "null";
        }
        var firstInvoice = await db.Invoices.AsNoTracking().OrderBy(i => i.Id)
            .Select(i => i.Total).FirstAsync();
        readBack = firstInvoice.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var report = await scope.ServiceProvider.GetRequiredService<DataIntegrityService>()
            .FullAuditAsync("generated");

        var offenders = report.Findings
            .Where(f => f.Count > 0)
            .Select(f => $"{f.Code}={f.Count} ({f.Impact:0.##} ج.م) أمثلة: {string.Join(" | ", f.Samples.Take(3))}")
            .ToList();
        offenders.Should().BeEmpty(
            $"المولّد الصناعي لازم يطلع بيانات متسقة — كل حالة هنا عيب في المولّد. " +
            $"تشخيص: خام في القاعدة = {raw} · EF بيقرا = {readBack}");
        report.TotalCases.Should().Be(0);
    }

    public void Dispose()
    {
        // ملف SQLite بيتقفل لما الـpool يتمسح — من غير كده الحذف بيفشل على ويندوز.
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_databasePath)) File.Delete(_databasePath);
        }
        catch (IOException)
        {
            // ملف مؤقت — لو اتقفل متأخر شوية مش مشكلة الاختبار.
        }
    }
}
