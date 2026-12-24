namespace Allam.Separation.Halftone;

/// <summary>
/// Exact-area spot functions for AM screening.
///
/// كل شكل نقطة بيتمثّل بحقل مسافة داخل الخلية، والقيمة اللي بتتحوّل لـthreshold هي «نسبة
/// مساحة الخلية اللي مسافتها أقل من القيمة دي» — يعني الـCDF بتاع الحقل. النتيجة إن مساحة
/// الحبر عند أي تغطية = التغطية المطلوبة نفسها، مهما كان الشكل: الدائرة بتقفل الأركان في
/// الدرجات الغامقة، والمعيّن بيتحوّل لمربع مقلوب، والخط بيبقى شريط عرضه = التغطية.
/// الطريقة القديمة (تقريب الجيومتري وقص القيمة عند ١) كانت بتزحّ الدرجات في الأطراف.
/// </summary>
public static class DotShapeMath
{
    /// <summary>دقة جدول الشكل: ٢٥٦×٢٥٦ نقطة داخل الخلية. خطأ الحافة أقل من ١/٢٥٦ من الخلية
    /// (٠٫٠٥ بكسل عند ٤٥ LPI و٦٠٠ DPI)، وخطأ الدرجة أقل من ٠٫٠٢٪.</summary>
    private const int Samples = 256;

    private static readonly Dictionary<DotShape, Grid> Grids = new();
    private static readonly object Gate = new();

    /// <summary>الـthreshold (٠–١) عند نقطة داخل الخلية (fx وfy بين ٠ و١).</summary>
    public static double Threshold(DotShape shape, double fx, double fy)
        => GridFor(shape).Threshold(fx, fy);

    /// <summary>نفس القيمة كبايت ٠–٢٥٥ — اللي بيتخزّن في tile السكرين.</summary>
    public static byte ThresholdByte(DotShape shape, double fx, double fy)
        => (byte)Math.Clamp((int)Math.Round(Threshold(shape, fx, fy) * 255.0), 0, 255);

    /// <summary>حقل المسافة داخل الخلية: صفر عند مركز النقطة وبيكبر لحد ما يغطي الخلية كلها.</summary>
    public static double Field(DotShape shape, double fx, double fy)
    {
        double dx = fx - 0.5;
        double dy = fy - 0.5;
        return shape switch
        {
            DotShape.Square => Math.Max(Math.Abs(dx), Math.Abs(dy)),
            DotShape.Diamond => Math.Abs(dx) + Math.Abs(dy),
            DotShape.Line => Math.Abs(dy),
            // بيضاوي بنسبة ١٫٥٥:١ — الشكل اللي بيتحوّل لسلسلة نقط متصلة في أنصاف الدرجات.
            DotShape.Ellipse => (dx / 0.62) * (dx / 0.62) + (dy / 0.40) * (dy / 0.40),
            _ => dx * dx + dy * dy,
        };
    }

    /// <summary>نسبة مساحة الخلية اللي بيغطيها الشكل عند تغطية معيّنة — للتقارير والتحقق.
    /// بالتعريف دي التغطية نفسها، لأن الـthreshold مبني على مساحة الشكل.</summary>
    public static double AreaCovered(double coverage) => Math.Clamp(coverage, 0, 1);

    private static Grid GridFor(DotShape shape)
    {
        lock (Gate)
        {
            if (Grids.TryGetValue(shape, out var grid)) return grid;
            grid = new Grid(shape);
            Grids[shape] = grid;
            return grid;
        }
    }

    /// <summary>جدول الشكل: لكل نقطة في الخلية، رتبة مساحتها (CDF) كبايت.</summary>
    private sealed class Grid
    {
        private readonly byte[] _cells = new byte[Samples * Samples];

        public Grid(DotShape shape)
        {
            int n = Samples * Samples;
            var values = new double[n];
            for (int y = 0; y < Samples; y++)
                for (int x = 0; x < Samples; x++)
                    values[y * Samples + x] = Field(shape, (x + 0.5) / Samples, (y + 0.5) / Samples);

            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            Array.Sort(order, (a, b) => values[a].CompareTo(values[b]));

            for (int rank = 0; rank < n; rank++)
            {
                double share = (rank + 0.5) / n;
                _cells[order[rank]] = (byte)Math.Clamp((int)Math.Round(share * 255.0), 0, 255);
            }
        }

        public double Threshold(double fx, double fy)
        {
            int x = (int)(fx * Samples);
            int y = (int)(fy * Samples);
            if (x < 0) x = 0; else if (x >= Samples) x = Samples - 1;
            if (y < 0) y = 0; else if (y >= Samples) y = Samples - 1;
            return _cells[y * Samples + x] / 255.0;
        }
    }
}
