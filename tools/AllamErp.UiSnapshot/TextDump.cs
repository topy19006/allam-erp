using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AllamErp.UiSnapshot;

/// <summary>
/// بيكتب جنب كل لقطة ملف `<اسم اللقطة>.text.txt` فيه سطر لكل TextBlock ظاهر:
///
///     x,y · العرض المتاح · العرض المطلوب للنص · الفرق (أو -) · الاتجاه · المحاذاة · الخط · الحجم · النص
///
/// ليه؟ الصورة بتقول «فيه حاجة غلط»، والنص بيقول «إيه هي». الحاجة اللي بيدوّر عليها:
///
/// ١) **الشكل**: المحارف اللي مش بتترسم (فواصل عربية ٬/٫، مسافة غير فاصلة، حروف عزل الاتجاه)
///    بتتكتب `\uXXXX` — فـ«336 500.00» بتبان `336\u00A0500.00` و«6.983.40» بتبان `6\u066C983\u066B40`.
///    من غير كده الفرق بين فاصلة سليمة وفاصل عربي مش بيبان في ملف نصي.
///
/// ٢) **القص**: WPF **مش** بيغيّر TextBlock.Text لما يقص أو يقصّص — النص بيفضل كامل والبكسلات بس
///    هي اللي بتتقص. فمفيش طريقة تعرف من النص إن رقم اتقص. عشان كده بنقيس عرض النص الطبيعي
///    بنفس الخط والحجم ونقارنه بالعرض المتاح: فرق موجب = المستخدم شايف جزء من النص بس،
///    زي «61,200.00» اللي بتظهر «200.00».
///
/// المستهلك: scripts/text-clip-audit.py
/// </summary>
internal static class TextDump
{
    /// <summary>يكتب الـdump جنب اللقطة. عمره ما بيرمي استثناء — اللقطة نفسها أهم.</summary>
    public static void WriteBeside(string imagePath)
    {
        try
        {
            var root = PickRoot();
            if (root is null) return;

            var lines = new List<string> { $"# window: {Describe(root)}" };
            Collect(root, root, lines);

            File.WriteAllLines(Path.ChangeExtension(imagePath, ".text.txt"), lines, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(Path.ChangeExtension(imagePath, ".log"),
                    $"{DateTime.Now:HH:mm:ss.fff} text dump failed: {ex.Message}{Environment.NewLine}");
            }
            catch
            {
                // مفيش لوج، مفيش مشكلة — اللقطة اتحفظت.
            }
        }
    }

    /// <summary>
    /// النافذة اللي بترسم دلوقتي. الأداة بترسم نوافذ فعلية (وبعضها offscreen)، فبنختار
    /// النشطة الأولى، وبعدها الأكبر مساحة. لو مفيش ولا نافذة، مفيش dump.
    /// </summary>
    private static Window? PickRoot()
    {
        // مؤهّل بالكامل عن قصد: جوه namespace AllamErp.UiSnapshot الاسم Application بيتحل
        // لـAllamErp.Application (namespace شقيق) مش لـSystem.Windows.Application.
        var windows = System.Windows.Application.Current?.Windows;
        if (windows is null) return null;

        Window? best = null;
        var bestScore = double.MinValue;
        foreach (Window window in windows)
        {
            if (window.ActualWidth < 100 || window.ActualHeight < 100) continue;

            var score = window.ActualWidth * window.ActualHeight + (window.IsActive ? 1_000_000d : 0d);
            if (score <= bestScore) continue;

            best = window;
            bestScore = score;
        }

        return best;
    }

    private static string Describe(Window window)
    {
        var title = string.IsNullOrWhiteSpace(window.Title) ? "(بدون عنوان)" : window.Title;
        return $"{title} {window.ActualWidth:0}x{window.ActualHeight:0}";
    }

    private static void Collect(DependencyObject node, Visual root, List<string> lines)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);

            if (child is TextBlock block)
            {
                var text = TextOf(block);
                if (!string.IsNullOrWhiteSpace(text) && block.ActualWidth > 0)
                {
                    var x = 0d;
                    var y = 0d;
                    try
                    {
                        var point = block.TransformToAncestor(root).Transform(new System.Windows.Point(0, 0));
                        x = point.X;
                        y = point.Y;
                    }
                    catch (InvalidOperationException)
                    {
                        // مش جوه الشجرة اللي بترسم — الإحداثيات تفضل صفر، والنص أهم.
                    }

                    var natural = NaturalWidth(root, block, text);
                    var actual = block.ActualWidth;
                    var clip = natural > actual + 1.0 ? $"{natural - actual:0}" : "-";

                    lines.Add(string.Join('\t',
                        $"{x:0},{y:0}",
                        $"{actual:0.#}",
                        $"{natural:0.#}",
                        clip,
                        block.FlowDirection.ToString(),
                        block.TextAlignment.ToString(),
                        block.FontFamily.Source,
                        $"{block.FontSize:0.#}",
                        Visible(text)));
                }
            }

            Collect(child, root, lines);
        }
    }

    /// <summary>نص الـTextBlock سواء كان Text مباشر أو Runs جوّاه (كارت «المقدر/الفعلي» بيستخدم Runs).</summary>
    private static string TextOf(TextBlock block)
    {
        if (!string.IsNullOrEmpty(block.Text)) return block.Text;
        if (block.Inlines.Count == 0) return string.Empty;

        var builder = new StringBuilder();
        foreach (var inline in block.Inlines)
        {
            if (inline is Run run) builder.Append(run.Text);
        }

        return builder.ToString();
    }

    /// <summary>
    /// عرض النص الطبيعي بنفس الخط والحجم. لو أكبر من العرض المتاح يبقى النص بيتقص
    /// (قص أو تقصيص) — وده اللي بيخلي رقم يبان جزء منه بس زي «200.00» بدل «61,200.00».
    /// </summary>
    private static double NaturalWidth(Visual root, TextBlock block, string text)
    {
        try
        {
            var typeface = new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch);
            var formatted = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                block.FontSize,
                Brushes.Black,
                VisualTreeHelper.GetDpi(root).PixelsPerDip);

            return formatted.WidthIncludingTrailingWhitespace;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>
    /// محارف الاتجاه والفواصل العربية والمسافة غير الفاصلة بتتكتب \uXXXX — هي اللي بتخفي العيب.
    /// </summary>
    private static string Visible(string text)
    {
        var builder = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            var hidden = ch < ' '
                || ch == '\u00A0'
                || (ch >= '\u2000' && ch <= '\u206F')
                || ch == '\uFEFF'
                || ch == '\u060C' || ch == '\u061B' || ch == '\u061F'
                || ch == '\u066B' || ch == '\u066C' || ch == '\u06D4';

            if (hidden) builder.Append("\\u").Append(((int)ch).ToString("X4"));
            else builder.Append(ch);
        }

        return builder.ToString();
    }
}
