using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using AllamErp.Wpf.Converters;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// القايمة المفتوحة في الكومبو: العنصر اللي عنده ItemTemplate لازم يترسم بيه،
/// مش بالنص الخام. ده اللي كان بيخلي «cash» و«hired» يظهروا إنجليزي في القايمة
/// وعربي في الصندوق المقفول — نفس الكومبو بلغتين.
/// </summary>
public sealed class ComboBoxItemTemplateTests
{
    [Fact]
    public void Open_list_item_renders_through_the_combo_item_template()
    {
        UiTestThread.Run(() =>
        {
            var app = WpfThemeResources.Ensure();
            var item = BuildItem(app, "cash", TemplateWithStatusConverter());

            Layout(item);

            var texts = Texts(item);
            texts.Should().Contain("نقدي", "العنصر بيمر على ItemTemplate اللي بيترجم المفتاح");
            texts.Should().NotContain("cash", "المفتاح الداخلي مش نص عرض");
        });
    }

    [Fact]
    public void Item_without_a_template_still_shows_its_own_text()
    {
        UiTestThread.Run(() =>
        {
            var app = WpfThemeResources.Ensure();
            var item = BuildItem(app, "أمر تشغيل", template: null);

            Layout(item);

            Texts(item).Should().Contain("أمر تشغيل", "العناصر اللي مالها ItemTemplate لسه بتترسم بنفس منطق ItemLabel");
        });
    }

    private static ComboBoxItem BuildItem(System.Windows.Application app, object content, DataTemplate? template) =>
        new()
        {
            Content = content,
            ContentTemplate = template,
            Style = (Style)app.Resources["AppComboItem"]
        };

    private static DataTemplate TemplateWithStatusConverter()
    {
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetBinding(TextBlock.TextProperty, new Binding { Converter = new StatusToArabicConverter() });
        return new DataTemplate { VisualTree = factory };
    }

    private static void Layout(ComboBoxItem item)
    {
        item.Measure(new Size(240, 40));
        item.Arrange(new Rect(0, 0, 240, 40));
        item.UpdateLayout();
    }

    private static List<string> Texts(DependencyObject root)
    {
        var texts = new List<string>();
        foreach (var child in Descendants(root))
            // العنصر المخفي بيفضل في الشجرة وبيفضل النص متحطوط فيه — اللي يهمنا المعروض بس.
            if (child is TextBlock block && block.Visibility == Visibility.Visible)
                texts.Add(block.Text);
        return texts;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
