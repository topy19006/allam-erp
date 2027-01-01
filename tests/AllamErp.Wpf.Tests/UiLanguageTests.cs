using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using AllamErp.Wpf.Converters;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// القاعدة: **المفتاح الداخلي مش نص عرض.** أي قيمة بتوصل للمستخدم لازم تعدّي على converter
/// أو ItemTemplate. الاختبارات دي بتقفل الطريق اللي خلّى «cash» و«contract» يظهروا في واجهة عربية:
/// مفتاح في القاعدة من غير ترجمة، أو كومبو على مفاتيح خام من غير ItemTemplate.
/// </summary>
public sealed class UiLanguageTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Theory]
    [InlineData("cash", "نقدي")]
    [InlineData("bank", "بنك")]
    [InlineData("cheque", "شيك")]
    [InlineData("bonus", "مكافأة")]
    [InlineData("penalty", "جزاء")]
    [InlineData("hired", "تعيين")]
    [InlineData("promoted", "ترقية")]
    [InlineData("transferred", "نقل")]
    [InlineData("terminated", "إنهاء خدمة")]
    [InlineData("contract", "عقد")]
    [InlineData("id_card", "صورة بطاقة")]
    [InlineData("certificate", "شهادة")]
    [InlineData("other", "أخرى")]
    public void Internal_keys_that_reach_the_screen_are_translated(string key, string arabic) =>
        StatusToArabicConverter.Translate(key).Should().Be(arabic);

    [Fact]
    public void A_key_without_a_translation_falls_back_to_itself_instead_of_breaking() =>
        StatusToArabicConverter.Translate("something_new").Should().Be("something_new");

    [Fact]
    public void Document_kind_combo_renders_through_the_converter()
    {
        var combo = XDocument.Load(FindSource("Views", "Screens", "EmployeeFileView.xaml"))
            .Descendants(Presentation + "ComboBox")
            .Single(element => ((string?)element.Attribute("ItemsSource"))?.Contains("DocumentKinds") == true);

        combo.Element(Presentation + "ComboBox.ItemTemplate").Should().NotBeNull(
            "الكومبو ده بيعرض مفاتيح خام (contract / id_card / certificate / other) — من غير ItemTemplate بتطلع إنجليزي");
    }

    private static string FindSource(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            var candidate = Path.Combine(new[] { directory.FullName, "src", "AllamErp.Wpf" }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException("مش لاقي " + string.Join("/", parts) + " من " + AppContext.BaseDirectory);
    }
}
