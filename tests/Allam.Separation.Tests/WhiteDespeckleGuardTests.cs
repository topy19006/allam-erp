using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// قفل قاعدة الأمان: القناة البيضا **مبتتنضفش تلقائيًا أبدًا**. على التصاميم قليلة الدقة
/// (٦٧ DPI مثلاً) سكتة الحرف الأبيض الرفيع أصغر من حد التنضيف، والتنضيف التلقائي مسح
/// ١٥٫٤٪ من حروف تصميم قبل كده. التنضيف بيشتغل على باقي القنوات زي ما هو.
/// </summary>
public class WhiteDespeckleGuardTests
{
    private static Mask GlyphMask(int smallBlobs)
    {
        var mask = new Mask(300, 640);
        // بلوك كبير: مساحة الشكل نفسها.
        for (int y = 20; y < 140; y++)
            for (int x = 20; x < 140; x++)
                mask.Data[y * 300 + x] = 255;

        // حروف/هايلايتس رفيعة: ٣×٣ بكسل — أصغر من أي حد تنضيف واقعي.
        for (int i = 0; i < smallBlobs; i++)
        {
            int cx = 20 + (i % 12) * 20;
            int cy = 180 + (i / 12) * 20;
            for (int y = cy; y < cy + 3 && y < mask.Height; y++)
                for (int x = cx; x < cx + 3 && x < mask.Width; x++)
                    mask.Data[y * 300 + x] = 255;
        }

        return mask;
    }

    [Fact]
    public void The_white_channel_keeps_every_glyph()
    {
        var white = new SeparationChannel
        {
            Name = "White",
            InkColor = Rgb.White,
            Kind = ChannelKind.White,
            Coverage = GlyphMask(250),
        };
        long before = white.Coverage.CountNonZero();

        var options = new SeparationOptions();
        var warnings = new List<SeparationWarning>();
        int removed = InkChannelBuilder.Despeckle(new List<SeparationChannel> { white }, options, 600, warnings);

        Assert.Equal(0, removed);
        Assert.Equal(before, white.Coverage.CountNonZero());
        // وبتحذّر إن التفاصيل الرفيعة كتير على الدقة دي — قرار المشغّل مش قرار آلي.
        Assert.Contains(warnings, w => w.Code == "WHITE_DETAIL_COMPONENTS");
    }

    [Fact]
    public void A_colour_channel_is_still_despeckled()
    {
        var red = new SeparationChannel
        {
            Name = "Red",
            InkColor = new Rgb(220, 40, 40),
            Kind = ChannelKind.Color,
            Coverage = GlyphMask(250),
        };
        long before = red.Coverage.CountNonZero();

        var options = new SeparationOptions();
        var warnings = new List<SeparationWarning>();
        int removed = InkChannelBuilder.Despeckle(new List<SeparationChannel> { red }, options, 600, warnings);

        Assert.True(removed > 0);
        Assert.True(red.Coverage.CountNonZero() < before);
        // البلوك الكبير فضل زي ما هو: التنضيف شال الشظايا بس.
        Assert.True(red.Coverage.CountNonZero() >= 120 * 120);
    }

}
