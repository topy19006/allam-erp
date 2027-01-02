using System.Globalization;
using AllamErp.Domain.Common;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// ملصق صنف واحد: الكود والاسم والوحدة والباركود بمقاس جاهز للرف.
/// مفيش سعر هنا عن قصد: أسعار محمد مش بتتطبع على الرف. الحقل اتشال من الموديل
/// بدل ما يفضل بيتبعت ويتجاهله المستند — حقل بيوصل ومش بيطلع فخ لأي حد بعد كده.
/// </summary>
public sealed record ItemLabelModel(string Sku, string Name, string Unit, decimal Qty,
    string? LotNo = null, DateOnly? ExpiryDate = null, string? Code = null);

/// <summary>
/// ملصقات الأصناف للرف: كل ملصق فيه الكود والاسم والوحدة وباركود Code39 مرسوم من الكود نفسه،
/// عشان أي ماسح قارئ يقراه من غير مكتبة باركود خارجية.
/// </summary>
public static class ItemLabelDocument
{
    // Code39: كل حرف ٩ عناصر (خط، فراغ، خط، فراغ…) ضيقة أو عريضة.
    private static readonly Dictionary<char, string> Code39 = new()
    {
        ['0'] = "nnnwwnwnn", ['1'] = "wnnwnnnnw", ['2'] = "nnwwnnnnw", ['3'] = "wnwwnnnnn",
        ['4'] = "nnnwwnnnw", ['5'] = "wnnwwnnnn", ['6'] = "nnwwwnnnn", ['7'] = "nnnwnnwnw",
        ['8'] = "wnnwnnwnn", ['9'] = "nnwwnnwnn", ['A'] = "wnnnnwnnw", ['B'] = "nnwnnwnnw",
        ['C'] = "wnwnnwnnn", ['D'] = "nnnnwwnnw", ['E'] = "wnnnwwnnn", ['F'] = "nnwnwwnnn",
        ['G'] = "nnnnnwwnw", ['H'] = "wnnnnwwnn", ['I'] = "nnwnnwwnn", ['J'] = "nnnnwwwnn",
        ['K'] = "wnnnnnnww", ['L'] = "nnwnnnnww", ['M'] = "wnwnnnnwn", ['N'] = "nnnnwnnww",
        ['O'] = "wnnnwnnwn", ['P'] = "nnwnwnnwn", ['Q'] = "nnnnnnwww", ['R'] = "wnnnnnwwn",
        ['S'] = "nnwnnnwwn", ['T'] = "nnnnwnwwn", ['U'] = "wwnnnnnnw", ['V'] = "nwwnnnnnw",
        ['W'] = "wwwnnnnnn", ['X'] = "nwnnwnnnw", ['Y'] = "wwnnwnnnn", ['Z'] = "nwwnwnnnn",
        ['-'] = "nwnnnnwnw", ['.'] = "wwnnnnwnn", [' '] = "nwwnnnwnn", ['$'] = "nwnwnwnnn",
        ['/'] = "nwnwnnnwn", ['+'] = "nwnnnwnwn", ['%'] = "nnnwnwnwn", ['*'] = "nwnnwnwnn"
    };

    /// <summary>The narrow/wide bars of a Code39 barcode, with the start and stop markers.</summary>
    public static IReadOnlyList<(bool IsBar, bool IsWide)> Bars(string value)
    {
        var text = "*" + (value ?? string.Empty).ToUpperInvariant() + "*";
        var bars = new List<(bool, bool)>();
        foreach (var character in text)
        {
            var key = Code39.ContainsKey(character) ? character : '-';
            var pattern = Code39[key];
            for (var i = 0; i < pattern.Length; i++)
            {
                bars.Add((i % 2 == 0, pattern[i] == 'w'));
            }

            // الفاصل الضيق بين الحروف.
            bars.Add((false, false));
        }

        return bars;
    }

    public static IDocument Build(IReadOnlyList<ItemLabelModel> labels, int columns = 3)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                PageSetup.ApplyA4(page, 12);
                page.DefaultTextStyle(style => style.FontFamily(PdfDocuments.ArabicFont).FontSize(9));

                page.Content().Column(column =>
                {
                    column.Spacing(8);
                    for (var i = 0; i < labels.Count; i += columns)
                    {
                        var slice = labels.Skip(i).Take(columns).ToList();
                        column.Item().Row(row =>
                        {
                            row.Spacing(8);
                            foreach (var label in slice)
                            {
                                row.RelativeItem().Border(1).BorderColor(Colors.Grey.Medium).Padding(8).Column(card =>
                                {
                                    card.Item().Text(label.Sku).FontSize(15).Bold();
                                    card.Item().Text(label.Name).FontSize(10).DirectionFromRightToLeft();
                                    // الرقم معزول LTR: من غيره في سطر عربي الوحدة بتقف يمين والرقم شماله («قطعة 240»)
                                    card.Item().Text($"{"\u2066"}{(RoundingPolicy.Quantity(label.Qty)).ToString("N0", CultureInfo.InvariantCulture)}{"\u2069"} {label.Unit}")
                                        .FontSize(9).FontColor(Colors.Grey.Darken2).DirectionFromRightToLeft();
                                    if (!string.IsNullOrWhiteSpace(label.LotNo) || label.ExpiryDate is not null)
                                    {
                                        var lot = string.IsNullOrWhiteSpace(label.LotNo) ? "—" : label.LotNo;
                                        var expiry = label.ExpiryDate is null ? "—" : label.ExpiryDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                                        card.Item().Text($"دفعة {lot} · ينتهي {expiry}")
                                            .FontSize(8).DirectionFromRightToLeft();
                                    }
                                    card.Item().PaddingTop(4).Row(bars =>
                                    {
                                        foreach (var (isBar, isWide) in Bars(label.Code ?? label.Sku))
                                        {
                                            var width = isWide ? 2.4f : 0.8f;
                                            if (isBar) bars.ConstantItem(width).Height(26).Background(Colors.Black);
                                            else bars.ConstantItem(width).Height(26);
                                        }
                                    });
                                    card.Item().Text(label.Code ?? label.Sku).FontSize(7).FontColor(Colors.Grey.Darken1);
                                });
                            }

                            for (var filler = slice.Count; filler < columns; filler++)
                            {
                                row.RelativeItem();
                            }
                        });
                    }
                });
            });
        });
    }
}
