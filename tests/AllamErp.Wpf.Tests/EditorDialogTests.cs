using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.Services;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// محررات الصنف والمورد: الشاشات بتفتحهم عن طريق عقود (IItemEditorDialog / ISupplierEditorDialog)
/// مش عن طريق App.Services اللي كان بيرمي InvalidCastException في أي مضيف مش هو التطبيق
/// (أداة اللقطات مثلًا) وبيمنع زرار «إضافة صنف» و«إضافة مورد» من إنه يشتغل.
/// </summary>
public sealed class EditorDialogTests
{
    private sealed class FakeItemEditor : IItemEditorDialog
    {
        public List<int?> Calls { get; } = new();
        public bool? Result { get; set; }

        public bool? Show(int? itemId)
        {
            Calls.Add(itemId);
            return Result;
        }
    }

    private sealed class FakeSupplierEditor : ISupplierEditorDialog
    {
        public List<int?> Calls { get; } = new();
        public bool? Result { get; set; }

        public bool? Show(int? supplierId)
        {
            Calls.Add(supplierId);
            return Result;
        }
    }

    [Fact]
    public async Task NewSupplierCommand_OpensTheEditorForANewSupplier()
    {
        using var host = new ScreenHost();
        var editor = new FakeSupplierEditor { Result = true };
        using var scope = host.CreateScope();

        var vm = new PartiesViewModel(scope.ServiceProvider.GetRequiredService<PartiesQueryService>(), editor);
        await vm.LoadAsync();

        await vm.NewSupplierCommand.ExecuteAsync(null);

        editor.Calls.Should().ContainSingle().Which.Should().BeNull();
    }

    [Fact]
    public async Task EditPartyCommand_OpensTheEditorOnTheSelectedSupplier()
    {
        using var host = new ScreenHost();
        var editor = new FakeSupplierEditor { Result = false };
        using var scope = host.CreateScope();

        // مورد واحد موجود الأول — عشان الصف يتحدد ويتعدل
        var supplierEditor = scope.ServiceProvider.GetRequiredService<SupplierEditorViewModel>();
        await supplierEditor.LoadAsync(null);
        supplierEditor.Code = "SUP-E1";
        supplierEditor.Name = "مورد للتعديل";
        await supplierEditor.SaveCommand.ExecuteAsync(null);

        var vm = new PartiesViewModel(scope.ServiceProvider.GetRequiredService<PartiesQueryService>(), editor);
        await vm.SetKindAsync("supplier");
        await vm.LoadAsync();
        vm.Rows.Should().NotBeEmpty();
        var partyId = vm.Rows[0].Id;

        await vm.EditPartyCommand.ExecuteAsync(partyId);

        editor.Calls.Should().ContainSingle().Which.Should().Be(partyId);
    }

    [Fact]
    public async Task ItemEditor_Save_CreatesTheItem()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();

        var vm = scope.ServiceProvider.GetRequiredService<ItemEditorViewModel>();
        await vm.LoadAsync(null);
        vm.Sku = "IT-TEST-1";
        vm.Name = "قماش قطن ١٨٠";
        vm.BaseUnit = "متر";
        vm.SalePrice = "120";
        vm.MinQty = "5";
        vm.AvgCost = "95";

        await vm.SaveCommand.ExecuteAsync(null);

        vm.Message.Should().BeNullOrEmpty();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Items.AnyAsync(i => i.Sku == "IT-TEST-1")).Should().BeTrue();
    }

    [Fact]
    public async Task SupplierEditor_Save_CreatesTheSupplier()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();

        var vm = scope.ServiceProvider.GetRequiredService<SupplierEditorViewModel>();
        await vm.LoadAsync(null);
        vm.Code = "SUP-TEST-1";
        vm.Name = "مورد اختبار";
        vm.Phone = "01000000000";

        await vm.SaveCommand.ExecuteAsync(null);

        vm.Message.Should().BeNullOrEmpty();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Suppliers.AnyAsync(s => s.Code == "SUP-TEST-1")).Should().BeTrue();
    }
}
