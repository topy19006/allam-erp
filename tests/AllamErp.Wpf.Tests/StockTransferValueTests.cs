using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// قيمة التحويل في شاشة التحويلات: الكمية × التكلفة بتتحسب جوه SQL، والعمودين مخزّنين ×١٠^٤،
/// فلازم كل عامل يتقسم على معامل التخزين والناتج يرجع decimal (مش double) — وإلا الرقم بيطلع ×١٠^٨.
/// </summary>
public sealed class StockTransferValueTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-tr-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;

    public StockTransferValueTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Database.CloseConnection();
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_databasePath)) File.Delete(_databasePath);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task Transfer_value_is_the_exact_amount_not_scaled_by_a_hundred_million()
    {
        var from = new Warehouse { Code = "WH-A", NameAr = "من", Kind = "raw" };
        var to = new Warehouse { Code = "WH-B", NameAr = "إلى", Kind = "raw" };
        _db.Warehouses.AddRange(from, to);
        await _db.SaveChangesAsync();

        _db.StockTransfers.Add(new StockTransfer
        {
            TransferNumber = "TR-1", FromWarehouseId = from.Id, ToWarehouseId = to.Id,
            TransferDate = new DateOnly(2026, 12, 30), Status = "draft",
            Lines =
            {
                new StockTransferLine { ItemId = 1, Qty = 2.5m, UnitCost = 10.25m },
                new StockTransferLine { ItemId = 2, Qty = 1m, UnitCost = 4m }
            }
        });
        await _db.SaveChangesAsync();

        var viewModel = new StockTransferViewModel(null!, _db);
        await viewModel.LoadAsync();

        // ٢٫٥ × ١٠٫٢٥ = ٢٥٫٦٢٥ و١ × ٤ = ٤ → ٢٩٫٦٢٥ → بالتقريب ٢٩٫٦٣
        viewModel.Transfers.Should().HaveCount(1);
        viewModel.Transfers[0].Value.Should().Be("29.63", "القيمة بالجنيه الصح مش ×١٠^٨");
    }
}
