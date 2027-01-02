using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الصفحة الأطول من الشاشة: مضيف الشل (<c>ShellWindow</c>) مش بيسكرول — الشاشة بتحط
/// <c>ContentControl</c> وخلاص. فأي صفحة بـ<see cref="System.Windows.Controls.StackPanel"/>
/// من غير <c>ScrollViewer</c> بتتقص من تحت من غير أي رسالة، والمستخدم مش عارف إن فيه باقي.
/// <para>
/// ده اللي كان بيحصل في لوحة المالك (صف «أوامر متأخرة» مقطوع عند حافة الكارت) وفي
/// تشغيل الرواتب (كارت كشف الأقسام وحالته الفاضية تحت الشاشة خالص). ٤٦ شاشة تانية
/// بتلف صفحاتها في ScrollViewer — الاختبار ده بيمنع الشاشتين دول يرجعوا لغير النمط.
/// </para>
/// </summary>
public sealed class ScreenScrollGateTests
{
    [Theory]
    [InlineData("OwnerDashboardView.xaml")]
    [InlineData("PayrollRunView.xaml")]
    public void Long_pages_scroll_inside_the_shell(string file)
    {
        var path = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "Screens", file);
        File.Exists(path).Should().BeTrue("ملف الشاشة لازم يكون موجود: " + path);

        var document = XDocument.Load(path);
        var scroller = document.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "ScrollViewer");

        scroller.Should().NotBeNull("الصفحة لازم تسكرول جوّه مضيف الشل اللي مش بيسكرول");
        ((string?)scroller!.Attribute("VerticalScrollBarVisibility")).Should().Be("Auto",
            "المحتوى الأطول من الشاشة لازم يبان بسكرول رأسي، مش يتقص");
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
