using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة «أول Tab مش بيطلّع المستخدم من الشاشة»:
///
/// ١) الشل بيحط FocusFlow على حاوية الشاشة، فأول حقل إدخال بياخد التركيز أول ما الشاشة تفتح.
/// ٢) في شاشات الإدخال، أزرار الهيدر (رجوع/حفظ/تحديث) بتبقى آخر ترتيب الـTab بـTabIndex ٩٩
///    على حاوية الهيدر — مهما كان مكانها البصري فوق.
///
/// من غير الاتنين دول: المستخدم يدخل الشاشة، يدوس Tab، يدوس Enter وهو فاكر نفسه في أول خانة
/// — فيطلع من الشاشة ويضيّع اللي عمله. الاختبار ده بيمنع رجوع العيب من غير ما نفتح البرنامج.
/// </summary>
public sealed class FocusFlowWiringTests
{
    [Fact]
    public void Shell_hosts_the_screen_with_first_field_focus()
    {
        var shell = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "ShellWindow.xaml"));

        var host = Regex.Match(shell, "<ContentControl[^>]*x:Name=\"ScreenHost\"[^>]*>", RegexOptions.Singleline);
        Assert.True(host.Success, "مفيش ScreenHost في ShellWindow.xaml");
        Assert.Contains("FocusFlow.FirstField=\"True\"", host.Value);
    }

    [Theory]
    [InlineData("InvoiceEditorView.xaml", "العميل")]
    [InlineData("VouchersView.xaml", "الخزينة")]
    [InlineData("SilkOrderFormView.xaml", "العميل")]
    public void Input_screens_put_the_header_buttons_last_in_the_tab_order(string screen, string firstField)
    {
        var text = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "Screens", screen));

        Assert.Contains("TabIndex=\"99\"", text);
        Assert.Contains($"AutomationProperties.Name=\"{firstField}\"", text);
    }

    [Fact]
    public void Invoice_lines_do_not_add_a_tab_stop_per_row_for_the_delete_button()
    {
        var text = File.ReadAllText(Path.Combine(
            SourceRoot(), "src", "AllamErp.Wpf", "Views", "Screens", "InvoiceEditorView.xaml"));

        var delete = Regex.Match(text, "<Button[^>]*Content=\"حذف\"[^>]*>", RegexOptions.Singleline);
        Assert.True(delete.Success, "مفيش زرار «حذف» في سطور الفاتورة");
        Assert.Contains("IsTabStop=\"False\"", delete.Value);
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
