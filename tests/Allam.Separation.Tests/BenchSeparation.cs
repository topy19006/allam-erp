using System.Diagnostics;
using System.Text;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Import;
using Allam.Separation.Separation;
using Xunit;
using Xunit.Abstractions;

namespace Allam.Separation.Tests;

/// <summary>
/// قياس محرك الفصل على الحالات الحقيقية والصعبة: الزمن، عدد القنوات، القنوات الفاضية،
/// درجة التقييم الذاتي، أقل تطابق لقناة، وعدد الشظايا. السطور بتطلع BENCH عشان تتقرا من مخرجات الاختبار.
/// </summary>
public sealed class BenchSeparation
{
    private readonly ITestOutputHelper _out;

    public BenchSeparation(ITestOutputHelper output) => _out = output;

    private static SeparationOptions Options(double dpi, int channels = 7, bool underbase = true) => new()
    {
        Dpi = dpi,
        TargetChannelCount = channels,
        Garment = { Color = new Rgb(18, 18, 28) },
        Underbase = { Enabled = underbase, AmountMm = 1.0 },
    };

    private void Run(string name, PixelBuffer image, SeparationOptions options)
    {
        try
        {
            RunCore(name, image, options);
        }
        catch (Exception ex)
        {
            _out.WriteLine($"BENCH {name} EXCEPTION {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void RunCore(string name, PixelBuffer image, SeparationOptions options)
    {
        var engine = new SeparationEngine();
        var sw = Stopwatch.StartNew();
        var result = engine.Separate(image, options);
        sw.Stop();

        var channels = result.Channels.Count;
        var empty = result.Channels.Count(c => c.InkedPixels == 0);
        var quality = result.Quality;
        var score = quality?.OverallScore ?? double.NaN;
        var worstMatch = quality is null
            ? double.NaN
            : quality.Channels.Where(c => c.Kind != ChannelKind.Underbase)
                .Select(c => c.MatchPercent).DefaultIfEmpty(double.NaN).Min();
        var specks = quality?.Channels.Sum(c => c.SpeckCount) ?? -1;
        var components = quality?.Channels.Sum(c => c.ComponentCount) ?? -1;
        var errors = result.Warnings.Count(w => w.Severity == WarningSeverity.Error);

        if (quality is not null)
        {
            foreach (var c in quality.Channels)
                _out.WriteLine($"BENCHCH {name} channel={c.Name} kind={c.Kind} area%={c.AreaPercent:0.00} " +
                               $"ref%={c.ReferencePercent:0.00} match%={c.MatchPercent:0.0} comps={c.ComponentCount} " +
                               $"speck={c.SpeckCount} score={c.Score:0.0}");
        }

        _out.WriteLine($"BENCH {name} ms={sw.ElapsedMilliseconds} px={image.Width}x{image.Height} dpi={options.Dpi:0} " +
                       $"channels={channels} empty={empty} score={score:0.0} worstMatch={worstMatch:0.0} " +
                       $"specks={specks} components={components} errors={errors}");
    }

    [Fact]
    public void Bench_all_cases()
    {
        // ١) PNG عادي ١٢٠٠×١٠٠٠ عند ١٥٠ و٣٠٠
        var png = RasterImporter.Load(Designs.WritePngFixture());
        Run("png150", png, Options(150));
        Run("png300", png, Options(300));

        // ٢) JPG
        var jpg = RasterImporter.Load(Designs.WriteJpgFixture());
        Run("jpg150", jpg, Options(150));

        // ٣) SVG عند ٣٠٠
        var svg = SvgImporter.Load(Designs.WriteSvgFixture(), 300);
        Run("svg300", svg, Options(300));

        // ٤) PDF فيكتور
        var pdf = PdfImporter.Load(PdfFixtures.WriteVectorPdf(), 300);
        Run("pdf300", pdf, Options(300));

        // ٥) دقة واطية: تصميم ٦٠ دي بي آي
        var low = Designs.WritePngFixture(360, 300);
        var lowImage = RasterImporter.Load(low);
        Run("lowdpi60", lowImage, Options(60));

        // ٦) ألوان متقاربة: أحمر وأحمر برتقالي على نفس التصميم
        var close = Designs.TwoTouchingSquares(600, new Rgb(232, 64, 64), 150);
        Run("closecolors", close, Options(150));

        // ٧) تصميم كبير للسرعة: ٢٤٠٠×١٨٠٠ عند ٣٠٠
        var big = Designs.WritePngFixture(2400, 1800);
        var bigImage = RasterImporter.Load(big);
        Run("big2400x1800_300", bigImage, Options(300));

        // ٨) خلفية غامقة على قميص غامق
        Run("darkgarment", png, new SeparationOptions
        {
            Dpi = 150,
            TargetChannelCount = 7,
            Garment = { Color = new Rgb(10, 10, 12) },
            Underbase = { Enabled = true, AmountMm = 1.0 },
        });
    }
}
