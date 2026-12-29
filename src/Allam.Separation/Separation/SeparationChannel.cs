using Allam.Separation.Core;

namespace Allam.Separation.Separation;

public enum ChannelKind { Color, Black, White, Underbase, Proof }

/// <summary>شبلونة واحدة: اسم الحبر ولونه وقناع التغطية.</summary>
public sealed class SeparationChannel
{
    public required string Name { get; set; }
    public required Rgb InkColor { get; set; }
    public required Mask Coverage { get; init; }
    public ChannelKind Kind { get; set; } = ChannelKind.Color;
    public int PressOrder { get; set; }
    public double AngleDegrees { get; set; } = 45;
    public bool Visible { get; set; } = true;

    /// <summary>حبر سادة في التصميم (خط، شعار، نص) — بيتطبع بلا شبكة.</summary>
    public bool IsFlat { get; set; }

    /// <summary>
    /// القناع قبل التنضيف وسد الفتحات والتخين — للمعاينة «قبل/بعد» في الشاشة بس.
    /// بيتحسب لو KeepBeforePreview مفتوح، وإلا بيفضل null (مفيش نسخة زيادة في الذاكرة).
    /// </summary>
    public Mask? BeforeCoverage { get; set; }

    public long InkedPixels => Coverage.CountNonZero();

    /// <summary>نسبة المساحة اللي فيها أي حبر — مش كمية الحبر.</summary>
    public double CoveragePercent => Coverage.Width * Coverage.Height == 0
        ? 0
        : InkedPixels * 100.0 / (Coverage.Width * Coverage.Height);

    /// <summary>
    /// كمية الحبر: متوسط التغطية على الورقة كلها. ده الرقم اللي بيتحول لشبلونة مشحونة
    /// وورق مستهلك — «أي بكسل فيه حبر» بيعدّ الضوضاء الخفيفة حبر كامل ويطلّع ٧٣٪ مكان ٦٠٪.
    /// </summary>
    public double InkPercent
    {
        get
        {
            var total = Coverage.Width * Coverage.Height;
            if (total == 0) return 0;
            long sum = 0;
            foreach (var v in Coverage.Data) sum += v;
            return sum * 100.0 / (total * 255.0);
        }
    }
}
