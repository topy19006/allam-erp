using System.Windows.Media;
using Allam.Separation.Separation;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سويتش لون في اللوحة: مربع ٢٦ بكسل + الاسم + الكود.</summary>
public sealed class SeparationPaletteItem
{
    public required string Name { get; init; }
    public required string Hex { get; init; }
    /// <summary>لون الحبر نفسه — «تطبيق اللون» بياخده وبيحطه على الفيلم المختار.</summary>
    public required Allam.Separation.Core.Rgb Color { get; init; }
    public required SolidColorBrush Brush { get; init; }

    /// <summary>تغطية اللون في التصميم (للألوان المكتشفة) — الفني بيطفي القناة بالأرقام.</summary>
    public string Coverage { get; init; } = "";

    public string ToolTipText => string.IsNullOrEmpty(Coverage)
        ? $"{Name} · {Hex}"
        : $"{Name} · {Hex} · تغطية {Coverage}";

    public static SeparationPaletteItem FromColor(string name, Allam.Separation.Core.Rgb color, string coverage = "") =>
        new()
        {
            Name = name,
            Hex = color.Hex.ToUpperInvariant(),
            Color = color,
            Brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B)),
            Coverage = coverage,
        };

    public static IReadOnlyList<SeparationPaletteItem> FromStandard() =>
        InkPalette.Standard.Select(s => new SeparationPaletteItem
        {
            Name = s.Name,
            Hex = s.Hex,
            Color = s.Color,
            Brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(s.Color.R, s.Color.G, s.Color.B)),
        }).ToList();
}
