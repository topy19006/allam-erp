using System.Globalization;
using System.Xml.Linq;
using Allam.Separation.Core;

namespace Allam.Separation.Vector;

/// <summary>لون في ملف متجه: اللون وعدد استخدامه في الشكل.</summary>
public sealed record VectorFill(Rgb Color, int Uses);

/// <summary>ملف متجه مقروء: عدد الأشكال، الألوان المسطّحة، والعلامات اللي بتوقف الفصل المسطّح.</summary>
public sealed class VectorArt
{
    public int ShapeCount { get; set; }
    public int PathCount { get; set; }
    public int TextCount { get; set; }
    public int ImageCount { get; set; }
    public int GradientCount { get; set; }
    public int ClipCount { get; set; }
    public int FilterCount { get; set; }
    public List<VectorFill> Fills { get; } = new();

    public bool HasGradients => GradientCount > 0;
    public bool HasRaster => ImageCount > 0;
    public bool HasText => TextCount > 0;
    public bool HasClip => ClipCount > 0;
    public bool HasFilter => FilterCount > 0;
    public int DistinctFills => Fills.Count;
}

/// <summary>
/// قارئ SVG: بياخد الألوان المسطّحة والعلامات اللي بتفرق بين «شغل مسطّح» و«شغل محتاج تنظيف»
/// و«شغل مش للفصل المسطّح». مفيش أي اعتماد على مكتبة رسم — XML بس.
/// </summary>
public static class SvgVectorReader
{
    private static readonly HashSet<string> ShapeElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "path", "rect", "circle", "ellipse", "polygon", "polyline", "line",
    };

    private static readonly Dictionary<string, Rgb> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = new Rgb(0, 0, 0),
        ["white"] = new Rgb(255, 255, 255),
        ["red"] = new Rgb(255, 0, 0),
        ["green"] = new Rgb(0, 128, 0),
        ["blue"] = new Rgb(0, 0, 255),
        ["yellow"] = new Rgb(255, 255, 0),
        ["cyan"] = new Rgb(0, 255, 255),
        ["magenta"] = new Rgb(255, 0, 255),
        ["gray"] = new Rgb(128, 128, 128),
        ["grey"] = new Rgb(128, 128, 128),
    };

    public static VectorArt Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    public static VectorArt Read(Stream stream)
    {
        var doc = XDocument.Load(stream);
        return Read(doc);
    }

    public static VectorArt Read(XDocument doc)
    {
        var art = new VectorArt();
        var counts = new Dictionary<int, int>(); // لون مضغوط (RGB) ← عدد الاستخدام

        foreach (var element in doc.Descendants())
        {
            var name = element.Name.LocalName;
            switch (name.ToLowerInvariant())
            {
                case "lineargradient":
                case "radialgradient":
                    art.GradientCount++;
                    continue;
                case "image":
                    art.ImageCount++;
                    continue;
                case "text":
                case "tspan":
                    art.TextCount++;
                    continue;
                case "clippath":
                case "mask":
                    art.ClipCount++;
                    continue;
                case "filter":
                    art.FilterCount++;
                    continue;
            }

            if (element.Attribute("filter") is not null) art.FilterCount++;
            // القص والقناع ممكن يجوا كخاصية على الشكل نفسه من غير عنصر <clipPath> في الملف.
            if (element.Attribute("clip-path") is not null || element.Attribute("mask") is not null) art.ClipCount++;
            if (!ShapeElements.Contains(name)) continue;
            art.ShapeCount++;
            if (name.Equals("path", StringComparison.OrdinalIgnoreCase)) art.PathCount++;

            var fill = FillOf(element);
            if (fill is null) continue;
            if (fill.Value.IsGradient)
            {
                art.GradientCount++;
                continue;
            }

            if (fill.Value.Color is not { } color) continue; // none
            var key = (color.R << 16) | (color.G << 8) | color.B;
            counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;
        }

        foreach (var (key, uses) in counts.OrderByDescending(p => p.Value))
            art.Fills.Add(new VectorFill(new Rgb((byte)((key >> 16) & 0xFF), (byte)((key >> 8) & 0xFF), (byte)(key & 0xFF)), uses));

        return art;
    }

    private readonly record struct FillValue(Rgb? Color, bool IsGradient);

    private static FillValue? FillOf(XElement element)
    {
        var raw = element.Attribute("fill")?.Value;
        var style = element.Attribute("style")?.Value;
        if (style is not null)
        {
            foreach (var part in style.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var split = part.IndexOf(':');
                if (split <= 0) continue;
                var key = part[..split].Trim();
                if (!key.Equals("fill", StringComparison.OrdinalIgnoreCase)) continue;
                raw = part[(split + 1)..].Trim();
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(raw)) return null;
        raw = raw.Trim();
        if (raw.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) return new FillValue(null, true);
        if (raw.Equals("none", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return new FillValue(null, false);
        return new FillValue(TryParse(raw, out var color) ? color : null, false);
    }

    public static bool TryParse(string text, out Rgb color)
    {
        color = Rgb.Black;
        var value = text.Trim();
        if (value.Length == 0) return false;
        if (value[0] == '#')
        {
            var hex = value[1..];
            if (hex.Length == 3) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length == 6 &&
                int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packed))
            {
                color = new Rgb((byte)((packed >> 16) & 0xFF), (byte)((packed >> 8) & 0xFF), (byte)(packed & 0xFF));
                return true;
            }

            return false;
        }

        if (value.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
        {
            var open = value.IndexOf('(');
            var close = value.IndexOf(')');
            if (open < 0 || close < open) return false;
            var parts = value[(open + 1)..close].Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return false;
            if (byte.TryParse(parts[0], out var r) && byte.TryParse(parts[1], out var g) && byte.TryParse(parts[2], out var b))
            {
                color = new Rgb(r, g, b);
                return true;
            }

            return false;
        }

        if (Named.TryGetValue(value, out var named))
        {
            color = named;
            return true;
        }

        return false;
    }
}
