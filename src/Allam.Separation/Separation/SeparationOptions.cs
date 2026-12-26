using Allam.Separation.Core;

namespace Allam.Separation.Separation;

public enum SeparationProcess { SpotColor, CmykHalftone, MonotoneHalftone, VectorFlatArt }

public enum FilmSize { A4, A3, A3Plus, Custom }

public sealed class SeparationOptions
{
    public SeparationProcess Process { get; set; } = SeparationProcess.SpotColor;

    /// <summary>عدد الألوان المطلوب. صفر = المحرك يختار.</summary>
    public int MaxColors { get; set; } = 8;

    /// <summary>أقل مساحة مقبولة للون كنسبة من التصميم (٠٫٠٠٥ = ٠٫٥٪).</summary>
    public double MinColorShare { get; set; } = 0.005;

    /// <summary>لون القميص — بيحدد الأرضية والأسود المقترح.</summary>
    public Rgb GarmentColor { get; set; } = Rgb.White;

    /// <summary>الأبيض في التصميم = القماش، مش حبر.</summary>
    public bool GarmentKnown { get; set; } = true;

    public double Dpi { get; set; } = 600;
    public double PrintWidthMm { get; set; } = 280;

    public HalftoneOptions Halftone { get; } = new();
    public UnderbaseOptions Underbase { get; } = new();
    public FilmOptions Film { get; } = new();
    public RegistrationOptions Registration { get; } = new();

    public sealed class HalftoneOptions
    {
        public int Lpi { get; set; } = 45;
        public double SpotAngle { get; set; } = 45;
        public double[] CmykAngles { get; set; } = { 15, 30, 0, 75 };
        public double DotGainPercent { get; set; } = 20;
        public byte MinDotPercent { get; set; } = 3;
        public byte MaxDotPercent { get; set; } = 98;
    }

    public sealed class UnderbaseOptions
    {
        public bool Enabled { get; set; }
        public double ChokeMm { get; set; } = 0.3;
        /// <summary>أرضية صلبة تغطي كل التصميم بدل ما تتبع التغطية.</summary>
        public bool Solid { get; set; }
    }

    public sealed class FilmOptions
    {
        public FilmSize Size { get; set; } = FilmSize.A3;
        public double CustomWidthMm { get; set; } = 329;
        public double CustomHeightMm { get; set; } = 483;
        /// <summary>هامش الفيلم على كل ناحية — ١٢٫٧ مم زي البرنامج المرجعي.</summary>
        public double MarginMm { get; set; } = 12.7;
        /// <summary>الفيلم معكوس للتعريض (الحبر لتحت).</summary>
        public bool MirrorForExposure { get; set; } = true;

        /// <summary>خط التسمية على الفيلم. لازم يحتوي حروف عربية — التطبيق بيشحن Noto Naskh Arabic.</summary>
        public string? LabelFontPath { get; set; }

        /// <summary>خط لاتيني لكود الحبر (الحروف A–F و#) — الخط العربي مفيهوش الحروف دي.</summary>
        public string? LabelLatinFontPath { get; set; }
    }

    public sealed class RegistrationOptions
    {
        public bool Enabled { get; set; } = true;
        public double MarkSizeMm { get; set; } = 6.35;
        public double EdgeOffsetMm { get; set; } = 6.35;
        public double StrokeMm { get; set; } = 0.25;
        public bool ShowLayerName { get; set; } = true;
    }
}
