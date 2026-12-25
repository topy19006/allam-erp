using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>تصميم داخل التعشيش: مقاسه وكميته والأمر اللي بيخدمه.</summary>
public sealed record DtfNestDesign(
    string Key,
    string OrderRef,
    string Name,
    decimal WidthCm,
    decimal HeightCm,
    int Qty,
    bool AllowRotation);

public sealed record DtfNestPlacement(
    int PieceIndex,
    string DesignKey,
    string OrderRef,
    string Name,
    int SheetIndex,
    decimal XCm,
    decimal YCm,
    decimal PlacedWidthCm,
    decimal PlacedHeightCm,
    bool Rotated);

public sealed record DtfGangSheet(
    int SheetIndex,
    decimal UsableWidthCm,
    decimal RollWidthCm,
    decimal FilmLengthCm,
    decimal FilmLengthM,
    decimal FilmAreaUsedM2,
    decimal PrintedDesignAreaM2,
    decimal PackingEfficiencyPct,
    IReadOnlyList<DtfNestPlacement> Placements);

/// <summary>نصيب أمر من الشيت — بيوزّع تكلفة الشيت المشترك بعدل.</summary>
public sealed record DtfOrderShare(string OrderRef, decimal DesignAreaM2, decimal ShareFraction);

public sealed record DtfNestingResult(
    IReadOnlyList<DtfGangSheet> Sheets,
    decimal TotalFilmLengthM,
    decimal TotalFilmAreaUsedM2,
    decimal TotalPrintedDesignAreaM2,
    decimal OverallEfficiencyPct,
    IReadOnlyList<DtfOrderShare> OrderShares);

/// <summary>
/// تعشيش فيلم DTF — منقول من `nesting.ts` في المشروع القديم (رفوف أفقية مرتبة بالأطول).
/// كل الهوامش والفراغات وأقصى طول شيت بتتبعت من الإعدادات، مفيش رقم ثابت هنا.
/// نفس التصميم بيتكرر بعدد القطع، والتدوير بيسمح بلف القطعة لو العرض مكفي.
/// </summary>
public static class DtfNesting
{
    private sealed record ExpandedPiece(int PieceIndex, string DesignKey, string OrderRef, string Name,
        decimal Width, decimal Height, bool Rotated);

    public static DtfNestingResult Pack(
        IReadOnlyList<DtfNestDesign> designs,
        decimal rollWidthCm,
        decimal sideMarginCm,
        decimal topBottomMarginCm,
        decimal gapCm,
        decimal maxSheetLengthM)
    {
        if (designs.Count == 0) throw new DomainException("يجب إضافة تصميم واحد على الأقل للتعشيش.");
        if (rollWidthCm <= 0m) throw new DomainException("عرض الرول لازم يكون أكبر من صفر.");
        if (maxSheetLengthM <= 0m) throw new DomainException("أقصى طول شيت لازم يكون أكبر من صفر.");

        var usableWidthCm = rollWidthCm - 2m * sideMarginCm;
        if (usableWidthCm <= 0m)
            throw new DomainException("العرض القابل للطباعة أقل من أو يساوي صفر بعد خصم الهوامش.");
        if (sideMarginCm < 0m || topBottomMarginCm < 0m || gapCm < 0m)
            throw new DomainException("هوامش التعشيش لا تكون سالبة.");

        var maxSheetLengthCm = maxSheetLengthM * 100m;

        var expanded = new List<ExpandedPiece>();
        var counter = 0;

        foreach (var design in designs)
        {
            if (design.WidthCm <= 0m || design.HeightCm <= 0m || design.Qty <= 0)
                throw new DomainException($"أبعاد أو كمية غير صالحة للتصميم ({design.Name}).");

            var width = design.WidthCm;
            var height = design.HeightCm;
            var rotated = false;

            if (width > usableWidthCm)
            {
                if (design.AllowRotation && height <= usableWidthCm)
                {
                    width = design.HeightCm;
                    height = design.WidthCm;
                    rotated = true;
                }
                else
                {
                    throw new DomainException(
                        $"التصميم ({design.Name}) أكبر من العرض المتاح للرول ({usableWidthCm:0.##} سم).");
                }
            }
            else if (design.AllowRotation && height > width && height <= usableWidthCm)
            {
                // لف القطعة الطويلة على جنبها يخلي ارتفاع الرف أقل.
                width = design.HeightCm;
                height = design.WidthCm;
                rotated = true;
            }

            for (var i = 0; i < design.Qty; i++)
            {
                expanded.Add(new ExpandedPiece(counter++, design.Key, design.OrderRef, design.Name,
                    width, height, rotated));
            }
        }

        if (expanded.Count == 0) throw new DomainException("يجب إضافة تصميم واحد على الأقل للتعشيش.");

        // ترتيب تنازلي بالارتفاع — رفوف نضيفة بدون فراغات.
        expanded = expanded
            .OrderByDescending(p => p.Height)
            .ThenByDescending(p => p.Width)
            .ToList();

        var sheets = new List<DtfGangSheet>();
        var sheetIndex = 0;
        var cursorX = sideMarginCm;
        var cursorY = topBottomMarginCm;
        var shelfHeight = 0m;
        var current = new List<DtfNestPlacement>();

        void FlushSheet()
        {
            if (current.Count == 0) return;

            var maxBottom = current.Max(p => p.YCm + p.PlacedHeightCm);
            var filmLengthCm = maxBottom + topBottomMarginCm;
            var filmLengthM = RoundingPolicy.Round(filmLengthCm / 100m, 4);
            var filmAreaM2 = RoundingPolicy.Round(rollWidthCm * filmLengthCm / 10000m, 4);
            var designAreaM2 = RoundingPolicy.Round(
                current.Sum(p => p.PlacedWidthCm * p.PlacedHeightCm) / 10000m, 4);
            var efficiency = filmAreaM2 > 0m
                ? RoundingPolicy.Round(designAreaM2 / filmAreaM2 * 100m, 2)
                : 0m;

            sheets.Add(new DtfGangSheet(sheetIndex, usableWidthCm, rollWidthCm, filmLengthCm,
                filmLengthM, filmAreaM2, designAreaM2, efficiency, current.ToList()));
        }

        foreach (var piece in expanded)
        {
            var rightLimit = sideMarginCm + usableWidthCm;
            if (cursorX + piece.Width > rightLimit + 0.0001m)
            {
                cursorX = sideMarginCm;
                cursorY += shelfHeight + gapCm;
                shelfHeight = 0m;
            }

            if (cursorY + piece.Height + topBottomMarginCm > maxSheetLengthCm && current.Count > 0)
            {
                FlushSheet();
                sheetIndex++;
                cursorX = sideMarginCm;
                cursorY = topBottomMarginCm;
                shelfHeight = 0m;
                current = new List<DtfNestPlacement>();
            }

            current.Add(new DtfNestPlacement(piece.PieceIndex, piece.DesignKey, piece.OrderRef, piece.Name,
                sheetIndex, RoundingPolicy.Round(cursorX, 2), RoundingPolicy.Round(cursorY, 2),
                piece.Width, piece.Height, piece.Rotated));

            cursorX += piece.Width + gapCm;
            if (piece.Height > shelfHeight) shelfHeight = piece.Height;
        }

        FlushSheet();

        var totalFilmLengthM = RoundingPolicy.Round(sheets.Sum(s => s.FilmLengthM), 4);
        var totalFilmAreaM2 = RoundingPolicy.Round(sheets.Sum(s => s.FilmAreaUsedM2), 4);
        var totalDesignAreaM2 = RoundingPolicy.Round(sheets.Sum(s => s.PrintedDesignAreaM2), 4);
        var overallEfficiency = totalFilmAreaM2 > 0m
            ? RoundingPolicy.Round(totalDesignAreaM2 / totalFilmAreaM2 * 100m, 2)
            : 0m;

        var areaByOrder = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var sheet in sheets)
        {
            foreach (var placement in sheet.Placements)
            {
                var area = placement.PlacedWidthCm * placement.PlacedHeightCm / 10000m;
                areaByOrder[placement.OrderRef] =
                    (areaByOrder.TryGetValue(placement.OrderRef, out var existing) ? existing : 0m) + area;
            }
        }

        var totalOrderArea = areaByOrder.Values.Sum();
        var shares = areaByOrder
            .Select(pair => new DtfOrderShare(
                pair.Key,
                RoundingPolicy.Round(pair.Value, 4),
                totalOrderArea > 0m ? RoundingPolicy.Round(pair.Value / totalOrderArea, 6) : 0m))
            .ToList();

        return new DtfNestingResult(sheets, totalFilmLengthM, totalFilmAreaM2, totalDesignAreaM2,
            overallEfficiency, shares);
    }
}
