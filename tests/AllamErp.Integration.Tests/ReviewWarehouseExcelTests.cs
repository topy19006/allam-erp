using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// تصدير Excel لتقارير المخزون السبعة: بنبني نفس الأعمدة اللي الشاشة بتصدّرها،
/// ونصدّر الملف فعلاً، ونفتحه تاني ونتأكد إن الأرقام خلايا أرقام (تتجمع في Excel)
/// مش نص، وإن عدد السطور والصفوف مطابق، وإن التقرير الفاضي بيطلع برسالة مش ملف بايظ.
/// </summary>
public sealed class ReviewWarehouseExcelTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-xl-{Guid.NewGuid():N}.db");
    private readonly string _exportDir = Path.Combine(Path.GetTempPath(), $"allam-erp-xl-{Guid.NewGuid():N}");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly int _warehouseId;
    private readonly int _itemId;
    private readonly int _idleItemId;

    public ReviewWarehouseExcelTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        Directory.CreateDirectory(_exportDir);

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        var modules = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string)).Select(f => (string)f.GetValue(null)!).ToList();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = modules.ToDictionary(m => m, _ => new ModulePermission(
                CanView: true, CanCreate: true, CanEdit: true, CanDelete: true))
        });

        Db.Database.EnsureCreated();
        Service<DbSeeder>().SeedAsync().GetAwaiter().GetResult();

        var warehouse = new Warehouse { Code = "XL-WH", NameAr = "مخزن التصدير", Kind = WarehouseKinds.Printing };
        Db.Warehouses.Add(warehouse);
        var item = new Item { Sku = "XL-1", Name = "حبر أسود", AvgCost = 120.5m, MinQty = 50m, BaseUnit = "كيلو" };
        var idle = new Item { Sku = "XL-2", Name = "إيمولشن", AvgCost = 75.25m, MinQty = 0m, BaseUnit = "لتر" };
        Db.Items.AddRange(item, idle);
        Db.SaveChanges();

        _warehouseId = warehouse.Id;
        _itemId = item.Id;
        _idleItemId = idle.Id;

        Db.StockBalances.AddRange(
            new StockBalance { ItemId = _itemId, WarehouseId = _warehouseId, Qty = 12.75m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = _idleItemId, WarehouseId = _warehouseId, Qty = 3.5m, UpdatedAt = DateTime.UtcNow });
        Db.ItemBatches.Add(new ItemBatch
        {
            ItemId = _itemId, WarehouseId = _warehouseId, LotNo = "LOT-9", ExpiryDate = DateOnly.FromDateTime(DateTime.Today.AddDays(20)),
            QtyReceived = 20m, QtyRemaining = 8.5m, UnitCost = 118.75m, CreatedAt = DateTime.UtcNow
        });
        Db.StockMovements.Add(new StockMovement
        {
            ItemId = _itemId, WarehouseId = _warehouseId, MovementType = "issue", Qty = -2.25m, UnitCost = 120.5m,
            TotalCost = 271.13m, ReferenceType = "MaterialIssue", ReferenceId = 7, CreatedAt = DateTime.UtcNow.AddDays(-3)
        });
        Db.SaveChanges();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
        try { if (Directory.Exists(_exportDir)) Directory.Delete(_exportDir, true); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private string Export(string title, IReadOnlyList<ExportColumn> columns, IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyList<string>? summary = null)
    {
        var section = new ExportSection(title, columns, rows, summary ?? Array.Empty<string>());
        var file = Path.Combine(_exportDir, $"{title}-{Guid.NewGuid():N}.xlsx");
        return ReportExporter.Excel(title, "اختبار تصدير", new[] { section }, ExportHeader.Default, file);
    }

    /// <summary>بيرجع خلايا الأعمدة الرقمية في صفوف البيانات: (الصف، العمود، النوع، النص).</summary>
    private static List<(int Row, int Col, XLDataType Type, string Text)> DataCells(string file, int headerRow,
        int firstDataRow, int lastDataRow, IReadOnlyList<int> numericColumns)
    {
        using var workbook = new XLWorkbook(file);
        var sheet = workbook.Worksheets.First();
        var cells = new List<(int, int, XLDataType, string)>();
        foreach (var row in Enumerable.Range(firstDataRow, Math.Max(0, lastDataRow - firstDataRow + 1)))
        {
            foreach (var column in numericColumns)
            {
                var cell = sheet.Cell(row, column);
                cells.Add((row, column, cell.DataType, cell.GetFormattedString()));
            }
        }

        return cells;
    }

    [Theory]
    [InlineData("valuation")]
    [InlineData("dead")]
    [InlineData("expiry")]
    [InlineData("reorder")]
    [InlineData("movements")]
    [InlineData("aging")]
    [InlineData("idle")]
    public async Task Inventory_report_exports_numbers_as_numbers(string report)
    {
        var inventory = Service<InventoryQueryService>();
        var columns = new List<ExportColumn>();
        var rows = new List<IReadOnlyList<string>>();
        var numeric = new List<int>();

        void AddColumn(string title, float width, bool isNumeric)
        {
            columns.Add(new ExportColumn(title, width, isNumeric));
            if (isNumeric) numeric.Add(columns.Count);
        }

        switch (report)
        {
            case "valuation":
            {
                AddColumn("الكود", 1.2f, false);
                AddColumn("الصنف", 2.2f, false);
                AddColumn("الرصيد", 1.1f, true);
                AddColumn("المتوسط", 1.1f, true);
                AddColumn("القيمة", 1.2f, true);
                AddColumn("آخر سعر", 1.2f, true);
                AddColumn("الفرق", 1.1f, true);
                var data = await inventory.ValuationVsLastPurchaseAsync();
                rows.AddRange(data.Select(r => (IReadOnlyList<string>)new[]
                {
                    r.Sku, r.Name, r.Qty.ToString("N2"), r.AvgCost.ToString("N2"), r.Value.ToString("N2"),
                    r.LastPrice?.ToString("N2") ?? "—", r.Difference?.ToString("N2") ?? "—"
                }));
                break;
            }
            case "dead":
            {
                AddColumn("الكود", 1.2f, false);
                AddColumn("الصنف", 2.2f, false);
                AddColumn("الرصيد", 1.1f, true);
                AddColumn("القيمة", 1.2f, true);
                AddColumn("آخر حركة", 1.4f, false);
                AddColumn("أيام", 1f, true);
                AddColumn("ملاحظة", 1.4f, false);
                var (dead, fast) = await inventory.DeadAndFastAsync(90);
                rows.AddRange(dead.Select(r => (IReadOnlyList<string>)new[]
                {
                    r.Sku, r.Name, r.Qty.ToString("N2"), r.Value.ToString("N2"),
                    r.LastMovement?.ToString("dd/MM/yyyy") ?? "—",
                    r.DaysIdle?.ToString() ?? "—", "راكد"
                }));
                rows.AddRange(fast.Select(r => (IReadOnlyList<string>)new[]
                {
                    r.Sku, r.Name, r.QtyOut.ToString("N2"), r.ValueOut.ToString("N2"), "آخر 90 يوم", "—", "أسرع حركة"
                }));
                break;
            }
            case "expiry":
            {
                AddColumn("الكود", 1.2f, false);
                AddColumn("الصنف", 2.2f, false);
                AddColumn("الشحنة", 1.2f, false);
                AddColumn("الصلاحية", 1.2f, false);
                AddColumn("الكمية", 1.1f, true);
                AddColumn("أيام متبقية", 1f, true);
                AddColumn("الحالة", 1.2f, false);
                var data = await inventory.ExpiringBatchesAsync(90);
                rows.AddRange(data.Select(r => (IReadOnlyList<string>)new[]
                {
                    r.Sku, r.Name, r.LotNo, r.ExpiryDate?.ToString("dd/MM/yyyy") ?? "—",
                    r.QtyRemaining.ToString("N2"), r.DaysLeft.ToString(), r.Status
                }));
                break;
            }
            case "reorder":
            {
                AddColumn("الكود", 1.2f, false);
                AddColumn("الصنف", 2.2f, false);
                AddColumn("الرصيد", 1.1f, true);
                AddColumn("الحد الأدنى", 1.1f, true);
                AddColumn("المقترح", 1.1f, true);
                AddColumn("آخر مورد", 1.6f, false);
                AddColumn("آخر سعر", 1.1f, true);
                var data = await inventory.ReorderSuggestionsAsync();
                rows.AddRange(data.Select(r => (IReadOnlyList<string>)new[]
                {
                    r.Sku, r.Name, r.Qty.ToString("N2"), r.MinQty.ToString("N2"), r.SuggestedQty.ToString("N2"),
                    r.Supplier ?? "—", r.LastPrice.ToString("N2")
                }));
                break;
            }
            case "movements":
            {
                AddColumn("التاريخ", 1.5f, false);
                AddColumn("نوع الحركة", 1.4f, false);
                AddColumn("الكود", 1f, false);
                AddColumn("الصنف", 2f, false);
                AddColumn("المخزن", 1.3f, false);
                AddColumn("وارد", 1f, true);
                AddColumn("صادر", 1f, true);
                AddColumn("القيمة", 1.2f, true);
                AddColumn("المستند", 1.4f, false);
                var today = DateOnly.FromDateTime(DateTime.Today);
                var page = await inventory.MovementsAsync(new MovementFilter(_warehouseId, today.AddDays(-30), today, null));
                rows.AddRange(page.Rows.Select(r => (IReadOnlyList<string>)new[]
                {
                    r.At.ToString("dd/MM/yyyy HH:mm"), r.TypeLabel, r.Sku, r.Name, r.Warehouse,
                    r.InQty > 0m ? r.InQty.ToString("N2") : "—", r.OutQty > 0m ? r.OutQty.ToString("N2") : "—",
                    r.Value.ToString("N2"), r.Reference
                }));
                break;
            }
            case "aging":
            {
                AddColumn("الكود", 1.2f, false);
                AddColumn("الصنف", 2.2f, false);
                AddColumn("المخزن", 1.4f, false);
                AddColumn("الرصيد", 1.1f, true);
                AddColumn("القيمة", 1.2f, true);
                AddColumn("أيام", 1f, true);
                AddColumn("الشريحة", 1.2f, false);
                var data = await inventory.StockAgingAsync();
                rows.AddRange(data.Select(r => (IReadOnlyList<string>)new[]
                {
                    r.Sku, r.Name, r.Warehouse, r.Qty.ToString("N2"), r.Value.ToString("N2"),
                    r.DaysSinceLastIssue.ToString(), r.Bucket
                }));
                break;
            }
            default:
            {
                AddColumn("الكود", 1.2f, false);
                AddColumn("الصنف", 2.2f, false);
                AddColumn("الرصيد", 1.1f, true);
                AddColumn("التكلفة", 1.1f, true);
                AddColumn("القيمة", 1.2f, true);
                AddColumn("آخر حركة", 1.4f, false);
                AddColumn("أيام", 1f, true);
                var report2 = await new ReportsAnalyticsService(Db, Service<IClock>()).IdleStockAsync();
                var idleRows = report2.Idle60.Concat(report2.Idle90).GroupBy(r => r.Sku).Select(g => g.First());
                rows.AddRange(idleRows.Select(r => (IReadOnlyList<string>)new[]
                {
                    r.Sku, r.Name, r.Qty.ToString("N2"), r.UnitCost.ToString("N2"), r.Value.ToString("N2"),
                    r.LastMovement, r.DaysIdle.ToString()
                }));
                break;
            }
        }

        rows.Should().NotBeEmpty($"{report}: التقارير لازم تطلع بيانات من الداتا المزروعة");

        var file = Export(report, columns, rows);
        File.Exists(file).Should().BeTrue();

        using var workbook = new XLWorkbook(file);
        var sheet = workbook.Worksheets.First();

        // الهيدر بيبدأ بعد ترويسة الشركة والعنوان والفاصل — بندور على صف فيه أول عنوان عمود.
        var headerRow = 0;
        for (var row = 1; row <= 20 && headerRow == 0; row++)
        {
            if (sheet.Cell(row, 1).GetString() == columns[0].Title) headerRow = row;
        }

        headerRow.Should().BeGreaterThan(0, "لازم يكون فيه صف عناوين أعمدة");
        for (var i = 0; i < columns.Count; i++)
        {
            sheet.Cell(headerRow, i + 1).GetString().Should().Be(columns[i].Title);
        }

        var firstDataRow = headerRow + 1;
        var lastDataRow = firstDataRow + rows.Count - 1;
        var cells = DataCells(file, headerRow, firstDataRow, lastDataRow, numeric);

        foreach (var (row, col, type, text) in cells)
        {
            if (text.Trim() is "—" or "-" or "") continue;
            type.Should().Be(XLDataType.Number,
                $"{report}: الخلية ({row},{col}) فيها «{text}» كنص — مش هتتجمع في Excel");
        }

        // صف الإجمالي (لو موجود) لازم يبقى رقم كمان مش نص.
        var summaryRow = lastDataRow + 1;
        if (sheet.Cell(summaryRow, 1).GetString().Length > 0)
        {
            foreach (var column in numeric)
            {
                var cell = sheet.Cell(summaryRow, column);
                if (cell.GetFormattedString().Trim() is "—" or "-" or "") continue;
                cell.DataType.Should().Be(XLDataType.Number,
                    $"{report}: إجمالي العمود {column} مكتوب نص «{cell.GetFormattedString()}»");
            }
        }
    }

    [Fact]
    public async Task An_empty_inventory_report_export_does_not_produce_a_broken_file()
    {
        var inventory = Service<InventoryQueryService>();
        var columns = new List<ExportColumn>
        {
            new("الكود", 1.2f), new("الصنف", 2.2f), new("الكمية", 1.1f, true)
        };
        var data = await inventory.ExpiringBatchesAsync(1);
        data.Should().BeEmpty("الشحنة بتنتهي بعد ٢٠ يوم، فمفيش حاجة خلال يوم");

        var rows = data.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Sku, r.Name, r.QtyRemaining.ToString("N2")
        }).ToList();

        var file = Export("صلاحية فاضية", columns, rows, new[] { "مفيش شحنات قربت تنتهي في الفترة" });
        File.Exists(file).Should().BeTrue();

        using var workbook = new XLWorkbook(file);
        var sheet = workbook.Worksheets.First();
        var text = string.Join(" | ", Enumerable.Range(1, 12).Select(r => sheet.Cell(r, 1).GetString()));
        text.Should().Contain("مفيش شحنات", "التقرير الفاضي لازم يقول إن مفيش بيانات مش يطلع ورقة فاضية");
    }
}
