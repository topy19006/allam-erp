using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة أرضية الأعمدة اللي بتعرض رقم أو تاريخ.
/// <para>
/// <c>ColumnFloor</c> بيمنع العمود إنه ينهار، لكنه بيسيب <c>MinWidth</c> المكتوب في الشاشة
/// زي ما هو — والأعمدة دي كانت مكتوب عليها أرضيات أصغر من محتواها، فالأرقام اتقصّت:
/// «(8,352.50)» بقت «(8,35…» و«02/01/2027» بقت «1/2027» (تاريخ بيتقري غلط: يناير ٢٠٢٧).
/// وسبب تاني متكرر: عمود نصي <c>Width="Auto"</c> من غير <c>MinWidth</c> بيتضغط لأقصى حد
/// لما مجموع الأعمدة يزيد عن عرض الجدول، فاسم الصنف أو المخزن بيظهر «…» وبس.
/// </para>
/// <para>
/// الاختبار بيقيس الأرضية في الـXAML نفسه، لأن القياس بالبكسل محتاج رندر (وبيتغيّر مع المقاس)،
/// أما الأرضية فقاعدة ثابتة: رقم مالي مش أقل من ١٢٠px، تاريخ dd/MM/yyyy مش أقل من ١١٥px،
/// واسم كيان مش أقل من ٢٠٠px.
/// </para>
/// </summary>
public sealed class ScreenColumnWidthGateTests
{
    private static XDocument Load(string fileName)
    {
        var path = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "Screens", fileName);
        File.Exists(path).Should().BeTrue("ملف الشاشة لازم يكون موجود: " + path);
        return XDocument.Load(path);
    }

    private static List<XElement> Columns(XDocument document) =>
        document.Descendants()
            .Where(element => element.Name.LocalName.StartsWith("DataGrid", StringComparison.Ordinal)
                              && element.Name.LocalName.EndsWith("Column", StringComparison.Ordinal))
            .ToList();

    private static double Floor(XElement column)
    {
        var raw = (string?)column.Attribute("MinWidth");
        return raw is null ? 0 : double.Parse(raw, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static XElement ByHeader(XDocument document, string header) =>
        Columns(document).Single(column => (string?)column.Attribute("Header") == header);

    /// <summary>الربح والهامش والتسليم في شاشة أوامر الأقسام (خياطة · سلك · DTF · سبلميشن).</summary>
    [Fact]
    public void Department_order_columns_fit_the_number_and_the_date()
    {
        var document = Load("DepartmentOrdersView.xaml");

        Floor(ByHeader(document, "الربح")).Should().BeGreaterThanOrEqualTo(120,
            "«(8,352.50)» محتاج ٦٤px نص + ٣٤px هامش الخلية — أرضية ٨٥ كانت بتقص الرقم");
        Floor(ByHeader(document, "الهامش")).Should().BeGreaterThanOrEqualTo(95,
            "«-77.3%» محتاج ٤٣px + الهامش — أرضية ٧٠ كانت بتعرض «-7…»");
        Floor(ByHeader(document, "التسليم")).Should().BeGreaterThanOrEqualTo(115,
            "«02/01/2027» محتاج ٦٩px + الهامش — أرضية ٨٥ كانت بتعرض «1/2027»");
    }

    /// <summary>اسم الصنف في شاشتي تغيير الأسعار: عمود Auto من غير أرضية بيبقى «…».</summary>
    [Fact]
    public void Item_name_columns_never_collapse_to_an_ellipsis()
    {
        var nameColumns = Columns(Load("PriceChangeView.xaml"))
            .Where(column => (string?)column.Attribute("Header") == "الصنف")
            .ToList();

        nameColumns.Should().HaveCount(2, "جدول الأصناف وجدول السجل الاتنين بيعرضوا اسم الصنف");
        nameColumns.Should().OnlyContain(column => Floor(column) >= 220,
            "الاسم نص حر: من غير أرضية بيتضغط لـ«…» لما الجدول يبقى أضيق من مجموع الأعمدة");
    }

    /// <summary>اسم المخزن في شجرة المخازن — نفس عيب العمود النصي المضغوط.</summary>
    [Fact]
    public void Warehouse_name_column_has_a_floor()
    {
        Floor(ByHeader(Load("WarehouseTreeSetupView.xaml"), "المخزن")).Should().BeGreaterThanOrEqualTo(200,
            "«المخزن المركزي» كان بيظهر «…ن المركزي»");
    }

    /// <summary>وصف الدور في شاشة المستخدمين والصلاحيات.</summary>
    [Fact]
    public void Role_description_column_has_a_floor()
    {
        Floor(ByHeader(Load("UsersView.xaml"), "الوصف")).Should().BeGreaterThanOrEqualTo(220,
            "وصف الصلاحيات جملة كاملة — من غير أرضية بيظهر «…: كل الصلاحيات على كل»");
    }

    /// <summary>وقت الوردية في شاشة الحضور بالبصمة.</summary>
    [Fact]
    public void Shift_window_column_fits_a_time_range()
    {
        Floor(ByHeader(Load("HrBadgeAttendanceView.xaml"), "الوقت")).Should().BeGreaterThanOrEqualTo(130,
            "«08:00-16:00» محتاج ٩٠px + الهامش — أرضية ٩٥ كانت بتقص أول رقم");
    }

    /// <summary>عمود «أسوأ خانة» في أعمار الديون: مبلغ + اسم الخانة.</summary>
    [Fact]
    public void Worst_bucket_column_fits_an_amount()
    {
        Floor(ByHeader(Load("PartyAgingView.xaml"), "أسوأ خانة")).Should().BeGreaterThanOrEqualTo(150,
            "«118,138.00» محتاج ٨٠px + الهامش — أرضية ١١٠ كانت بتعرض «118,13…»");
    }

    /// <summary>
    /// أعمدة مبالغ الميزانية (أصول · خصوم · حقوق ملكية · تدفق نقدي · مراكز تكلفة):
    /// الرقم الطويل كان بيظهر «12,396,5…» — رقم مقصوص في قايمة مالية.
    /// </summary>
    [Fact]
    public void Statement_amount_columns_fit_a_long_balance()
    {
        var amounts = Columns(Load("StatementsView.xaml"))
            .Where(column => ((string?)column.Attribute("Binding"))?.Contains("Amount", StringComparison.Ordinal) == true)
            .ToList();

        amounts.Should().HaveCount(5, "خمسة جداول في شاشة الميزانية بتعرض مبلغ");
        amounts.Should().OnlyContain(column => Floor(column) >= 150,
            "«12,396,595,509.00» محتاج ١١٢px + الهامش — أرضية ١١٠ كانت بتقص الرقم");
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
