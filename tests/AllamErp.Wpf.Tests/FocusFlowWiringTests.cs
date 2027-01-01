using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة «أول Tab مش بيطلّع المستخدم من الشاشة»:
///
/// ١) الشل بيحط FocusFlow على حاوية الشاشة، فأول حقل إدخال بياخد التركيز أول ما الشاشة تفتح.
/// ٢) في شاشات الإدخال، أزرار الهيدر (رجوع/حفظ/تحديث) مالهاش TabIndex خالص — تفصل على
///    الافتراضي Int32.MaxValue، فتبقى آخر ترتيب الـTab مهما كان مكانها البصري فوق.
///    (اللي كان مكتوب قبل كده — إن TabIndex="99" بيأخّرهم — غلط: ٩٩ أصغر من الافتراضي فبيرجّعهم الأول.)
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
    [InlineData("InvoiceEditorView.xaml", "العميل", true)]
    [InlineData("VouchersView.xaml", "الخزينة", false)]
    [InlineData("SilkOrderFormView.xaml", "العميل", true)]
    public void Input_screens_put_the_header_buttons_last_in_the_tab_order(
        string screen, string firstField, bool fieldsAreNumbered)
    {
        var text = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "Screens", screen));

        // الافتراضي في WPF هو Int32.MaxValue: أي رقم صريح على زرار بيرجّعه قبل أي حقل.
        // الأزرار بتفضل على الافتراضي، والحقول هي اللي بتترقّم من الصفر.
        Assert.DoesNotContain("TabIndex=\"99\"", text);

        var first = Regex.Match(text,
            $@"<[A-Za-z][\w:.]*[^>]*AutomationProperties\.Name=""{Regex.Escape(firstField)}""",
            RegexOptions.Singleline);
        Assert.True(first.Success, $"مفيش حقل إدخال اسمه «{firstField}» في {screen}");
        if (fieldsAreNumbered)
            Assert.Contains("TabIndex=\"0\"", first.Value);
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
