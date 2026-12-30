using System.Reflection;
using System.Text;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الاستيراد من CSV: ترميز عربي سليم، أرقام عربية-هندية وأرقام كبيرة، وصفوف غلط
/// بتترفض كلها مع تقرير بالصفوف — من غير ما يتسجل صف واحد.
/// </summary>
public sealed class CsvImportTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-csv-{Guid.NewGuid():N}");
    private readonly List<ServiceProvider> _providers = new();

    public CsvImportTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        foreach (var provider in _providers) provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private (IServiceScope Scope, AppDbContext Db) BuildApp(string name)
    {
        var path = Path.Combine(_folder, name + ".db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
        return (scope, db);
    }

    /// <summary>بيكتب ملف CSV بترميز UTF-8 مع BOM زي ما إكسل بيتوقع.</summary>
    private string WriteCsv(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        stream.Write(CsvCodec.Bom);
        var bytes = new UTF8Encoding(false).GetBytes(content);
        stream.Write(bytes);
        return path;
    }

    [Fact]
    public void Codec_round_trips_arabic_commas_and_quotes()
    {
        var text = "الكود,الاسم,ملاحظة\r\n" +
                   "A-1,\"قميص, قطن\",\"سطر أول\r\nسطر تاني\"\r\n" +
                   "A-2,\"قال \"\"تم\"\"\",\r\n";
        var rows = CsvCodec.Parse(text);

        rows.Should().HaveCount(3);
        rows[0].Should().Equal("الكود", "الاسم", "ملاحظة");
        rows[1][1].Should().Be("قميص, قطن");
        rows[1][2].Should().Contain("سطر تاني");
        rows[2][1].Should().Be("قال \"تم\"");
    }

    [Theory]
    [InlineData("١٢٣٤٫٥٠", 1234.50)]
    [InlineData("۱٬۲۳۴٫۵", 1234.5)]
    [InlineData("1,234.50", 1234.50)]
    [InlineData("1.234,50", 1234.5)]
    [InlineData("(500)", -500)]
    [InlineData("99999999999999", 99999999999999)]
    public void Numbers_from_cells_are_read_with_arabic_digits_and_separators(string text, decimal expected)
    {
        CsvCodec.TryParseDecimal(text, out var value).Should().BeTrue();
        value.Should().Be(expected);
    }

    [Fact]
    public async Task Arabic_csv_with_arabic_digits_imports_items_with_the_right_values()
    {
        var (scope, db) = BuildApp("csv-ok");
        var path = WriteCsv("items.csv",
            "SKU,Name,Unit,SalePrice,MinQty,AvgCost\r\n" +
            "SKU-ع-1,قميص قطني,متر,١٢٣٤٫٥٠,١٠,99999999999999\r\n");

        var import = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        var preview = await import.PreviewAsync(ExcelImportService.KindItems, path);
        preview.IsSuccess.Should().BeTrue(preview.IsFailure ? preview.Error.Message : string.Empty);
        preview.Value.Errors.Should().BeEmpty();
        preview.Value.Rows.Should().Be(1);

        var commit = await import.CommitAsync(ExcelImportService.KindItems, path);
        commit.IsSuccess.Should().BeTrue(commit.IsFailure ? commit.Error.Message : string.Empty);
        commit.Value.Should().Be(1);

        var item = await db.Items.SingleAsync(i => i.Sku == "SKU-ع-1");
        item.Name.Should().Be("قميص قطني");
        item.SalePrice.Should().Be(1234.50m);
        item.MinQty.Should().Be(10m);
        item.AvgCost.Should().Be(99999999999999m, "الأرقام الكبيرة بتتقرأ decimal مش double");
    }

    [Fact]
    public async Task Bad_rows_are_all_reported_in_a_csv_report_and_nothing_is_saved()
    {
        var (scope, db) = BuildApp("csv-bad");
        var path = WriteCsv("customers.csv",
            "Code,Name,Phone,Address,OpeningBalance,PaymentTermsDays,TaxRegNo\r\n" +
            "C-1,عميل سليم,,طنطا,١٠٠٫٢٥,30,\r\n" +
            ",بدون كود,,,0,0,\r\n" +
            "C-3,,,‏,abc,0,\r\n" +
            "C-1,مكرر,,,0,0,\r\n");

        var import = scope.ServiceProvider.GetRequiredService<ExcelImportService>();
        var preview = await import.PreviewAsync(ExcelImportService.KindCustomers, path);
        preview.IsSuccess.Should().BeTrue(preview.IsFailure ? preview.Error.Message : string.Empty);

        // كل صف غلط بيتقال لوحده: بدون كود، بدون اسم، رصيد مش رقم، وكود مكرر.
        preview.Value.Errors.Should().Contain(e => e.Row == 3 && e.Message.Contains("الكود"));
        preview.Value.Errors.Should().Contain(e => e.Row == 4 && e.Message.Contains("الاسم"));
        preview.Value.Errors.Should().Contain(e => e.Row == 4 && e.Message.Contains("الرصيد"));
        preview.Value.Errors.Should().Contain(e => e.Row == 5 && e.Message.Contains("مكرر"));

        var report = Path.Combine(_folder, "customers-errors.csv");
        File.Exists(report).Should().BeTrue("تقرير الصفوف الغلط بيتكتب جنب الملف");
        var reportText = await File.ReadAllTextAsync(report);
        reportText.Should().Contain("الصف").And.Contain("السبب");
        (await TestFiles.ReadAllBytesAsync(report)).Take(3).Should().Equal(CsvCodec.Bom);

        var commit = await import.CommitAsync(ExcelImportService.KindCustomers, path);
        commit.IsFailure.Should().BeTrue("ملف فيه أخطاء ما بيسجلش ولا صف");
        commit.Error.Message.Should().Contain("customers-errors.csv");

        db.ChangeTracker.Clear();
        (await db.Customers.CountAsync(c => c.Code == "C-1" || c.Code == "C-3")).Should().Be(0);
    }
}
