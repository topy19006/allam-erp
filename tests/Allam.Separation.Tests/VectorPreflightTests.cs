using System.Xml.Linq;
using Allam.Separation.Vector;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// المتجه: القراءة والتقييم المسبق والتنظيف. المرجع بيرجّع تلات أحكام
/// (شغل مسطّح نضيف / محتاج تنظيف / استخدم سبوت-سي إم واي كي) مع نسبة ثقة.
/// </summary>
public sealed class VectorPreflightTests
{
    private static XDocument Svg(string body) => XDocument.Parse(
        "<svg xmlns='http://www.w3.org/2000/svg' width='100mm' height='120mm'>" + body + "</svg>");

    [Fact]
    public void شغل_مسطّح_نضيف_بيتقيّم_نضيف_بثقة_عالية()
    {
        var art = SvgVectorReader.Read(Svg(
            "<rect fill='#111111' width='10' height='10'/>" +
            "<path fill='#D05653' d='M0 0 L10 10'/>" +
            "<circle fill='#F2C200' r='5'/>" +
            "<polygon fill='#0A7A3C' points='0,0 1,1 2,0'/>"));

        var result = VectorPreflight.Analyze(art);

        Assert.Equal(4, art.DistinctFills);
        Assert.Equal(VectorVerdict.GoodFlatArtwork, result.Verdict);
        Assert.True(result.ConfidencePercent >= 90, $"الثقة {result.ConfidencePercent}٪");
    }

    [Fact]
    public void ألوان_متقاربة_بتخلي_الحكم_محتاج_تنظيف_والتنظيف_بيدمجهم()
    {
        var art = SvgVectorReader.Read(Svg(
            "<rect fill='#D05653' width='10' height='10'/>" +
            "<rect fill='#D0565A' width='10' height='10'/>" +
            "<rect fill='#D25856' width='10' height='10'/>" +
            "<rect fill='#111111' width='10' height='10'/>"));

        var result = VectorPreflight.Analyze(art);
        Assert.Equal(VectorVerdict.CleanupRecommended, result.Verdict);
        Assert.Equal(4, art.DistinctFills);

        var cleaned = VectorCleanup.Merge(art, tolerance: 24);
        Assert.Equal(2, cleaned.After);
        Assert.Equal(2, cleaned.Removed);
        Assert.Contains(cleaned.Palette, f => f.Color.Hex.Equals("#D05653", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void التوليرانس_صفر_مايغيّرش_حاجة()
    {
        var art = SvgVectorReader.Read(Svg(
            "<rect fill='#D05653' width='10' height='10'/>" +
            "<rect fill='#D0565A' width='10' height='10'/>"));

        var cleaned = VectorCleanup.Merge(art, tolerance: 0);
        Assert.Equal(2, cleaned.After);
        Assert.Empty(cleaned.Merges);
    }

    [Fact]
    public void التدرّج_أو_الصورة_النقطية_بترجّع_استخدم_سبوت_سي_إم_واي_كي()
    {
        var gradient = SvgVectorReader.Read(Svg(
            "<defs><linearGradient id='g'><stop offset='0' stop-color='#fff'/></linearGradient></defs>" +
            "<rect fill='url(#g)' width='10' height='10'/>"));
        Assert.Equal(VectorVerdict.UseSpotOrCmyk, VectorPreflight.Analyze(gradient).Verdict);

        var raster = SvgVectorReader.Read(Svg(
            "<rect fill='#111111' width='10' height='10'/>" +
            "<image href='x.png' width='10' height='10'/>"));
        Assert.Equal(VectorVerdict.UseSpotOrCmyk, VectorPreflight.Analyze(raster).Verdict);
    }

    [Fact]
    public void النص_غير_المحوّل_بيتقال_عليه_لازم_يتحوّل_مسارات()
    {
        var art = SvgVectorReader.Read(Svg(
            "<rect fill='#111111' width='10' height='10'/>" +
            "<text fill='#D05653'>SHOW</text>"));

        var result = VectorPreflight.Analyze(art);
        Assert.True(art.HasText);
        Assert.Equal(VectorVerdict.CleanupRecommended, result.Verdict);
        Assert.Contains(result.Reasons, r => r.Contains("نص"));
    }

    [Fact]
    public void ملف_مش_متجه_بيرجع_الفحص_مش_متاح()
    {
        // ملف فيه عناصر بس مفيش أي شكل متجه — يعني مفيش حاجة تتفصل.
        var art = SvgVectorReader.Read(Svg("<defs><linearGradient id='g'/></defs>"));
        art.ShapeCount = 0;
        var result = VectorPreflight.Analyze(art);
        Assert.Equal(VectorVerdict.Unavailable, result.Verdict);
        Assert.Equal(0, result.ConfidencePercent);
    }
}
