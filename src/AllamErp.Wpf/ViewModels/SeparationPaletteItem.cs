using System.Windows.Media;
using Allam.Separation.Separation;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سويتش لون في اللوحة: مربع ٢٦ بكسل + الاسم + الكود.</summary>
public sealed class SeparationPaletteItem
{
    public required string Name { get; init; }
    public required string Hex { get; init; }
    public required SolidColorBrush Brush { get; init; }

    public static IReadOnlyList<SeparationPaletteItem> FromStandard() =>
        InkPalette.Standard.Select(s => new SeparationPaletteItem
        {
            Name = s.Name,
            Hex = s.Hex,
            Brush = new SolidColorBrush(Color.FromRgb(s.Color.R, s.Color.G, s.Color.B)),
        }).ToList();
}
