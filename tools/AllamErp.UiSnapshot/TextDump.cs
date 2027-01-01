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
///     x,y · المتاح · المطلوب للنص · الفرق (أو -) · الاتجاه · المحاذاة · الخط · الحجم · النص
///
/// **وحدة الفرق**: `45w` = قص بالعرض (TextBlock من غير لف، نص أطول من عرضه)،
/// `45h` = قص بالارتفاع (TextBlock بيلف، ارتفاعه المتاح أقل من اللي النص محتاجه).
/// من غير الوحدة الرقم مش بيقول حاجة: «clip 445» على فقرة ملفوفة كان عيب وهمي.
///
/// **العمود الأخير**: `onscreen` / `offscreen` — العنصر مركزه جوّه النافذة ولا برّاها.
/// اللي برّه الشاشة مالوش صورة تتأكد منها، فبيتعلّم مش بيتشال.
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
            var bounds = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            // عنصر ارتفاعه صفر ومش بيتكتب في الدامب: بنعدّه هنا عشان يبقى الحالة قابلة
            // للإثبات أو النفي من الهيدر، مش مجرد سطر فلتر محدش يعرف بيمسك إيه.
            var zeroHeight = 0;
            Collect(root, root, lines, bounds, ref zeroHeight);

            // «شافت كام من كام»: عدد الصفوف اللي مش مرسومة. بيتكتب في الهيدر عشان أي حد يقرا
            // الملف يعرف إن فيه صفوف مالها صورة تتأكد منها.
            var notRendered = lines.Count(l => l.EndsWith("\tnotrendered", StringComparison.Ordinal));
            lines.Insert(1, $"# notrendered: {notRendered}");
            lines.Insert(2, $"# zeroheight: {zeroHeight}");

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

    private static void Collect(DependencyObject node, Visual root, List<string> lines, Rect window, ref int zeroHeight)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);

            if (child is TextBlock block)
            {
                var text = TextOf(block);
                // ارتفاع صفر = مش مرسوم، حتى لو IsVisible = true. عنصر ارتفاعه صفر مالوش صورة
                // تتأكد منها، ولو عدّى هنا بيتحسب «مقصوص» أو «سليم» بالغلط — نفس عيلة
                // notrendered اللي #1087 قفلها من ناحية العرض.
                if (!string.IsNullOrWhiteSpace(text) && block.ActualWidth > 0 && block.IsVisible && block.ActualHeight <= 0)
                    zeroHeight++;

                if (!string.IsNullOrWhiteSpace(text) && block.ActualWidth > 0 && block.ActualHeight > 0 && block.IsVisible)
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

                    // القياس بوحدة واحدة بس مش هينفع: الـTextBlock اللي بيلف مش بيتقص بالعرض،
                    // بيتقص بالارتفاع. قبل كده كنا بنقيس العرض دايمًا، فكل فقرة ملفوفة كانت
                    // بتطلع «مقصوصة» برقم كبير — قايمة كاملة من العيوب الوهمية.
                    var wraps = block.TextWrapping != TextWrapping.NoWrap;
                    var natural = wraps
                        ? NaturalHeight(root, block, text, block.ActualWidth)
                        : NaturalWidth(root, block, text);
                    var actual = wraps ? block.ActualHeight : block.ActualWidth;
                    var unit = wraps ? "h" : "w";
                    var clip = natural > actual + 1.0 ? $"{natural - actual:0}{unit}" : "-";

                    lines.Add(string.Join('\t',
                        $"{x:0},{y:0}",
                        $"{actual:0.#}",
                        $"{natural:0.#}",
                        clip,
                        block.FlowDirection.ToString(),
                        block.TextAlignment.ToString(),
                        block.FontFamily.Source,
                        $"{block.FontSize:0.#}",
                        Visible(text),
                        RenderState(block, root, x, y, window),
                        $"{block.ActualHeight:0.#}"));
                }
            }
            // حقول التاريخ مش TextBlock: الـDatePicker بيرسم نصه في DatePickerTextBox،
            // فالدامب كان أعمى عن كل قيمة تاريخ في المنتج. بنقراها هنا بنفس شكل السطر.
            // العمود الثالث (المطلوب) = العرض المتاح: حقل الإدخال مالوش «عرض طبيعي» للنص،
            // وأي رقم فيه هيكون مخترع — فالقص بيتكتب '-' دايمًا.
            else if (child is System.Windows.Controls.Primitives.DatePickerTextBox dateBox
                     && !string.IsNullOrWhiteSpace(dateBox.Text)
                     && dateBox.ActualWidth > 0
                     && dateBox.IsVisible)
            {
                var dx = 0d;
                var dy = 0d;
                try
                {
                    var dp = dateBox.TransformToAncestor(root).Transform(new System.Windows.Point(0, 0));
                    dx = dp.X;
                    dy = dp.Y;
                }
                catch (InvalidOperationException)
                {
                }

                lines.Add(string.Join('\t',
                    $"{dx:0},{dy:0}",
                    $"{dateBox.ActualWidth:0.#}",
                    $"{dateBox.ActualWidth:0.#}",
                    "-",
                    dateBox.FlowDirection.ToString(),
                    "Left",
                    "DatePickerTextBox",
                    $"{dateBox.FontSize:0.#}",
                    Visible(dateBox.Text),
                    RenderState(dateBox, root, dx, dy, window),
                    $"{dateBox.ActualHeight:0.#}"));
            }

            Collect(child, root, lines, window, ref zeroHeight);
        }
    }

    /// <summary>
    /// العنصر مركزه جوّه النافذة ولا لأ. العنصر اللي برّه الشاشة بيبان في الـdump بقياس تخطيط سليم،
    /// بس مفيش صورة تقدر تتأكد منه — والكروب بيرجع خلفية أو حاجة تانية فوقه، فالواحد بيفسّره غلط.
    /// بنعلّمه بدل ما نشيله: وجوده برّه الشاشة معلومة في حد ذاتها (حاوية بتبني أطول من النافذة).
    /// </summary>
    /// <summary>
    /// حالة الرسم: `notrendered` / `offscreen` / `onscreen`.
    /// `notrendered`: العنصر متصلش بنافذة (حاوية افتراضية، DataGrid بيفرّغ صفوفه) — الدامب بيبلّغه
    /// بإحداثيات تخطيط، والكروب بيرجع خلفية أو عنصر تاني فوقه، فالواحد يفسّره «سليم» أو «مقصوص»
    /// غلط. الكروب الفاضي أسوأ من الصف الموسوم.
    /// </summary>
    private static string RenderState(FrameworkElement element, Visual root, double x, double y, Rect window)
    {
        if (!element.IsVisible
            || PresentationSource.FromVisual(element) is null
            || !element.IsDescendantOf(root))
            return "notrendered";

        return OnScreen(element, x, y, window) ? "onscreen" : "offscreen";
    }

    private static bool OnScreen(FrameworkElement block, double x, double y, Rect window)
    {
        var centerX = x + block.ActualWidth / 2;
        var centerY = y + block.ActualHeight / 2;
        return centerX >= window.Left && centerX <= window.Right
            && centerY >= window.Top && centerY <= window.Bottom;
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
    /// ارتفاع النص الطبيعي لو اتلف على العرض المتاح. الـTextBlock اللي بيلف بياخد ارتفاع محدود
    /// فبيتقص رأسيًا؛ عرضه سليم فمفيش فايدة من قياس العرض. الحشو بيتحسب لأن ActualHeight بيشمله.
    /// </summary>
    private static double NaturalHeight(Visual root, TextBlock block, string text, double width)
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
                VisualTreeHelper.GetDpi(root).PixelsPerDip)
            {
                MaxTextWidth = Math.Max(1, width),
                MaxTextHeight = double.PositiveInfinity,
                Trimming = TextTrimming.None
            };

            return formatted.Height + block.Padding.Top + block.Padding.Bottom;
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
