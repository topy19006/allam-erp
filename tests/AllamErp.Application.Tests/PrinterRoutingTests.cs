using AllamErp.Application.Services;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// اختيار الطابعة: إعدادات الجهاز/المستخدم بتيجي الأول (كل جهاز ليه طابعته)، وبعدها إعدادات
/// البرنامج، ولو مفيش حاجة محددة بنرجع null يعني الطابعة الافتراضية — مش طابعة غلط.
/// </summary>
public sealed class PrinterRoutingTests
{
    private static DevicePrintSettings Device(string? invoice = null, string? receipt = null, string? label = null) =>
        new("admin", "PC-1", invoice, receipt, label, "A4", 10, 1);

    [Fact]
    public void The_device_printer_wins_over_the_program_setting()
    {
        PrinterRouting.Resolve(PrintKind.Receipt, Device(receipt: "EPSON-TM20"), new PrinterSettings("Zebra", "Xprinter"))
            .Should().Be("EPSON-TM20");
    }

    [Fact]
    public void Each_document_kind_uses_its_own_printer()
    {
        var device = Device(invoice: "A4-Laser", receipt: "TM20", label: "Zebra-1");
        PrinterRouting.Resolve(PrintKind.Invoice, device, null).Should().Be("A4-Laser");
        PrinterRouting.Resolve(PrintKind.Receipt, device, null).Should().Be("TM20");
        PrinterRouting.Resolve(PrintKind.Label, device, null).Should().Be("Zebra-1");
        PrinterRouting.Resolve(PrintKind.Report, device, null).Should().Be("A4-Laser", "التقارير A4 فبتاخد طابعة الفواتير");
    }

    [Fact]
    public void Without_a_device_printer_the_program_setting_is_used()
    {
        PrinterRouting.Resolve(PrintKind.Receipt, Device(), new PrinterSettings("Zebra", "Xprinter")).Should().Be("Xprinter");
        PrinterRouting.Resolve(PrintKind.Label, Device(), new PrinterSettings("Zebra", "Xprinter")).Should().Be("Zebra");
    }

    [Fact]
    public void Nothing_configured_means_the_default_printer()
    {
        PrinterRouting.Resolve(PrintKind.Invoice, Device(), null).Should().BeNull();
        PrinterRouting.Resolve(PrintKind.Receipt, null, null).Should().BeNull();
        PrinterRouting.Resolve(PrintKind.Receipt, Device(receipt: "   "), new PrinterSettings(null, " ")).Should().BeNull(
            "المسافات مش اسم طابعة");
    }
}
