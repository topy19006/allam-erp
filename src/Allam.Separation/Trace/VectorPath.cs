using System.Globalization;
using System.Text;
using Allam.Separation.Colors;

namespace Allam.Separation.Trace;

/// <summary>نقطة في مسار فيكتور، بإحداثيات الملّيمتر وبداية الرسم من أعلى يسار التصميم.</summary>
public readonly record struct VectorPoint(double X, double Y);

/// <summary>مسار مغلق واحد: الحد الخارجي لشكل، أو فتحة جوّاه.</summary>
public sealed class VectorSubPath
{
    public required IReadOnlyList<VectorPoint> Points { get; init; }
    /// <summary>الفتحات بتترسم عكس اتجاه الحد الخارجي (fill-rule evenodd بيسيبها فاضية).</summary>
    public bool IsHole { get; init; }
    /// <summary>المساحة المطلقة بالملّيمتر المربع (صيغة الحذاء).</summary>
    public required double AreaMm2 { get; init; }

    public double LengthMm
    {
        get
        {
            double sum = 0;
            for (int i = 0; i < Points.Count; i++)
            {
                var a = Points[i];
                var b = Points[(i + 1) % Points.Count];
                sum += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            }
            return sum;
        }
    }

    public string ToPathData(double scale = 1.0, double offsetX = 0, double offsetY = 0)
    {
        var sb = new StringBuilder(Points.Count * 12);
        for (int i = 0; i < Points.Count; i++)
        {
            var p = Points[i];
            string x = (p.X * scale + offsetX).ToString("0.###", CultureInfo.InvariantCulture);
            string y = (p.Y * scale + offsetY).ToString("0.###", CultureInfo.InvariantCulture);
            sb.Append(i == 0 ? "M" : "L").Append(x).Append(',').Append(y).Append(' ');
        }
        sb.Append('Z');
        return sb.ToString().TrimEnd();
    }
}

/// <summary>شكل واحد متصل: حد خارجي + فتحاته، بلون حبر واحد.</summary>
public sealed class VectorShape
{
    public required Rgb Fill { get; init; }
    /// <summary>العنصر الأول دايمًا الحد الخارجي، وبعده الفتحات.</summary>
    public required IReadOnlyList<VectorSubPath> Contours { get; init; }

    public VectorSubPath Outer => Contours[0];
    public int HoleCount => Math.Max(0, Contours.Count - 1);
    public double AreaMm2 => Math.Max(0, Outer.AreaMm2 - Contours.Skip(1).Sum(c => c.AreaMm2));

    public string ToPathData(double scale = 1.0, double offsetX = 0, double offsetY = 0)
        => string.Join(" ", Contours.Select(c => c.ToPathData(scale, offsetX, offsetY)));
}

/// <summary>مستند فيكتور كامل — ده اللي محرك الفصل بياخده مباشرة بدل الراستر.</summary>
public sealed class VectorDocument
{
    public required double WidthMm { get; init; }
    public required double HeightMm { get; init; }
    public required IReadOnlyList<VectorShape> Shapes { get; init; }

    public int ShapeCount => Shapes.Count;
    public int PathCount => Shapes.Sum(s => s.Contours.Count);
    public int HoleCount => Shapes.Sum(s => s.HoleCount);
    /// <summary>إجمالي مساحة الحبر بالملّيمتر المربع.</summary>
    public double InkAreaMm2 => Shapes.Sum(s => s.AreaMm2);
    public IReadOnlyList<Rgb> Colors => Shapes.Select(s => s.Fill).Distinct().ToList();

    public IEnumerable<IGrouping<Rgb, VectorShape>> ByColor() => Shapes.GroupBy(s => s.Fill);

    public static VectorDocument Empty(double widthMm = 0, double heightMm = 0) => new()
    {
        WidthMm = widthMm,
        HeightMm = heightMm,
        Shapes = Array.Empty<VectorShape>(),
    };
}
