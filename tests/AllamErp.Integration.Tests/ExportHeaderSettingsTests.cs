using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// ترويسة التصدير (Excel/PDF/Word) لازم تطلع من إعدادات الشركة نفسها اللي الفواتير بتقرا منها،
/// والخانة اللي إعدادها فاضي تفضل فاضية — مفيش رقم ضريبي أو تليفون وهمي على مستند بيروح لعميل.
/// </summary>
public sealed class ExportHeaderSettingsTests
{
    private static ExportHeader? Header(Dictionary<string, string?> settings) =>
        ExportHeader.FromSettings(key => settings.TryGetValue(key, out var value) ? value : null);

    [Fact]
    public void FullSettings_HeaderComesFromSettings()
    {
        var header = Header(new Dictionary<string, string?>
        {
            [SettingKeys.CompanyName] = "مطبعة النور",
            [SettingKeys.CompanyAddress] = "طنطا - الغربية",
            [SettingKeys.CompanyTaxNo] = "512-345-678",
            [SettingKeys.CompanyPhone] = "0403334455"
        });

        header.Should().NotBeNull();
        header!.Name.Should().Be("مطبعة النور");
        header.Address.Should().Be("طنطا - الغربية");
        header.TaxNumber.Should().Be("512-345-678");
        header.Phone.Should().Be("0403334455");
    }

    [Fact]
    public void EmptySettings_ReturnNull_SoTheCallerKeepsTheOldFallback()
    {
        Header(new Dictionary<string, string?>
        {
            [SettingKeys.CompanyName] = "   ",
            [SettingKeys.CompanyAddress] = "",
            [SettingKeys.CompanyTaxNo] = null,
            [SettingKeys.CompanyPhone] = null
        }).Should().BeNull();
    }

    [Fact]
    public void PartialSettings_EmptyFieldsStayEmpty()
    {
        // أهم حالة: الاسم مسجّل والرقم الضريبي لأ — الرقم يفضل فاضي، مش «علام تكستايل» ولا رقم وهمي.
        var header = Header(new Dictionary<string, string?>
        {
            [SettingKeys.CompanyName] = "مطبعة النور",
            [SettingKeys.CompanyAddress] = "طنطا - الغربية"
        });

        header.Should().NotBeNull();
        header!.Name.Should().Be("مطبعة النور");
        header.TaxNumber.Should().BeNull("الرقم الضريبي مش مسجّل في الإعدادات");
        header.Phone.Should().BeNull("التليفون مش مسجّل في الإعدادات");
        header.Name.Should().NotBe("علام تكستايل");
    }

    [Fact]
    public void Default_UsesTheResolver_AndFallsBackWhenItReturnsNull()
    {
        var original = ExportHeader.Resolver;
        try
        {
            ExportHeader.Resolver = () => new ExportHeader("مطبعة النور", "طنطا", "512-345-678", "0403334455");
            ExportHeader.Default.Name.Should().Be("مطبعة النور");
            ExportHeader.Default.TaxNumber.Should().Be("512-345-678");

            ExportHeader.Resolver = () => null;
            ExportHeader.Default.Name.Should().Be("علام تكستايل");
        }
        finally
        {
            ExportHeader.Resolver = original;
        }
    }
}
