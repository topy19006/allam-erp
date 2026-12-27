using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>ألوان قياسية جاهزة للاختيار السريع (اسم + كود). مش مكتبة بروفايلات — ألوان شغل.</summary>
public sealed record PaletteSwatch(string Name, Rgb Color)
{
    public string Hex => Color.Hex.ToUpperInvariant();
}

public static class InkPalette
{
    public static readonly IReadOnlyList<PaletteSwatch> Standard = new[]
    {
        new PaletteSwatch("أسود", new Rgb(0, 0, 0)),
        new PaletteSwatch("أبيض", new Rgb(255, 255, 255)),
        new PaletteSwatch("أحمر", new Rgb(214, 0, 28)),
        new PaletteSwatch("أحمر غامق", new Rgb(140, 20, 20)),
        new PaletteSwatch("أصفر", new Rgb(255, 222, 0)),
        new PaletteSwatch("برتقالي", new Rgb(245, 130, 32)),
        new PaletteSwatch("أخضر", new Rgb(0, 150, 64)),
        new PaletteSwatch("أخضر فاتح", new Rgb(120, 190, 60)),
        new PaletteSwatch("سماوي", new Rgb(0, 160, 220)),
        new PaletteSwatch("أزرق", new Rgb(0, 60, 150)),
        new PaletteSwatch("أرجواني", new Rgb(140, 0, 120)),
        new PaletteSwatch("وردي", new Rgb(240, 120, 170)),
        new PaletteSwatch("بني", new Rgb(120, 70, 40)),
        new PaletteSwatch("رمادي", new Rgb(128, 128, 128)),
        new PaletteSwatch("ذهبي", new Rgb(190, 150, 60)),
        new PaletteSwatch("فضي", new Rgb(190, 190, 195)),
    };
}
