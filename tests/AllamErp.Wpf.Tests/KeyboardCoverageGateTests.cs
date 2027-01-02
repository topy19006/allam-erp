using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابات الكيبورد اللي كانت ناقصة: العيوب دي عاشت لأن مفيش حاجة بتحرسها.
/// <para>
/// <b>١) لوحة جوه شاشة بلا كيبورد:</b> الستارة بتمنع الماوس بس، والكيبورد بيفضل ماشي على
/// الشاشة اللي وراها — و`Esc` بيروح للشل (اللي معناه «رجوع») فيطلّع المستخدم من الشاشة.
/// كل <c>Grid</c> بـ<c>OverlayBrush</c> في شاشة لازم يكون متوصّل بـ<c>OverlayDialog</c>.
/// </para>
/// <para>
/// <b>٢) خلية جدول بتتعدّل:</b> <c>TableKeyboard</c> بياخد <c>Enter</c> و<c>Home/End</c> على
/// مستوى الجدول. لو ماسابش الخلية اللي بتتعدّل، التعديل مايتثبّتش من الكيبورد.
/// </para>
/// <para>
/// <b>٣) كومبو مقفول:</b> <c>Enter</c> عليه لازم يفتح القايمة — من غير كده بيروح للزر
/// الافتراضي في الديالوج ويحفظ الفورم قبل ما المستخدم يختار.
/// </para>
/// <para>
/// <b>٤) نافذة التركيز بيبدأ فيها على زر:</b> لو أول عنصر بيتاخد عليه تركيز في النافذة زرار،
/// أول <c>Enter</c> بينفّذ الزرار ده — كان بيطلع واتساب، وبيبعت طلب تحديث، ويصغّر الرسمة.
/// لازم <c>FocusManager.FocusedElement</c> يحدد البداية.
/// </para>
/// الحد الأمين: ده فحص ساكن على XAML والكود. مايشتغلش البرنامج ولا بيقيس إحساس المستخدم —
/// بس بيمنع رجوع الأربع عيوب دي بذاتها.
/// </summary>
public sealed class KeyboardCoverageGateTests
{
    /// <summary>النوافذ اللي التركيز على زرار فيها مقصود، بسبب مكتوب.</summary>
    private static readonly Dictionary<string, string> ButtonFirstByDesign = new(StringComparer.Ordinal)
    {
        ["LoginWindow.xaml"] = "أزرار شريط العنوان بتتسبق كل حاجة، والشاشة مستثناة من شغل التركيز",
        ["ActivationWindow.xaml"] = "نفس السبب — شريط عنوان مخصص",
        ["ConfirmDialog.xaml"] = "تأكيد: التركيز بيتحدد في الكود (خطر ⇒ «إلغاء») — عمدًا",
        ["RecoveryCodeWindow.xaml"] = "كود الاسترجاع بيتعرض مرة واحدة، والتركيز على «نسخ» عمدًا"
    };

    /// <summary>الأنواع اللي بتاخد التركيز — بنفس ترتيب الظهور في الملف.</summary>
    private static readonly HashSet<string> Focusable = new(StringComparer.Ordinal)
    {
        "Button", "ToggleButton", "RepeatButton", "TextBox", "PasswordBox", "ComboBox",
        "DatePicker", "CheckBox", "RadioButton", "ListBox", "ListView", "DataGrid",
        "TabControl", "Slider"
    };

    [Fact]
    public void Every_in_screen_overlay_panel_is_wired_to_the_keyboard()
    {
        var offenders = new List<string>();

        foreach (var file in XamlFiles().Where(IsScreen))
        {
            var xaml = File.ReadAllText(file);
            foreach (Match panel in Regex.Matches(xaml, "<Grid\\b[^>]*OverlayBrush[^>]*>", RegexOptions.Singleline))
            {
                var tag = panel.Value;
                if (tag.Contains("OverlayDialog.IsOpen", StringComparison.Ordinal) &&
                    tag.Contains("OverlayDialog.CancelCommand", StringComparison.Ordinal)) continue;

                offenders.Add($"{Relative(file)} (سطر {LineOf(xaml, panel.Index)})");
            }
        }

        offenders.Should().BeEmpty(
            "لوحة جوه شاشة (Grid بستارة OverlayBrush) لازم تتوصّل بـui:OverlayDialog: "
            + "IsOpen + CancelCommand (وConfirmCommand لو ليها تأكيد). من غيرها Tab بيلف في الشاشة اللي "
            + "وراها وEsc بيطلّع المستخدم من الشاشة كلها بدل ما يقفل اللوحة. اللوحات دي مش متوصّلة: "
            + string.Join(" · ", offenders));
    }

    [Fact]
    public void Table_keyboard_leaves_a_cell_that_is_being_edited_to_the_grid()
    {
        var text = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Controls", "TableKeyboard.cs"));

        var handler = Regex.Match(text,
            "private static void OnPreviewKeyDown\\(object sender, KeyEventArgs e\\)[\\s\\S]*?switch \\(e\\.Key\\)");
        handler.Success.Should().BeTrue("مفيش OnPreviewKeyDown بالشكل المتوقع في TableKeyboard.cs");

        handler.Value.Should().Contain("IsEditingACell()",
            "الحماية لازم تكون **قبل** الـswitch: لو Enter في خلية بتتعدّل اتاخد بالـHandled، "
            + "الجدول عمره ما هيثبّت التعديل، وHome/End بيقفزوا صفوف بدل ما ينقلوا المؤشر جوه النص");
    }

    [Fact]
    public void Enter_on_a_closed_combo_opens_the_list_instead_of_the_default_button()
    {
        var app = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "App.xaml.cs"));
        app.Should().Contain("ComboKeys.Install(",
            "السلوك لازم يتركّب مرة واحدة عند بداية التشغيل — زي ImplicitMotion.Install");

        var combo = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Controls", "DialogKeyboard.cs"));
        combo.Should().Contain("Key.Enter", "ComboKeys بيتعامل مع Enter");
        combo.Should().Contain("IsDropDownOpen = true",
            "Enter على كومبو مقفول بيفتح القايمة — من غير كده بيروح للزر الافتراضي ويحفظ الفورم");
    }

    [Fact]
    public void Windows_do_not_start_with_focus_on_a_button()
    {
        var offenders = new List<string>();

        foreach (var file in XamlFiles().Where(IsWindow))
        {
            var name = Path.GetFileName(file);
            if (ButtonFirstByDesign.ContainsKey(name)) continue;

            var xaml = File.ReadAllText(file);
            if (xaml.Contains("FocusManager.FocusedElement", StringComparison.Ordinal)) continue;

            var first = FirstFocusable(xaml);
            if (!string.Equals(first, "Button", StringComparison.Ordinal)) continue;

            offenders.Add(name);
        }

        offenders.Should().BeEmpty(
            "أول عنصر بياخد تركيز في النافذة زرار ⇒ أول Enter بينفّذ الزرار ده من غير ما المستخدم "
            + "يطلبه (كان بيطلّع واتساب، بيبعت طلب تحديث، بيصغّر الرسمة). حدّد البداية بـ"
            + "FocusManager.FocusedElement، أو سجّل النافذة في ButtonFirstByDesign بسبب. النوافذ دي "
            + "لسه بتبدأ على زرار: " + string.Join(" · ", offenders));
    }

    // ===== مساعدات =====

    private static bool IsWindow(string file) => File.ReadAllText(file).Contains("<Window", StringComparison.Ordinal);

    private static bool IsScreen(string file) =>
        file.Contains(Path.DirectorySeparatorChar + "Screens" + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>أول نوع بيتاخد عليه تركيز بالترتيب اللي في الملف (بيتجاهل TabIndex — حد أمين).</summary>
    private static string? FirstFocusable(string xaml)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xaml);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        foreach (var element in document.Descendants())
        {
            if (!Focusable.Contains(element.Name.LocalName)) continue;
            if (IsFalse(element, "IsTabStop") || IsFalse(element, "Focusable")) continue;
            if (string.Equals((string?)element.Attribute("Visibility"), "Collapsed", StringComparison.Ordinal)) continue;
            return element.Name.LocalName;
        }

        return null;
    }

    private static bool IsFalse(XElement element, string attribute) =>
        string.Equals((string?)element.Attribute(attribute), "False", StringComparison.OrdinalIgnoreCase);

    private static int LineOf(string text, int index) => text.Take(index).Count(c => c == '\n') + 1;

    private static string Relative(string file) => Path.GetRelativePath(SourceRoot(), file);

    private static IEnumerable<string> XamlFiles()
    {
        var root = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf");
        return Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal);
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
