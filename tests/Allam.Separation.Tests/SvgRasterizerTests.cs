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
    public void خط_٠٫١_مم_بيظهر_في_الفيلم_مش_بيتاكل()
    {
        // خط أفقي بسمك ٠٫١ مم على ١٠٠ مم عرض — أرفع حاجة بيستخدمها محمد في الشغل.
        var render = Render(
            "<rect fill='#FFFFFF' width='100' height='100'/>" +
            "<line x1='10' y1='50' x2='90' y2='50' stroke='#111111' stroke-width='0.1'/>");

        Assert.True(render.Ok, render.Message);
        var image = render.Image!;
        var channels = ProcessSeparator.Separate(image, Vector(), out _);
        var black = channels.FirstOrDefault(c => c.InkColor.Hex == "#111111");
        Assert.NotNull(black);

        // عدد البكسلات اللي عليها حبر في صف الخط لازم يغطي عرض الخط كله تقريبًا.
        var y = (int)Math.Round(50 / 100.0 * image.Height);
        var row = 0;
        for (var x = 0; x < image.Width; x++)
            if (black!.Coverage.Data[y * black.Coverage.Width + x] > 128) row++;
        var expected = (int)Math.Round(80 / 100.0 * image.Width);
        Assert.True(row >= expected * 0.95, $"الخط ظهر في {row} بكسل من {expected} — بيتاكل");
    }

    // ٤) المنحنيات ناعمة: قطر الدايرة ثابت في كل الاتجاهات بفارق أقل من بكسل
    [Fact]
    public void الدايرة_بتطلع_ناعمة_عند_٧٢٠_دي_بي_آي()
    {
        var render = Render("<circle cx='50' cy='50' r='30' fill='#111111'/>");
        Assert.True(render.Ok, render.Message);
        var image = render.Image!;
        var centreX = image.Width / 2.0;
        var centreY = image.Height / 2.0;
        var expected = 30 / 100.0 * image.Width;
        var radii = new List<double>();
        for (var step = 0; step < 16; step++)
        {
            var angle = step * Math.PI / 8;
            var dx = Math.Cos(angle);
            var dy = Math.Sin(angle);
            var r = 0.0;
            for (var t = expected * 0.8; t < expected * 1.2; t += 0.25)
            {
                var x = (int)Math.Round(centreX + dx * t);
                var y = (int)Math.Round(centreY + dy * t);
                if (x < 0 || y < 0 || x >= image.Width || y >= image.Height) break;
                var c = image.GetRgb(x, y);
                if (c.R > 200) break; // خرج من الحبر (الأرضية بيضا)
                r = t;
            }

            radii.Add(r);
        }

        var spread = radii.Max() - radii.Min();
        Assert.True(spread <= 1.0, $"نصف القطر اختلف {spread:0.00} بكسل — الحدود متكسّرة");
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

    private static PixelBuffer Upscale(PixelBuffer source, int width, int height)
    {
        var target = new PixelBuffer(width, height, source.Dpi);
        for (var y = 0; y < height; y++)
        {
            var sy = Math.Clamp((int)Math.Round(y * (source.Height - 1.0) / Math.Max(1, height - 1)), 0, source.Height - 1);
            for (var x = 0; x < width; x++)
            {
                var sx = Math.Clamp((int)Math.Round(x * (source.Width - 1.0) / Math.Max(1, width - 1)), 0, source.Width - 1);
                target.SetRgb(x, y, source.GetRgb(sx, sy));
            }
        }

        return target;
    }
}
