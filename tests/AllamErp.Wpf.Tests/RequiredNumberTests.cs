using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة دائمة لعيب «الخانة الفاضية بتبقى صفر» في حقول الإدخال.
/// <see cref="ArabicInput.TryNumber"/> بترجّع صفر للخانة الفاضية (سلوك مقصود لحقول اختيارية)،
/// وفيه حقول السعر والتكلفة والكمية في سطر مستند الفاضي فيها معناه «ما حددش» — مش صفر.
/// الفرق ده هو اللي بيتحرس هنا: الخانة الفاضية تطلع رسالة، والصفر المكتوب بإيد المستخدم يعدي.
/// </summary>
public sealed class RequiredNumberTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_box_is_not_zero_for_a_required_amount(string? text)
    {
        ArabicInput.TryNumber(text, out var optional).Should().BeTrue();
        optional.Should().Be(0m, "الحقول الاختيارية لسه بتاخد صفر للخانة الفاضية");

        ArabicInput.TryRequiredNumber(text, out _).Should().BeFalse("الفاضي في حقل إجباري معناه ما حددش");
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("٠", 0)]
    [InlineData("1250.50", 1250.5)]
    [InlineData("١٢٥٠٫٥", 1250.5)]
    [InlineData("1,250", 1250)]
    public void A_number_typed_on_purpose_still_passes_including_an_explicit_zero(string text, decimal expected)
    {
        ArabicInput.TryRequiredNumber(text, out var value).Should().BeTrue();
        value.Should().Be(expected);
    }

    [Fact]
    public void Text_that_is_not_a_number_fails_instead_of_becoming_zero()
    {
        ArabicInput.TryRequiredNumber("12x", out _).Should().BeFalse();
    }

    [Fact]
    public void Purchase_order_line_with_an_empty_price_is_not_added()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();
        var vm = new PurchaseOrderEditorViewModel(
            scope.ServiceProvider.GetRequiredService<InventoryService>(),
            scope.ServiceProvider.GetRequiredService<IAppDbContext>());

        vm.SelectedItem = new PoOption(1, "SKU-1 — تيشيرت");
        vm.LineQty = "2";
        vm.LinePrice = string.Empty;

        vm.AddLineCommand.Execute(null);

        vm.Lines.Should().BeEmpty("سطر بسعر صفر بيدخل المخزون بتكلفة غلط");
        vm.Message.Should().Be("اكتب سعر الوحدة.");
        vm.HasMessage.Should().BeTrue();
    }

    [Fact]
    public void Purchase_order_line_with_a_typed_zero_price_is_still_allowed()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();
        var vm = new PurchaseOrderEditorViewModel(
            scope.ServiceProvider.GetRequiredService<InventoryService>(),
            scope.ServiceProvider.GetRequiredService<IAppDbContext>());

        vm.SelectedItem = new PoOption(1, "SKU-1 — تيشيرت");
        vm.LineQty = "2";
        vm.LinePrice = "0";

        vm.AddLineCommand.Execute(null);

        vm.Lines.Should().ContainSingle().Which.UnitPrice.Should().Be(0m);
    }

    [Fact]
    public void Purchase_order_line_with_a_bad_vat_rate_is_rejected()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();
        var vm = new PurchaseOrderEditorViewModel(
            scope.ServiceProvider.GetRequiredService<InventoryService>(),
            scope.ServiceProvider.GetRequiredService<IAppDbContext>());

        vm.SelectedItem = new PoOption(1, "SKU-1 — تيشيرت");
        vm.LineQty = "2";
        vm.LinePrice = "100";
        vm.VatRate = "٪١٤";

        vm.AddLineCommand.Execute(null);

        vm.Lines.Should().BeEmpty();
        vm.Message.Should().Be("نسبة الضريبة مش رقم صحيح.");
    }

    [Fact]
    public async Task Item_editor_with_an_empty_sale_price_says_write_the_price_and_saves_nothing()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();
        var vm = scope.ServiceProvider.GetRequiredService<ItemEditorViewModel>();
        await vm.LoadAsync(null);
        vm.Sku = "SKU-NEW";
        vm.Name = "صنف جديد";
        vm.SalePrice = string.Empty;
        vm.AvgCost = "10";

        await vm.SaveCommand.ExecuteAsync(null);

        vm.Message.Should().Be("اكتب سعر البيع.");
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Items.AnyAsync(i => i.Sku == "SKU-NEW")).Should().BeFalse();
    }

    [Fact]
    public async Task Item_editor_with_an_empty_cost_says_write_the_cost()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();
        var vm = scope.ServiceProvider.GetRequiredService<ItemEditorViewModel>();
        await vm.LoadAsync(null);
        vm.Sku = "SKU-NEW";
        vm.Name = "صنف جديد";
        vm.SalePrice = "100";
        vm.AvgCost = string.Empty;

        await vm.SaveCommand.ExecuteAsync(null);

        vm.Message.Should().Be("اكتب متوسط التكلفة.");
    }
}
