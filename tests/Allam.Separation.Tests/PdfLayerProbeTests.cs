using Allam.Separation.Import;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>PDF/إليستريتور: أسماء الطبقات (OCG) بتتقري، والمحتوى مش مقروء — والشاشة بتقول كده.</summary>
public class PdfLayerProbeTests
{
    [Fact]
    public void ReadsOcgLayerNames()
    {
        var path = Path.Combine(Path.GetTempPath(), $"allam-ocg-{Guid.NewGuid():N}.pdf");
        PdfLayerProbe.WriteDemo(path);
        try
        {
            var probe = PdfLayerProbe.Probe(path);
            Assert.True(probe.IsPdf);
            Assert.True(probe.HasLayers);
            Assert.Equal(new[] { "أحمر", "أزرق" }, probe.Names.ToArray());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void PlainFileIsNotPdf()
    {
        var path = Path.Combine(Path.GetTempPath(), $"allam-notpdf-{Guid.NewGuid():N}.bin");
        File.WriteAllText(path, "hello");
        try
        {
            var probe = PdfLayerProbe.Probe(path);
            Assert.False(probe.IsPdf);
            Assert.False(probe.HasLayers);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
