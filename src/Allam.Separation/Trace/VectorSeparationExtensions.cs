using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Trace;

/// <summary>جسر بين التتبع والفصل: محرك الفصل بياخد مستند الفيكتور مباشرة.</summary>
public static class VectorSeparationExtensions
{
    public static SeparationResult Separate(this SeparationEngine engine, VectorDocument document, SeparationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(document);
        var raster = VectorRasterizer.Render(document, options?.Dpi ?? 600);
        return engine.Separate(raster, options);
    }
}
