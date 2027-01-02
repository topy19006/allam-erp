using Allam.Separation.Core;
using Allam.Separation.Separation;
using Allam.Separation.Vector;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// راسم المتجه: الخطوة اللي كانت ناقصة بين قراءة SVG والفصل. الاختبارات هنا على
/// نفس معايير القبول الستة في مواصفة ١ يناير: ألوان مسطّحة بتطلع أحبار، تدرّج مرفوض،
/// خط ٠٫١ مم مايختفيش، المنحنيات ناعمة، ١٤ لون مرفوضة، والفيلم من المتجه أنضف من PNG.
/// </summary>
/// <summary>
/// الراسم بيدخل على نفس `ProcessSeparator.Separate`، والحالة الثابتة فيه (LastTrap/LastUnderbase/
/// LastFragments/LastHoles) مشتركة على مستوى العملية — فلازم يبقى في نفس مجموعة التيستات اللي
/// بتنادي Separate. من غير كده بيشتغل بالتوازي مع UnderbaseTests ويمسح تقريرها في نصها
/// (فشل عشوائي في CI: `OpaqueDesign_WithTheOpaqueSwitchOff` بـNullReference).
/// </summary>
[Collection("ProcessSeparator")]
public sealed class SvgRasterizerTests
{
    private const double Dpi = 720;
    private const double WidthMm = 100;

    private static SvgRenderOptions Options() => new(WidthMm, Dpi);

    private static SvgRenderResult Render(string body, double dpi = Dpi)
    {
        var doc = System.Xml.Linq.XDocument.Parse(
            "<svg xmlns='http://www.w3.org/2000/svg' width='100mm' height='100mm' viewBox='0 0 100 100'>"
            + body + "</svg>");
        return SvgRasterizer.Render(doc, new SvgRenderOptions(WidthMm, dpi));
    }

    private static SeparationOptions Vector() => new()
    {
        Process = SeparationProcess.VectorFlatArt,
        MaxColors = 8,
        Dpi = Dpi,
        PrintWidthMm = WidthMm,
    };

    // ١) ثلاثة ألوان مسطّحة ← ثلاثة أحبار بنفس الألوان
    [Fact]
    public void ثلاثة_ألوان_مسطّحة_بتطلع_ثلاثة_أحبار_بنفس_اللون()
    {
        var render = Render(
            "<rect fill='#D05653' x='0' y='0' width='30' height='100'/>" +
            "<rect fill='#F2C200' x='35' y='0' width='30' height='100'/>" +
            "<rect fill='#0A7A3C' x='70' y='0' width='30' height='100'/>");

        Assert.True(render.Ok, render.Message);
        var image = render.Image!;
        // العرض المطبوع × الدقة ÷ ٢٥٫٤ = بكسل الشبلونة.
        Assert.Equal((int)Math.Round(WidthMm / 25.4 * Dpi), image.Width);

        var channels = ProcessSeparator.Separate(image, Vector(), out _);
        var hexes = channels.Select(c => c.InkColor.Hex).OrderBy(h => h).ToArray();
        Assert.Contains("#D05653", hexes);
        Assert.Contains("#F2C200", hexes);
        Assert.Contains("#0A7A3C", hexes);
        Assert.Equal(3, channels.Count);
        Assert.All(channels, c => Assert.True(c.IsFlat, $"{c.Name} مش سادة"));
    }

    // ٢) التدرّج مرفوض برسالة، مش برسم ناقص
    [Fact]
    public void التدرّج_مرفوض_برسالة_واضحة_ومفيش_صورة()
    {
        var render = Render(
            "<defs><linearGradient id='g'><stop offset='0' stop-color='#000'/>" +
            "<stop offset='1' stop-color='#fff'/></linearGradient></defs>" +
            "<rect fill='url(#g)' width='100' height='100'/>");

        Assert.False(render.Ok);
        Assert.Null(render.Image);
        Assert.Contains(render.Problems, p => p.Contains("تدرّج"));
    }

    [Fact]
    public void الصورة_النقطية_والنص_والقص_والفلتر_كلهم_مرفوضين_بالاسم()
    {
        Assert.Contains(Render("<image href='a.png' width='10' height='10'/>").Problems, p => p.Contains("نقطية"));
        Assert.Contains(Render("<text x='0' y='0'>A</text>").Problems, p => p.Contains("نص"));
        Assert.Contains(Render("<g clip-path='url(#c)'><rect width='1' height='1'/></g>").Problems,
            p => p.Contains("قص") || p.Contains("قناع"));
        Assert.Contains(Render("<rect width='9' height='9' filter='url(#f)'/>").Problems, p => p.Contains("فلتر"));
        Assert.Contains(Render("<rect width='9' height='9' opacity='0.5'/>").Problems, p => p.Contains("شفافية"));
    }

    // ٣) الخط الرفيع ٠٫١ مم مايختفيش في الفيلم
    [Fact]
    public void خط_عُشر_مم_بيظهر_في_الفيلم_مش_بيتاكل()
    {
        // الخط لوحده مساحته ٠٫٠٨٪ من التصميم — أقل من حد النشر ٠٫٥٪، فبينزل مع حبره.
        // عشان كده التصميم فيه شكل بنفس اللون + الخط: المطلوب إن الخط يفضل في نفس القناع.
        var render = Render(
            "<rect fill='#FFFFFF' width='100' height='100'/>" +
            "<rect fill='#111111' x='5' y='5' width='30' height='30'/>" +
            "<line x1='10' y1='60' x2='90' y2='60' stroke='#111111' stroke-width='0.1'/>");

        Assert.True(render.Ok, render.Message);
        var image = render.Image!;
        var channels = ProcessSeparator.Separate(image, Vector(), out _);
        var black = channels.FirstOrDefault(c => c.InkColor.Hex == "#111111");
        Assert.NotNull(black);

        // صف الخط: لازم يكون عليه حبر بطول الخط كله تقريبًا.
        var y = (int)Math.Round(60 / 100.0 * image.Height);
        var inked = 0;
        for (var x = 0; x < image.Width; x++)
            if (black!.Coverage.Data[y * black.Coverage.Width + x] > 128) inked++;
        var expected = (int)Math.Round(80 / 100.0 * image.Width);
        Assert.True(inked >= expected * 0.95, $"الخط ظهر في {inked} بكسل من {expected} — بيتاكل");
    }

    // ٤) المنحنيات ناعمة عند ٧٢٠: مساحة الدايرة مضبوطة والحد مقطوع ومش مكسور
    [Fact]
    public void الدايرة_بتطلع_ناعمة_عند_٧٢٠_دي_بي_آي()
    {
        var render = Render("<circle cx='50' cy='50' r='30' fill='#111111'/>");
        Assert.True(render.Ok, render.Message);
        var image = render.Image!;

        var inked = 0L;
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
            if (image.GetRgb(x, y).R < 128) inked++;

        // مساحة الدايرة: الحد لازم يقع عند تغطية ٥٠٪، فالمساحة لازم تطابق πr² بفارق صغير.
        var radius = 30 / 100.0 * image.Width;
        var expected = Math.PI * radius * radius;
        var error = Math.Abs(inked - expected) / expected;
        Assert.True(error < 0.01, $"مساحة الدايرة غلط {error:P2} — الحد مش على ٥٠٪ تغطية");

        // الحد مقطوع مش مكسور: كل نقطة على المحيط لازم يكون عليها حبر.
        var centre = image.Width / 2.0;
        for (var step = 0; step < 720; step++)
        {
            var angle = step * Math.PI / 360;
            var x = (int)Math.Round(centre + Math.Cos(angle) * radius * 0.98);
            var y = (int)Math.Round(centre + Math.Sin(angle) * radius * 0.98);
            Assert.True(image.GetRgb(x, y).R < 128, $"الحد مكسور عند {step}°");
        }
    }

    // ٦ب) الميزانية: مقاس كبير بينزل الدقة لوحده وكتب السبب — مش رفض على المستخدم
    [Fact]
    public void المقاس_الكبير_بينزل_الدقة_بخطوات_وبيكتب_السبب()
    {
        var doc = System.Xml.Linq.XDocument.Parse(
            "<svg xmlns='http://www.w3.org/2000/svg' width='280mm' height='300mm' viewBox='0 0 280 300'>"
            + "<rect fill='#C0392B' width='280' height='300'/></svg>");

        // ٢٨٠ مم على ٧٢٠ = ٦٧ مليون بكسل؛ الميزانية هنا ٢٠ مليون فالمفروض ينزل.
        var render = SvgRasterizer.Render(doc,
            new SvgRenderOptions(280, 720) { MaxPixels = 20_000_000 });

        Assert.True(render.Ok, render.Message);
        Assert.True(render.EffectiveDpi < 720, $"الدقة فضلت {render.EffectiveDpi}");
        Assert.Equal((int)Math.Round(280 / 25.4 * render.EffectiveDpi), render.Image!.Width);
        Assert.Contains(render.Notes, n => n.Contains("المقاس كبير") && n.Contains("دي بي آي"));
    }

    // ٦ج) الأرضية البيضا: مفتاح صريح — بيضيف فيلم على القماش الغامق، ومش بيظهر على الفاتح
    [Fact]
    public void الأرضية_البيضا_بتضيف_فيلم_على_القماش_الغامق_بس()
    {
        var render = Render(
            "<rect fill='#FFFFFF' width='100' height='100'/>" +
            "<polygon fill='#C0392B' points='20,20 80,20 80,80 20,80'/>");
        Assert.True(render.Ok, render.Message);

        var dark = Vector();
        dark.GarmentColor = new Rgb(20, 20, 20);
        dark.GarmentKnown = true;
        dark.Underbase.AutoFromTransparency = true;   // المفتاح اللي في الشاشة
        dark.Underbase.AutoFromOpaque = true;
        var withUnderbase = ProcessSeparator.Separate(render.Image!, dark, out _);

        var darkNoUnderbase = Vector();
        darkNoUnderbase.GarmentColor = new Rgb(20, 20, 20);
        darkNoUnderbase.GarmentKnown = true;
        darkNoUnderbase.Underbase.AutoFromTransparency = false;   // المفتاح مقفول
        darkNoUnderbase.Underbase.AutoFromOpaque = false;
        darkNoUnderbase.Underbase.Solid = false;
        var withoutUnderbase = ProcessSeparator.Separate(render.Image!, darkNoUnderbase, out _);

        Assert.True(withUnderbase.Count > withoutUnderbase.Count,
            $"المفتاح مازادش فيلم: {withoutUnderbase.Count} ← {withUnderbase.Count}");
        Assert.Contains(withUnderbase, c => c.Kind == ChannelKind.Underbase);

        // على قماش فاتح مفيش أرضية — الأبيض مش بيبان عليه.
        var light = Vector();
        light.Underbase.AutoFromTransparency = true;
        light.Underbase.AutoFromOpaque = true;
        var onLight = ProcessSeparator.Separate(render.Image!, light, out _);
        Assert.DoesNotContain(onLight, c => c.Kind == ChannelKind.Underbase);
    }

    // ٥) ١٤ لون ← رفض بعدد الألوان
    [Fact]
    public void أربعتاشر_لون_مرفوض_بعددهم()
    {
        var body = "";
        for (var i = 0; i < 14; i++)
            body += $"<rect fill='#{(i * 17):X2}{(255 - i * 11):X2}{(i * 7 + 40):X2}' x='{i * 7}' y='0' width='6' height='50'/>";

        var render = Render(body);
        Assert.False(render.Ok);
        Assert.Contains(render.Problems, p => p.Contains("14") && p.Contains("لون"));
    }

    // ٦) نفس التصميم: المتجه أنضف من PNG بنفس المقاس
    [Fact]
    public void الفيلم_من_المتجه_أنضف_على_الحواف_من_النسخة_النقطية()
    {
        const string artwork =
            "<rect fill='#FFFFFF' width='100' height='100'/>" +
            "<polygon fill='#C0392B' points='10,10 90,30 80,90 20,70'/>";

        var vector = Render(artwork);
        Assert.True(vector.Ok, vector.Message);

        // نسخة PNG كما تُصدَّر من برنامج الرسم: ٣٠٠ دي بي آي، بعدين المحرك بيكبّرها
        // لشبكة الفيلم ٧٢٠ — وده اللي بياكل حِدّة الحواف.
        var png = Render(artwork, dpi: 300);
        Assert.True(png.Ok, png.Message);
        var upscaled = Upscale(png.Image!, vector.Image!.Width, vector.Image.Height);

        var vectorBand = BlendBand(vector.Image!);
        var pngBand = BlendBand(upscaled);
        Assert.True(vectorBand < pngBand,
            $"حواف المتجه أوسع من النقطية: متجه {vectorBand:0.00} بكسل مقابل نقطي {pngBand:0.00}");
    }

    /// <summary>متوسط عرض شريط الألوان المخلوطة على الحواف (بكسل) — مقياس حِدّة الحافة.</summary>
    private static double BlendBand(PixelBuffer image)
    {
        // الألوان المسطّحة في التصميم: أبيض وأحمر. أي لون بينهم = بكسل حافة مخلوط.
        var total = 0L;
        var blend = 0L;
        for (var y = 0; y < image.Height; y += 3)
        for (var x = 0; x < image.Width; x += 3)
        {
            var c = image.GetRgb(x, y);
            var nearWhite = c.R > 240 && c.G > 240 && c.B > 240;
            var nearRed = Math.Abs(c.R - 0xC0) < 12 && Math.Abs(c.G - 0x39) < 12 && Math.Abs(c.B - 0x2B) < 12;
            total++;
            if (!nearWhite && !nearRed) blend++;
        }

        if (blend == 0) return 0;
        // الشريط المخلوط بيلف الحافة: الطول ≈ محيط الشكل، فالعدد ÷ الطول = العرض بالبكسل.
        var perimeter = 4 * Math.Sqrt(total);
        return blend / perimeter;
    }

    /// <summary>تكبير خطّي — نفس اللي بيعمله المحرك للقناع (Mask.Resize) لما الصورة أصغر من الفيلم.</summary>
    private static PixelBuffer Upscale(PixelBuffer source, int width, int height)
    {
        var target = new PixelBuffer(width, height, source.Dpi);
        for (var y = 0; y < height; y++)
        {
            var fy = y * (source.Height - 1.0) / Math.Max(1, height - 1);
            var y0 = (int)Math.Floor(fy);
            var y1 = Math.Min(source.Height - 1, y0 + 1);
            var wy = fy - y0;
            for (var x = 0; x < width; x++)
            {
                var fx = x * (source.Width - 1.0) / Math.Max(1, width - 1);
                var x0 = (int)Math.Floor(fx);
                var x1 = Math.Min(source.Width - 1, x0 + 1);
                var wx = fx - x0;

                var top = Mix(source.GetRgb(x0, y0), source.GetRgb(x1, y0), wx);
                var bottom = Mix(source.GetRgb(x0, y1), source.GetRgb(x1, y1), wx);
                target.SetRgb(x, y, Mix(top, bottom, wy));
            }
        }

        return target;

        static Rgb Mix(Rgb a, Rgb b, double t) => new(
            (byte)Math.Clamp(Math.Round(a.R + (b.R - a.R) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(a.G + (b.G - a.G) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(a.B + (b.B - a.B) * t), 0, 255));
    }
}
